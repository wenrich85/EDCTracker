using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata;
using MortgageLaw.EdcTracker.Models;

namespace MortgageLaw.EdcTracker.Data;

public class AppDbContext : DbContext
{
    public AppDbContext(DbContextOptions<AppDbContext> options) : base(options) { }

    public DbSet<LenderClient> Lenders => Set<LenderClient>();
    public DbSet<LenderContact> Contacts => Set<LenderContact>();
    public DbSet<OnboardingRun> Runs => Set<OnboardingRun>();
    public DbSet<WorkflowStep> Steps => Set<WorkflowStep>();
    public DbSet<WorkflowStepEvent> StepEvents => Set<WorkflowStepEvent>();
    public DbSet<WorkflowTemplate> Templates => Set<WorkflowTemplate>();
    public DbSet<EmailDraft> EmailDrafts => Set<EmailDraft>();
    public DbSet<EncompassEnvironment> EncompassEnvironments => Set<EncompassEnvironment>();
    public DbSet<WorkflowSubStep> SubSteps => Set<WorkflowSubStep>();
    public DbSet<Attachment> Attachments => Set<Attachment>();
    public DbSet<SubStepTemplate> SubStepTemplates => Set<SubStepTemplate>();
    public DbSet<SubStepTemplateItem> SubStepTemplateItems => Set<SubStepTemplateItem>();
    public DbSet<SubStepTemplateItemAttachment> SubStepTemplateItemAttachments => Set<SubStepTemplateItemAttachment>();
    public DbSet<RunEvent> RunEvents => Set<RunEvent>();

    protected override void OnModelCreating(ModelBuilder b)
    {
        // All EDC Tracker tables live in the 'edc' schema under the host database (ML5staging).
        // Ignored by the SQLite provider used in tests.
        if (Database.IsSqlServer())
            b.HasDefaultSchema("edc");

        b.Entity<LenderClient>(e =>
        {
            e.HasIndex(x => x.Slug).IsUnique();
            e.HasMany(x => x.Contacts).WithOne().HasForeignKey(c => c.LenderClientId).OnDelete(DeleteBehavior.Cascade);
            e.Navigation(x => x.Contacts).UsePropertyAccessMode(PropertyAccessMode.Field);
        });
        b.Entity<LenderContact>(e => e.HasIndex(x => new { x.LenderClientId, x.Email }).IsUnique());
        b.Entity<OnboardingRun>(e =>
        {
            e.HasMany(x => x.Steps).WithOne().HasForeignKey(s => s.OnboardingRunId).OnDelete(DeleteBehavior.Cascade);
            e.Navigation(x => x.Steps).UsePropertyAccessMode(PropertyAccessMode.Field);
            e.HasIndex(x => new { x.LenderClientId, x.EnvironmentType });
        });
        b.Entity<WorkflowStep>(e =>
        {
            e.HasMany(x => x.Events).WithOne().HasForeignKey(ev => ev.WorkflowStepId).OnDelete(DeleteBehavior.Cascade);
            e.Navigation(x => x.Events).UsePropertyAccessMode(PropertyAccessMode.Field);
            e.HasIndex(x => new { x.OnboardingRunId, x.SequenceNumber });
        });
        b.Entity<WorkflowTemplate>().HasIndex(x => new { x.EnvironmentType, x.Version }).IsUnique();
        b.Entity<EmailDraft>(e =>
        {
            e.HasIndex(x => new { x.OnboardingRunId, x.CreatedUtc });
            e.HasIndex(x => new { x.OnboardingRunId, x.Status });
            e.HasOne<OnboardingRun>().WithMany().HasForeignKey(x => x.OnboardingRunId).OnDelete(DeleteBehavior.Cascade);
            e.HasOne<WorkflowStep>().WithMany().HasForeignKey(x => x.WorkflowStepId).OnDelete(DeleteBehavior.NoAction);
        });
        b.Entity<EncompassEnvironment>(e =>
        {
            e.HasOne<LenderClient>().WithMany().HasForeignKey(x => x.LenderClientId).OnDelete(DeleteBehavior.Cascade);
            e.HasIndex(x => new { x.LenderClientId, x.EnvironmentType }).IsUnique();
        });
        b.Entity<WorkflowSubStep>(e =>
        {
            e.HasOne<WorkflowStep>().WithMany().HasForeignKey(x => x.WorkflowStepId).OnDelete(DeleteBehavior.Cascade);
            e.HasIndex(x => new { x.WorkflowStepId, x.SequenceNumber });
        });

        b.Entity<Attachment>(e =>
        {
            e.HasOne<WorkflowStep>().WithMany().HasForeignKey(x => x.WorkflowStepId).OnDelete(DeleteBehavior.Cascade);
            e.HasOne<WorkflowSubStep>().WithMany().HasForeignKey(x => x.WorkflowSubStepId).OnDelete(DeleteBehavior.NoAction);
            e.HasIndex(x => x.WorkflowStepId);
            e.HasIndex(x => x.WorkflowSubStepId);
        });

        b.Entity<SubStepTemplate>(e =>
        {
            e.HasIndex(x => new { x.TemplateStepKey, x.EnvironmentType }).IsUnique();
        });

        b.Entity<SubStepTemplateItem>(e =>
        {
            e.HasOne<SubStepTemplate>().WithMany().HasForeignKey(x => x.SubStepTemplateId).OnDelete(DeleteBehavior.Cascade);
            e.HasIndex(x => new { x.SubStepTemplateId, x.SequenceNumber });
        });

        b.Entity<SubStepTemplateItemAttachment>(e =>
        {
            e.HasOne<SubStepTemplateItem>().WithMany().HasForeignKey(x => x.SubStepTemplateItemId).OnDelete(DeleteBehavior.Cascade);
            e.HasIndex(x => x.SubStepTemplateItemId);
        });

        b.Entity<RunEvent>(e =>
        {
            e.HasOne<OnboardingRun>().WithMany().HasForeignKey(x => x.OnboardingRunId).OnDelete(DeleteBehavior.Cascade);
            e.HasIndex(x => new { x.OnboardingRunId, x.OccurredUtc });
        });

        foreach (var entity in b.Model.GetEntityTypes())
        {
            var id = entity.FindProperty("Id");
            if (id is not null && id.ClrType == typeof(Guid)) id.ValueGenerated = ValueGenerated.Never;
            foreach (var p in entity.GetProperties())
            {
                var enumType = p.ClrType.IsEnum ? p.ClrType
                    : Nullable.GetUnderlyingType(p.ClrType) is { IsEnum: true } u ? u : null;
                if (enumType is not null) p.SetProviderClrType(typeof(string));
            }
        }
    }
}
