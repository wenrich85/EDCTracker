using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using MortgageLaw.EdcTracker.Data;
using MortgageLaw.EdcTracker.Models;
using MortgageLaw.EdcTracker.Services;
using Xunit;

namespace EdcTracker.Tests;

public class SubStepSyncToTemplateTests : IDisposable
{
    private readonly string _dbPath;
    private readonly AppDbContext _db;
    private readonly WorkflowService _wf;

    public SubStepSyncToTemplateTests()
    {
        _dbPath = Path.Combine(Path.GetTempPath(), $"edc-syncTpl-{Guid.NewGuid():N}.db");
        var opts = new DbContextOptionsBuilder<AppDbContext>().UseSqlite($"Data Source={_dbPath}").Options;
        _db = new AppDbContext(opts);
        _db.Database.EnsureCreated();
        DbSeeder.SeedAsync(_db).GetAwaiter().GetResult();
        _wf = new WorkflowService(_db);
    }

    public void Dispose()
    {
        _db.Dispose();
        try { File.Delete(_dbPath); } catch { }
    }

    private async Task<WorkflowStep> SeedFirstStep()
    {
        var lender = await _wf.CreateLenderAsync("Acme", $"acme-{Guid.NewGuid():N}"[..12], "Dana", "dana@acme.test", startUat: true);
        var run = await _db.Runs.Include(r => r.Steps).FirstAsync(r => r.LenderClientId == lender.Id);
        return run.Steps.OrderBy(s => s.SequenceNumber).First();
    }

    [Fact]
    public async Task SyncSubStep_for_ad_hoc_sub_step_creates_new_template_item_and_links_back()
    {
        var step = await SeedFirstStep();
        var sub = await _wf.AddSubStepAsync(step.Id, "Send marketplace request");
        sub.SourceTemplateItemId.Should().BeNull();

        await _wf.SyncSubStepToTemplateAsync(sub.Id);

        var reloaded = await _db.SubSteps.FindAsync(sub.Id);
        reloaded!.SourceTemplateItemId.Should().NotBeNull();
        var item = await _db.SubStepTemplateItems.FindAsync(reloaded.SourceTemplateItemId!.Value);
        item.Should().NotBeNull();
        item!.DisplayName.Should().Be("Send marketplace request");
    }

    [Fact]
    public async Task SyncSubStep_for_template_linked_sub_step_updates_source_item_when_renamed()
    {
        var step = await SeedFirstStep();
        // Seed a template item by syncing an ad-hoc sub-step, then rename it.
        var sub = await _wf.AddSubStepAsync(step.Id, "Confirm receipt");
        await _wf.SyncSubStepToTemplateAsync(sub.Id);
        var reloaded = await _db.SubSteps.FindAsync(sub.Id);
        var itemId = reloaded!.SourceTemplateItemId!.Value;

        await _wf.RenameSubStepAsync(sub.Id, "Confirm delivery receipt");
        await _wf.SyncSubStepToTemplateAsync(sub.Id);

        var item = await _db.SubStepTemplateItems.FindAsync(itemId);
        item!.DisplayName.Should().Be("Confirm delivery receipt");
    }

    [Fact]
    public async Task SyncSubStep_is_a_noop_when_template_item_already_matches()
    {
        var step = await SeedFirstStep();
        var sub = await _wf.AddSubStepAsync(step.Id, "Identical thing");
        await _wf.SyncSubStepToTemplateAsync(sub.Id);

        var eventsBefore = await _db.StepEvents
            .CountAsync(e => e.WorkflowStepId == step.Id && e.EventType == AuditEventType.SubStepSyncedToTemplate);

        // Sync again with no changes — should write zero new events.
        await _wf.SyncSubStepToTemplateAsync(sub.Id);

        var eventsAfter = await _db.StepEvents
            .CountAsync(e => e.WorkflowStepId == step.Id && e.EventType == AuditEventType.SubStepSyncedToTemplate);

        eventsAfter.Should().Be(eventsBefore);
    }

    [Fact]
    public async Task SyncSubStep_writes_SubStepSyncedToTemplate_audit_event_on_ad_hoc_promotion()
    {
        var step = await SeedFirstStep();
        var sub = await _wf.AddSubStepAsync(step.Id, "New thing");
        await _wf.SyncSubStepToTemplateAsync(sub.Id);

        var events = await _db.StepEvents
            .Where(e => e.WorkflowStepId == step.Id && e.EventType == AuditEventType.SubStepSyncedToTemplate)
            .ToListAsync();
        events.Should().HaveCount(1);
        events[0].PayloadJson.Should().Contain("\"action\":\"added\"");
    }

    [Fact]
    public async Task SyncSubStep_creates_template_if_none_exists_for_step_key()
    {
        var step = await SeedFirstStep();
        // Make sure no template exists yet for this step key
        var preExisting = await _db.SubStepTemplates
            .AnyAsync(t => t.TemplateStepKey == step.TemplateStepKey && t.EnvironmentType == EnvironmentType.UAT);
        preExisting.Should().BeFalse();

        var sub = await _wf.AddSubStepAsync(step.Id, "Bootstrap item");
        await _wf.SyncSubStepToTemplateAsync(sub.Id);

        var template = await _db.SubStepTemplates
            .FirstOrDefaultAsync(t => t.TemplateStepKey == step.TemplateStepKey && t.EnvironmentType == EnvironmentType.UAT);
        template.Should().NotBeNull();
    }
}
