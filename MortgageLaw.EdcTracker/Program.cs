using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using MortgageLaw.EdcTracker.Data;
using MortgageLaw.EdcTracker.Services;
using MortgageLaw.EdcTracker.Services.Encompass;

var builder = WebApplication.CreateBuilder(args);

var dbPath = builder.Configuration["Database:Path"] ?? "./data/edc-tracker.db";
Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(dbPath))!);
builder.Services.AddDbContext<AppDbContext>(o => o.UseSqlite($"Data Source={dbPath}"));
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
    await db.Database.MigrateAsync();
    await DbSeeder.SeedAsync(db);
}

app.UseStaticFiles();
app.MapRazorPages();
app.Run();

public partial class Program { } // for WebApplicationFactory in tests
