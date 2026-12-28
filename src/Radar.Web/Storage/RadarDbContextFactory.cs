using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Design;
using Radar.Infrastructure.Storage;

namespace Radar.Web.Storage;

public sealed class RadarDbContextFactory : IDesignTimeDbContextFactory<RadarDbContext>
{
    public RadarDbContext CreateDbContext(string[] args)
    {
        var options = new DbContextOptionsBuilder<RadarDbContext>()
            .UseNpgsql(Environment.GetEnvironmentVariable("CONNECTIONSTRINGS__RADAR"))
            .Options;
        return new RadarDbContext(options);
    }
}
