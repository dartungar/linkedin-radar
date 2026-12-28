using System.Net;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.HttpOverrides;
using Microsoft.AspNetCore.Mvc;
using Radar.Core;
using Radar.Infrastructure;
using Radar.Web.Auth;

var owner = new OwnerAccount();
var builder = WebApplication.CreateBuilder(args);
var proxyAddress = builder.Configuration["Proxy:Address"];

builder.Services.AddSingleton(owner);
builder.Services.AddSingleton(TimeProvider.System);
builder.Services.AddSingleton<ITodayDigestReader, PreviewDigestReader>();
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
    builder.Services.Configure<ForwardedHeadersOptions>(options =>
    {
        options.ForwardedHeaders = ForwardedHeaders.XForwardedFor | ForwardedHeaders.XForwardedProto;
        options.KnownIPNetworks.Clear();
        options.KnownProxies.Clear();
        options.KnownProxies.Add(IPAddress.Parse(proxyAddress));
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
