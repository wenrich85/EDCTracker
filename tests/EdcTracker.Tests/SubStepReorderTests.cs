using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using MortgageLaw.EdcTracker.Data;
using MortgageLaw.EdcTracker.Models;
using MortgageLaw.EdcTracker.Services;
using Xunit;

namespace EdcTracker.Tests;

public class SubStepReorderTests : IDisposable
{
    private readonly string _dbPath;
    private readonly AppDbContext _db;
    private readonly WorkflowService _wf;

    public SubStepReorderTests()
    {
        _dbPath = Path.Combine(Path.GetTempPath(), $"edc-reorder-{Guid.NewGuid():N}.db");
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

    private async Task<(Guid stepId, WorkflowSubStep a, WorkflowSubStep b, WorkflowSubStep c)> SeedThreeSubSteps()
    {
        var lender = await _wf.CreateLenderAsync("Acme", $"acme-{Guid.NewGuid():N}"[..12], "Dana", "dana@acme.test", startUat: true);
        var run = await _db.Runs.Include(r => r.Steps).FirstAsync(r => r.LenderClientId == lender.Id);
        var step1 = run.Steps.OrderBy(s => s.SequenceNumber).First();
        var a = await _wf.AddSubStepAsync(step1.Id, "Alpha");
        var b = await _wf.AddSubStepAsync(step1.Id, "Beta");
        var c = await _wf.AddSubStepAsync(step1.Id, "Gamma");
        return (step1.Id, a, b, c);
    }

    [Fact]
    public async Task MoveSubStep_down_swaps_sequence_with_next_neighbor()
    {
        var (_, a, b, _) = await SeedThreeSubSteps();
        var aSeq = a.SequenceNumber;
        var bSeq = b.SequenceNumber;

        await _wf.MoveSubStepAsync(a.Id, direction: 1);

        var aReloaded = await _db.SubSteps.FindAsync(a.Id);
        var bReloaded = await _db.SubSteps.FindAsync(b.Id);
        aReloaded!.SequenceNumber.Should().Be(bSeq);
        bReloaded!.SequenceNumber.Should().Be(aSeq);
    }

    [Fact]
    public async Task MoveSubStep_up_swaps_sequence_with_previous_neighbor()
    {
        var (_, _, b, c) = await SeedThreeSubSteps();
        var bSeq = b.SequenceNumber;
        var cSeq = c.SequenceNumber;

        await _wf.MoveSubStepAsync(c.Id, direction: -1);

        var bReloaded = await _db.SubSteps.FindAsync(b.Id);
        var cReloaded = await _db.SubSteps.FindAsync(c.Id);
        cReloaded!.SequenceNumber.Should().Be(bSeq);
        bReloaded!.SequenceNumber.Should().Be(cSeq);
    }

    [Fact]
    public async Task MoveSubStep_at_top_with_up_direction_is_a_noop()
    {
        var (_, a, _, _) = await SeedThreeSubSteps();
        var before = a.SequenceNumber;
        await _wf.MoveSubStepAsync(a.Id, direction: -1);
        var aReloaded = await _db.SubSteps.FindAsync(a.Id);
        aReloaded!.SequenceNumber.Should().Be(before);
    }

    [Fact]
    public async Task MoveSubStep_at_bottom_with_down_direction_is_a_noop()
    {
        var (_, _, _, c) = await SeedThreeSubSteps();
        var before = c.SequenceNumber;
        await _wf.MoveSubStepAsync(c.Id, direction: 1);
        var cReloaded = await _db.SubSteps.FindAsync(c.Id);
        cReloaded!.SequenceNumber.Should().Be(before);
    }

    [Fact]
    public async Task MoveSubStep_rejects_invalid_direction()
    {
        var (_, a, _, _) = await SeedThreeSubSteps();
        var act = () => _wf.MoveSubStepAsync(a.Id, direction: 2);
        await act.Should().ThrowAsync<WorkflowException>().WithMessage("*Direction*");
    }

    [Fact]
    public async Task MoveSubStep_writes_SubStepReordered_audit_event()
    {
        var (stepId, a, _, _) = await SeedThreeSubSteps();
        await _wf.MoveSubStepAsync(a.Id, direction: 1);
        var events = await _db.StepEvents
            .Where(e => e.WorkflowStepId == stepId && e.EventType == AuditEventType.SubStepReordered)
            .ToListAsync();
        events.Should().HaveCount(1);
    }
}
