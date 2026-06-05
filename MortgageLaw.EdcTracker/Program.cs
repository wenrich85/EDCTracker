using DotNetEnv;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using MortgageLaw.EdcTracker.Data;
using MortgageLaw.EdcTracker.Services;
using MortgageLaw.EdcTracker.Services.Encompass;

// Load .env from the working directory (gitignored).
// Idempotent: if no .env file is present (e.g. CI), Env.Load() just no-ops.
Env.Load();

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
builder.Services.AddDbContext<AppDbContext>(o =>
{
    if (provider.Equals("Sqlite", StringComparison.OrdinalIgnoreCase))
        o.UseSqlite(connStr);
    else
        o.UseSqlServer(connStr);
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
