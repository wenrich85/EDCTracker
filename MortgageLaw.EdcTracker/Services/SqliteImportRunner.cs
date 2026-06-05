using Microsoft.EntityFrameworkCore;
using MortgageLaw.EdcTracker.Data;
using MortgageLaw.EdcTracker.Models;

namespace MortgageLaw.EdcTracker.Services;

// One-shot CLI command that copies all data from a local SQLite database into the
// SQL Server target configured by the standard .env / appsettings stack.
//
// Usage:
//   dotnet run --project MortgageLaw.EdcTracker -- --import-sqlite ./data/edc-tracker.db
//
// The target SQL Server must already be reachable, the 'edc' schema must exist
// (created by the InitialCreate migration on first app run), and the target tables
// must be empty — the importer will throw on PK conflicts otherwise.
//
// The two long-keyed event tables (StepEvents, RunEvents) get fresh IDENTITY values on
// insert. Nothing FKs into those tables so that's safe.
public static class SqliteImportRunner
{
    public static async Task RunAsync(string sqlitePath)
    {
        if (!File.Exists(sqlitePath))
        {
            Console.Error.WriteLine($"SQLite file not found: {sqlitePath}");
            Environment.ExitCode = 1;
            return;
        }

        DotNetEnv.Env.TraversePath().Load();

        var connStr = Environment.GetEnvironmentVariable("Database__ConnectionString")
            ?? throw new InvalidOperationException(
                "Database__ConnectionString is not set. Copy .env.example to .env and fill it in first.");

        // Same defensive cert trust as Program.cs — intranet SQL Servers typically use self-signed certs.
        var b = new Microsoft.Data.SqlClient.SqlConnectionStringBuilder(connStr);
        if (!b.ContainsKey("TrustServerCertificate") || !b.TrustServerCertificate)
        {
            b.TrustServerCertificate = true;
            connStr = b.ConnectionString;
        }

        var sqliteOpts = new DbContextOptionsBuilder<AppDbContext>()
            .UseSqlite($"Data Source={Path.GetFullPath(sqlitePath)}")
            .Options;
        var sqlOpts = new DbContextOptionsBuilder<AppDbContext>()
            .UseSqlServer(connStr)
            .Options;

        await using var src = new AppDbContext(sqliteOpts);
        await using var dst = new AppDbContext(sqlOpts);

        var masked = System.Text.RegularExpressions.Regex.Replace(
            connStr, @"(Password|Pwd)=([^;]*)", "$1=***",
            System.Text.RegularExpressions.RegexOptions.IgnoreCase);
        Console.WriteLine($"Source: {Path.GetFullPath(sqlitePath)}");
        Console.WriteLine($"Target: {masked}");
        Console.WriteLine();

        // Clear destination tables in reverse-FK order so the import is idempotent and the
        // SQLite source becomes the authoritative copy (overrides any rows seeded by the
        // automatic DbSeeder.SeedAsync that ran on first launch).
        Console.WriteLine("Clearing destination tables…");
        await ExecuteRaw(dst, "DELETE FROM [edc].[Attachments];");
        await ExecuteRaw(dst, "DELETE FROM [edc].[SubStepTemplateItemAttachments];");
        await ExecuteRaw(dst, "DELETE FROM [edc].[SubStepTemplateItems];");
        await ExecuteRaw(dst, "DELETE FROM [edc].[SubStepTemplates];");
        await ExecuteRaw(dst, "DELETE FROM [edc].[EmailDrafts];");
        await ExecuteRaw(dst, "DELETE FROM [edc].[RunEvents];");
        await ExecuteRaw(dst, "DELETE FROM [edc].[StepEvents];");
        await ExecuteRaw(dst, "DELETE FROM [edc].[SubSteps];");
        await ExecuteRaw(dst, "DELETE FROM [edc].[Steps];");
        await ExecuteRaw(dst, "DELETE FROM [edc].[EncompassEnvironments];");
        await ExecuteRaw(dst, "DELETE FROM [edc].[Runs];");
        await ExecuteRaw(dst, "DELETE FROM [edc].[Contacts];");
        await ExecuteRaw(dst, "DELETE FROM [edc].[Lenders];");
        await ExecuteRaw(dst, "DELETE FROM [edc].[Templates];");
        Console.WriteLine();

        // FK-safe insertion order.
        await CopyAsync(src.Lenders, dst, dst.Lenders, "Lenders");
        await CopyAsync(src.Contacts, dst, dst.Contacts, "Contacts");
        await CopyAsync(src.Templates, dst, dst.Templates, "Templates");
        await CopyAsync(src.Runs, dst, dst.Runs, "Runs");
        await CopyAsync(src.Steps, dst, dst.Steps, "Steps");
        await CopyAsync(src.SubSteps, dst, dst.SubSteps, "SubSteps");

        // Identity-keyed tables: regenerate Id on insert (SQL Server assigns the new IDENTITY).
        await CopyWithFreshIdentityAsync<WorkflowStepEvent>(src.StepEvents, dst, dst.StepEvents,
            e => typeof(WorkflowStepEvent).GetProperty("Id")!.SetValue(e, 0L), "StepEvents");
        await CopyWithFreshIdentityAsync<RunEvent>(src.RunEvents, dst, dst.RunEvents,
            e => typeof(RunEvent).GetProperty("Id")!.SetValue(e, 0L), "RunEvents");

        await CopyAsync(src.EmailDrafts, dst, dst.EmailDrafts, "EmailDrafts");
        await CopyAsync(src.Attachments, dst, dst.Attachments, "Attachments");
        await CopyAsync(src.SubStepTemplates, dst, dst.SubStepTemplates, "SubStepTemplates");
        await CopyAsync(src.SubStepTemplateItems, dst, dst.SubStepTemplateItems, "SubStepTemplateItems");
        await CopyAsync(src.SubStepTemplateItemAttachments, dst, dst.SubStepTemplateItemAttachments, "SubStepTemplateItemAttachments");
        await CopyAsync(src.EncompassEnvironments, dst, dst.EncompassEnvironments, "EncompassEnvironments");

        Console.WriteLine();
        Console.WriteLine("Import complete.");
    }

    private static async Task ExecuteRaw(AppDbContext dst, string sql)
    {
        var count = await dst.Database.ExecuteSqlRawAsync(sql);
        if (count > 0) Console.WriteLine($"  {sql} → {count} rows removed");
    }

    private static async Task CopyAsync<T>(DbSet<T> source, AppDbContext dst, DbSet<T> target, string label) where T : class
    {
        var items = await source.AsNoTracking().ToListAsync();
        if (items.Count == 0) { Console.WriteLine($"  {label}: 0 rows"); return; }
        await target.AddRangeAsync(items);
        await dst.SaveChangesAsync();
        Console.WriteLine($"  {label}: {items.Count} rows");
    }

    private static async Task CopyWithFreshIdentityAsync<T>(DbSet<T> source, AppDbContext dst, DbSet<T> target, Action<T> stripId, string label) where T : class
    {
        var items = await source.AsNoTracking().ToListAsync();
        if (items.Count == 0) { Console.WriteLine($"  {label}: 0 rows"); return; }
        foreach (var item in items) stripId(item);
        await target.AddRangeAsync(items);
        await dst.SaveChangesAsync();
        Console.WriteLine($"  {label}: {items.Count} rows (Id regenerated)");
    }
}
