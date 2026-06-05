using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using MortgageLaw.EdcTracker.Data;

namespace EdcTracker.Tests;

// WebApplicationFactory variant that swaps the registered AppDbContext to a per-instance
// SQLite database (file on temp dir). Used by page-level integration tests that exercise
// the real HTTP pipeline but don't need SQL Server.
public class TestWebApplicationFactory : WebApplicationFactory<Program>
{
    private readonly string _dbPath = Path.Combine(Path.GetTempPath(), $"edc-page-{Guid.NewGuid():N}.db");

    // Set env vars in the constructor — BEFORE Program.cs's top-level Env.Load() runs.
    // Combined with `Env.NoClobber()`, this guarantees the test's SQLite config wins over any real
    // SQL Server connection string sitting in the developer's .env file.
    public TestWebApplicationFactory()
    {
        Environment.SetEnvironmentVariable("Database__Provider", "Sqlite");
        Environment.SetEnvironmentVariable("Database__ConnectionString", $"Data Source={_dbPath}");
    }

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        // No-op: configuration is delivered via env vars set in the constructor.
    }

    protected override void Dispose(bool disposing)
    {
        base.Dispose(disposing);
        try { File.Delete(_dbPath); } catch { /* ignore */ }
    }
}
