using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Design;

namespace MortgageLaw.EdcTracker.Data;

// Used only by `dotnet ef migrations add` / `dotnet ef database update` at design time.
// EF tools call CreateDbContext on a parameterless factory rather than running Program.cs,
// so this avoids the "Database:ConnectionString is not set" guard during migration scaffolding.
//
// The connection string here only needs to be parseable and target SQL Server — no live
// connection is opened to scaffold a migration.
public class DesignTimeDbContextFactory : IDesignTimeDbContextFactory<AppDbContext>
{
    public AppDbContext CreateDbContext(string[] args)
    {
        var connStr = Environment.GetEnvironmentVariable("Database__ConnectionString")
            ?? "Server=(localdb)\\mssqllocaldb;Database=ML5staging-edc-design;Integrated Security=true;TrustServerCertificate=true";
        var opts = new DbContextOptionsBuilder<AppDbContext>().UseSqlServer(connStr).Options;
        return new AppDbContext(opts);
    }
}
