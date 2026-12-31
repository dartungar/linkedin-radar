using System.Net;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.HttpOverrides;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Radar.Core;
using Radar.Infrastructure;
using Radar.Infrastructure.Storage;
using Radar.Web;
using Radar.Web.Auth;
using Radar.Web.Storage;

if (args is ["--hash-password"])
{
    Environment.ExitCode = HashPasswordCommand.Run();
    return;
}

if (args is ["--run-worker"])
{
    await ImportWorker.RunHostAsync();
    return;
}

var migrate = args is ["--migrate"];
var harvestImport = args is ["--import-harvest"];
var commentImport = args is ["--import-comments"];
var builder = WebApplication.CreateBuilder(migrate || harvestImport || commentImport ? [] : args);
var connectionString = builder.Configuration.GetConnectionString("Radar");

if (harvestImport || commentImport)
{
    Environment.ExitCode = await HarvestImportCommand.RunAsync(connectionString, commentImport);
    return;
}

if (migrate)
{
    if (string.IsNullOrWhiteSpace(connectionString))
    {
        throw new InvalidOperationException("Set CONNECTIONSTRINGS__RADAR before running migrations.");
    }

    var options = new DbContextOptionsBuilder<RadarDbContext>().UseNpgsql(connectionString).Options;
    await using var database = new RadarDbContext(options);
    await database.Database.MigrateAsync();
    await PostImport.ImportAsync(database, new PreviewDigestReader(TimeProvider.System).Read().Posts);
    Console.WriteLine("Radar database is ready.");
    return;
}

var owner = new OwnerAccount(builder.Environment.ContentRootPath);
var proxyAddress = builder.Configuration["Proxy:Address"];

builder.Services.AddSingleton(owner);
builder.Services.AddSingleton(TimeProvider.System);
builder.Services.AddSingleton<ITodayDigestReader, PreviewDigestReader>();
builder.Services.AddScoped<DisplayClock>();

if (!string.IsNullOrWhiteSpace(connectionString))
{
    builder.Services.AddDbContext<RadarDbContext>(options => options.UseNpgsql(connectionString));
    builder.Services.AddScoped<IPostReviewStore, PostgresPostReviewStore>();
    builder.Services.AddScoped<IPersonReviewStore, PostgresPersonReviewStore>();
    builder.Services.AddScoped<IRadarSettingsStore, PostgresRadarSettingsStore>();
    builder.Services.AddScoped<PostgresRunStore>();
}

builder.Services.AddRazorPages().AddMvcOptions(options => options.Filters.Add(new ResponseCacheAttribute
{
    NoStore = true,
    Location = ResponseCacheLocation.None
}));
builder.Services.AddDataProtection().UseEphemeralDataProtectionProvider();
builder.Services.AddAntiforgery(options => options.Cookie.SecurePolicy = CookieSecurePolicy.Always);
builder.Services.AddAuthentication(CookieAuthenticationDefaults.AuthenticationScheme).AddCookie(options =>
{
    options.LoginPath = "/login";
    options.Cookie.Name = "__Host-Radar";
    options.Cookie.Path = "/";
    options.Cookie.HttpOnly = true;
    options.Cookie.SecurePolicy = CookieSecurePolicy.Always;
    options.Cookie.SameSite = SameSiteMode.Lax;
    options.ExpireTimeSpan = TimeSpan.FromHours(8);
    options.SlidingExpiration = false;
    options.Events.OnValidatePrincipal = async context =>
    {
        if (context.Principal?.FindFirst(OwnerAccount.StartupClaim)?.Value != owner.StartupId)
        {
            context.RejectPrincipal();
            await context.HttpContext.SignOutAsync(CookieAuthenticationDefaults.AuthenticationScheme);
        }
    };
});
builder.Services.AddAuthorizationBuilder().SetFallbackPolicy(new AuthorizationPolicyBuilder()
    .RequireAuthenticatedUser()
    .Build());
builder.Services.AddRateLimiter(LoginThrottle.Configure);

if (!string.IsNullOrWhiteSpace(proxyAddress))
{
    var proxies = await Dns.GetHostAddressesAsync(proxyAddress);
    if (proxies.Length == 0)
    {
        throw new InvalidOperationException("Could not resolve Proxy:Address.");
    }

    builder.Services.Configure<ForwardedHeadersOptions>(options =>
    {
        options.ForwardedHeaders = ForwardedHeaders.XForwardedFor | ForwardedHeaders.XForwardedProto;
        options.KnownIPNetworks.Clear();
        options.KnownProxies.Clear();
        foreach (var address in proxies)
        {
            options.KnownProxies.Add(address);
        }
    });
}

var app = builder.Build();

if (!string.IsNullOrWhiteSpace(proxyAddress))
{
    app.UseForwardedHeaders();
}

if (!app.Environment.IsDevelopment())
{
    app.UseHsts();
}

app.Use(async (context, next) =>
{
    if (!context.Request.IsHttps)
    {
        context.Response.StatusCode = StatusCodes.Status400BadRequest;
        await context.Response.WriteAsync("Radar requires HTTPS.");
        return;
    }

    await next(context);
});

app.UseRouting();
app.UseAuthentication();
app.UseAuthorization();
app.UseRateLimiter();

app.MapStaticAssets().AllowAnonymous();
app.MapGet("/", () => Results.Redirect("/today"));
app.MapRazorPages();

app.Run();
