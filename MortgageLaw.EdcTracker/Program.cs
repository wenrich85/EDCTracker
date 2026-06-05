using DotNetEnv;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using MortgageLaw.EdcTracker.Data;
using MortgageLaw.EdcTracker.Services;
using MortgageLaw.EdcTracker.Services.Encompass;

// Load .env, searching upward from the current directory (gitignored).
// `dotnet run --project <X>` sets CWD to X, so the .env at the repo root won't be
// found without TraversePath. NoClobber preserves any env vars already set by the
// host (matters in tests where TestWebApplicationFactory pre-sets SQLite config).
// Idempotent: if no .env is found, this no-ops.
Env.TraversePath().NoClobber().Load();
var envFile = LocateEnv();
Console.WriteLine(envFile is null
    ? "[env] no .env file found — relying on environment variables / appsettings.json"
    : $"[env] loaded {envFile}");

static string? LocateEnv()
{
    var dir = new DirectoryInfo(Directory.GetCurrentDirectory());
    while (dir is not null)
    {
        var candidate = Path.Combine(dir.FullName, ".env");
        if (File.Exists(candidate)) return candidate;
        dir = dir.Parent;
    }
    return null;
}

// Handle one-shot CLI commands before the web host spins up.
if (args.Length >= 2 && args[0] == "--import-sqlite")
{
    await SqliteImportRunner.RunAsync(args[1]);
    return;
}

var builder = WebApplication.CreateBuilder(args);

var connStr = builder.Configuration["Database:ConnectionString"]
    ?? throw new InvalidOperationException(
        "Database:ConnectionString is not set. Copy .env.example to .env and fill in your SQL Server connection string.");

// Provider switch — defaults to SqlServer for production. Tests set Database__Provider=Sqlite
// to keep using ephemeral SQLite files; nothing about the production path changes.
var provider = builder.Configuration["Database:Provider"] ?? "SqlServer";

// SQL Server: defensively set TrustServerCertificate=true if the operator didn't supply it.
// Typical intranet SQL Server deployments use a self-signed cert that the .NET runtime's
// trust store rejects, which would otherwise abort at login with a TLS error. Override by
// explicitly setting TrustServerCertificate=false in your connection string.
if (provider.Equals("SqlServer", StringComparison.OrdinalIgnoreCase))
{
    var b = new Microsoft.Data.SqlClient.SqlConnectionStringBuilder(connStr);
    if (!b.ContainsKey("TrustServerCertificate") || !b.TrustServerCertificate)
    {
        b.TrustServerCertificate = true;
        connStr = b.ConnectionString;
        Console.WriteLine("[db] TrustServerCertificate=true applied by default (intranet SQL Server).");
    }
}

{
    var masked = System.Text.RegularExpressions.Regex.Replace(
        connStr, @"(Password|Pwd)=([^;]*)", "$1=***", System.Text.RegularExpressions.RegexOptions.IgnoreCase);
    Console.WriteLine($"[db] connection string: {masked}");
    Console.WriteLine($"[db] provider          : {provider}");
}
// SQL Server compatibility level — EF Core 9 generates OPENJSON ... WITH (...) for IN-list
// queries by default, which requires SQL Server 2016 / compat level 130+. Older instances
// (or DBs whose ALTER DATABASE ... SET COMPATIBILITY_LEVEL is below 130) need the fallback.
// Default 120 (SQL Server 2014) is the broadest-safe pick. Override via env var if your server
// is newer and you want the perf benefit of OPENJSON.
var sqlCompatLevel = int.TryParse(builder.Configuration["Database:SqlServerCompatibilityLevel"], out var lvl) ? lvl : 120;
builder.Services.AddDbContext<AppDbContext>(o =>
{
    if (provider.Equals("Sqlite", StringComparison.OrdinalIgnoreCase))
        o.UseSqlite(connStr);
    else
        o.UseSqlServer(connStr, sqlOpts => sqlOpts.UseCompatibilityLevel(sqlCompatLevel));
});
builder.Services.AddDataProtection();
builder.Services.AddSingleton<CredentialCipher>();
builder.Services.Configure<EncompassClientOptions>(builder.Configuration.GetSection("Encompass"));
builder.Services.AddHttpClient<IEncompassClient, EncompassClient>((sp, c) =>
{
    var opts = sp.GetRequiredService<IOptions<EncompassClientOptions>>().Value;
    c.Timeout = TimeSpan.FromSeconds(opts.TimeoutSeconds);
});
builder.Services.AddScoped<EncompassProbeService>();
builder.Services.Configure<AttachmentStorageOptions>(builder.Configuration.GetSection("Attachments"));
builder.Services.AddScoped<AttachmentService>();
builder.Services.AddScoped<WorkflowService>();
builder.Services.AddScoped<LenderService>();
builder.Services.AddScoped<RunService>();
builder.Services.AddScoped<SubStepTemplateService>();
builder.Services.AddScoped<TemplateAttachmentService>();
builder.Services.AddSingleton<ITemplateRegistry, JsonTemplateRegistry>();
builder.Services.AddSingleton<ITemplateRenderer, HandlebarsTemplateRenderer>();
builder.Services.AddScoped<EmailService>();
builder.Services.AddRazorPages();

var app = builder.Build();

using (var scope = app.Services.CreateScope())
{
    var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
    if (db.Database.IsSqlServer())
        await db.Database.MigrateAsync();
    else
        await db.Database.EnsureCreatedAsync();
    await DbSeeder.SeedAsync(db);
}

app.UseStaticFiles();
app.MapRazorPages();
app.Run();

public partial class Program { } // for WebApplicationFactory in tests
