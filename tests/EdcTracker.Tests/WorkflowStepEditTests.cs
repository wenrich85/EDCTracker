using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using MortgageLaw.EdcTracker.Data;
using MortgageLaw.EdcTracker.Models;
using MortgageLaw.EdcTracker.Services;
using Xunit;

namespace EdcTracker.Tests;

public class WorkflowStepEditTests : IDisposable
{
    private readonly string _dbPath;
    private readonly AppDbContext _db;
    private readonly WorkflowService _wf;

    public WorkflowStepEditTests()
    {
        _dbPath = Path.Combine(Path.GetTempPath(), $"edc-step-edit-{Guid.NewGuid():N}.db");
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

    private static OnboardingRun MakeRun(int stepCount = 3, OwnerRole owner = OwnerRole.MortgageLaw)
    {
        var defs = Enumerable.Range(1, stepCount).Select(i => ($"key_{i}", $"Step {i}", owner));
        return OnboardingRun.Create(Guid.NewGuid(), EnvironmentType.UAT, Guid.NewGuid(), 1, defs);
    }

    private async Task<(LenderClient lender, OnboardingRun run, WorkflowStep step)> SeedRun()
    {
        var lender = await _wf.CreateLenderAsync("Acme", $"acme-{Guid.NewGuid():N}"[..12], "Dana", "dana@acme.test", startUat: true);
        var run = await _db.Runs.Include(r => r.Steps).FirstAsync(r => r.LenderClientId == lender.Id);
        var step = run.Steps.OrderBy(s => s.SequenceNumber).First();
        return (lender, run, step);
    }

    // -------- Domain invariants (6) --------

    [Fact]
    public void Rename_rejects_empty_or_whitespace()
    {
        var run = MakeRun();
        var act = () => run.RenameStep(run.Steps[0].Id, "   ", ActorType.User);
        act.Should().Throw<WorkflowException>().WithMessage("*display name is required*");
    }

    [Fact]
    public void Rename_rejects_over_200_chars()
    {
        var run = MakeRun();
        var act = () => run.RenameStep(run.Steps[0].Id, new string('x', 201), ActorType.User);
        act.Should().Throw<WorkflowException>().WithMessage("*too long*");
    }

    [Fact]
    public void Rename_emits_StepRenamed_event_with_from_to_payload()
    {
        var run = MakeRun();
        run.RenameStep(run.Steps[0].Id, "Renamed Step", ActorType.User);
        var step = run.Steps[0];
        step.DisplayName.Should().Be("Renamed Step");
        var ev = step.Events.Single();
        ev.EventType.Should().Be(AuditEventType.StepRenamed);
        ev.PayloadJson.Should().Contain("\"from\":\"Step 1\"");
        ev.PayloadJson.Should().Contain("\"to\":\"Renamed Step\"");
    }

    [Fact]
    public void SetNotes_clears_on_empty_and_emits_NotesEdited()
    {
        var run = MakeRun();
        run.SetStepNotes(run.Steps[0].Id, "hello world", ActorType.User);
        run.Steps[0].Notes.Should().Be("hello world");
        run.Steps[0].Events.Last().EventType.Should().Be(AuditEventType.NotesEdited);

        run.SetStepNotes(run.Steps[0].Id, "   ", ActorType.User);
        run.Steps[0].Notes.Should().BeNull();
    }

    [Fact]
    public void SetNotes_rejects_over_5000_chars()
    {
        var run = MakeRun();
        var act = () => run.SetStepNotes(run.Steps[0].Id, new string('y', 5001), ActorType.User);
        act.Should().Throw<WorkflowException>().WithMessage("*too long*");
    }

    [Fact]
    public void EditBlockerReason_rejects_when_status_is_not_Blocked()
    {
        var run = MakeRun();
        run.Start();
        var act = () => run.EditStepBlockerReason(run.Steps[0].Id, "new reason", ActorType.User);
        act.Should().Throw<WorkflowException>().WithMessage("*only be edited while the step is Blocked*");
    }

    // -------- Humanizer (3) --------

    [Fact]
    public void Timeline_humanizes_StepRenamed_with_quoted_new_name()
    {
        var run = MakeRun();
        run.Start();
        run.RenameStep(run.Steps[0].Id, "Updated Title", ActorType.User);
        var items = CardModelProjection.AuditTimeline(run.Steps[0]);
        items.Should().Contain(i => i.Text.Contains("Updated Title") && i.Text.Contains("renamed"));
    }

    [Fact]
    public void Timeline_humanizes_NotesEdited()
    {
        var run = MakeRun();
        run.Start();
        run.SetStepNotes(run.Steps[0].Id, "edited", ActorType.User);
        var items = CardModelProjection.AuditTimeline(run.Steps[0]);
        items.Should().Contain(i => i.Text == "Notes edited" && i.Icon == "note");
    }

    [Fact]
    public void Timeline_humanizes_BlockerReasonEdited()
    {
        var run = MakeRun();
        run.Start();
        run.AdvanceStep(run.Steps[0].Id, StepStatus.Blocked, ActorType.User, blockerReason: "initial reason");
        run.EditStepBlockerReason(run.Steps[0].Id, "updated reason", ActorType.User);
        var items = CardModelProjection.AuditTimeline(run.Steps[0]);
        items.Should().Contain(i => i.Text == "Blocker reason updated" && i.Icon == "alert");
    }

    // -------- Service integration (3) --------

    [Fact]
    public async Task RenameStepAsync_persists_DisplayName_change()
    {
        var (_, _, step) = await SeedRun();
        await _wf.RenameStepAsync(step.Id, "Persisted Rename");
        var reloaded = await _db.Steps.AsNoTracking().FirstAsync(s => s.Id == step.Id);
        reloaded.DisplayName.Should().Be("Persisted Rename");
    }

    [Fact]
    public async Task SetStepNotesAsync_persists_Notes_change_and_overwrites_existing()
    {
        var (_, _, step) = await SeedRun();
        await _wf.AddNoteAsync(step.Id, "first append");
        await _wf.SetStepNotesAsync(step.Id, "replaced");
        var reloaded = await _db.Steps.AsNoTracking().FirstAsync(s => s.Id == step.Id);
        reloaded.Notes.Should().Be("replaced");
    }

    [Fact]
    public async Task EditStepBlockerReasonAsync_persists_BlockerReason_only_when_Blocked()
    {
        var (_, _, step) = await SeedRun();
        await _wf.AdvanceStepAsync(step.Id, StepStatus.Blocked, note: null, blockerReason: "initial");
        await _wf.EditStepBlockerReasonAsync(step.Id, "updated");
        var reloaded = await _db.Steps.AsNoTracking().FirstAsync(s => s.Id == step.Id);
        reloaded.BlockerReason.Should().Be("updated");
    }
}
