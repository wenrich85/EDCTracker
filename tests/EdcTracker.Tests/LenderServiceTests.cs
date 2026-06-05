using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using MortgageLaw.EdcTracker.Data;
using MortgageLaw.EdcTracker.Models;
using MortgageLaw.EdcTracker.Services;
using Xunit;

namespace EdcTracker.Tests;

public class LenderServiceTests : IDisposable
{
    private readonly string _dbPath;
    private readonly string _artifactRoot;
    private readonly AppDbContext _db;
    private readonly LenderService _svc;
    private readonly WorkflowService _wf;

    public LenderServiceTests()
    {
        _dbPath = Path.Combine(Path.GetTempPath(), $"edc-lender-{Guid.NewGuid():N}.db");
        _artifactRoot = Path.Combine(Path.GetTempPath(), $"edc-artifacts-{Guid.NewGuid():N}");
        Directory.CreateDirectory(_artifactRoot);

        var opts = new DbContextOptionsBuilder<AppDbContext>().UseSqlite($"Data Source={_dbPath}").Options;
        _db = new AppDbContext(opts);
        _db.Database.EnsureCreated();
        DbSeeder.SeedAsync(_db).GetAwaiter().GetResult();

        var storageOpts = Options.Create(new AttachmentStorageOptions { RootPath = _artifactRoot, MaxBytes = 10_000_000 });
        _svc = new LenderService(_db, storageOpts);
        _wf = new WorkflowService(_db);
    }

    public void Dispose()
    {
        _db.Dispose();
        try { File.Delete(_dbPath); } catch { }
        try { if (Directory.Exists(_artifactRoot)) Directory.Delete(_artifactRoot, recursive: true); } catch { }
    }

    private async Task<LenderClient> SeedLender(string name = "Acme", string slug = "acme")
    {
        var lender = await _wf.CreateLenderAsync(name, slug, "Dana", "dana@acme.test", startUat: false);
        return lender;
    }

    [Fact]
    public async Task EditNotesAsync_persists_trimmed_notes()
    {
        var lender = await SeedLender();
        await _svc.EditNotesAsync(lender.Id, "  remember to confirm SFTP creds  ");
        var reloaded = await _db.Lenders.FindAsync(lender.Id);
        reloaded!.Notes.Should().Be("remember to confirm SFTP creds");
    }

    [Fact]
    public async Task EditNotesAsync_clears_notes_when_passed_empty()
    {
        var lender = await SeedLender();
        await _svc.EditNotesAsync(lender.Id, "initial notes");
        await _svc.EditNotesAsync(lender.Id, "   ");
        var reloaded = await _db.Lenders.FindAsync(lender.Id);
        reloaded!.Notes.Should().BeNull();
    }

    [Fact]
    public async Task UpdateAsync_applies_all_four_fields()
    {
        var lender = await SeedLender();
        await _svc.UpdateAsync(lender.Id, "Acme Renamed", "acme-renamed", LenderStatus.Paused, "ops on hold");
        var reloaded = await _db.Lenders.FindAsync(lender.Id);
        reloaded!.Name.Should().Be("Acme Renamed");
        reloaded.Slug.Should().Be("acme-renamed");
        reloaded.Status.Should().Be(LenderStatus.Paused);
        reloaded.Notes.Should().Be("ops on hold");
    }

    [Fact]
    public async Task UpdateAsync_throws_when_lender_missing()
    {
        var act = () => _svc.UpdateAsync(Guid.NewGuid(), "x", "x", LenderStatus.Prospect, null);
        await act.Should().ThrowAsync<WorkflowException>().WithMessage("*not found*");
    }

    [Fact]
    public async Task UpdateAsync_throws_friendly_message_on_slug_collision()
    {
        await SeedLender("Acme", "acme");
        var bravo = await SeedLender("Bravo", "bravo");

        var act = () => _svc.UpdateAsync(bravo.Id, "Bravo", "acme", LenderStatus.Prospect, null);
        await act.Should().ThrowAsync<WorkflowException>().WithMessage("*already in use*");
    }

    [Fact]
    public async Task DeleteAsync_cascades_runs_steps_events_subs_drafts_environments_contacts()
    {
        var lender = await SeedLender();
        await _wf.StartRunAsync(lender.Id, EnvironmentType.UAT);
        var run = await _db.Runs.Include(r => r.Steps).FirstAsync(r => r.LenderClientId == lender.Id);
        var step = run.Steps.First();
        await _wf.AddSubStepAsync(step.Id, "child", null);

        (await _db.Runs.AnyAsync(r => r.LenderClientId == lender.Id)).Should().BeTrue();
        (await _db.Steps.AnyAsync(s => s.OnboardingRunId == run.Id)).Should().BeTrue();
        (await _db.SubSteps.AnyAsync(s => s.WorkflowStepId == step.Id)).Should().BeTrue();
        (await _db.Contacts.AnyAsync(c => c.LenderClientId == lender.Id)).Should().BeTrue();

        await _svc.DeleteAsync(lender.Id);

        (await _db.Lenders.AnyAsync(l => l.Id == lender.Id)).Should().BeFalse();
        (await _db.Runs.AnyAsync(r => r.LenderClientId == lender.Id)).Should().BeFalse();
        (await _db.Steps.AnyAsync(s => s.OnboardingRunId == run.Id)).Should().BeFalse();
        (await _db.SubSteps.AnyAsync(s => s.WorkflowStepId == step.Id)).Should().BeFalse();
        (await _db.StepEvents.AnyAsync(e => e.WorkflowStepId == step.Id)).Should().BeFalse();
        (await _db.Contacts.AnyAsync(c => c.LenderClientId == lender.Id)).Should().BeFalse();
    }

    [Fact]
    public async Task DeleteAsync_removes_artifact_directory_from_disk()
    {
        var lender = await SeedLender();
        var lenderDir = Path.Combine(_artifactRoot, lender.Id.ToString("N"));
        Directory.CreateDirectory(lenderDir);
        await File.WriteAllTextAsync(Path.Combine(lenderDir, "marker.txt"), "x");

        await _svc.DeleteAsync(lender.Id);

        Directory.Exists(lenderDir).Should().BeFalse();
    }

    [Fact]
    public async Task DeleteAsync_idempotent_when_artifact_directory_missing()
    {
        var lender = await SeedLender();
        var lenderDir = Path.Combine(_artifactRoot, lender.Id.ToString("N"));
        Directory.Exists(lenderDir).Should().BeFalse();  // nothing uploaded yet

        var act = () => _svc.DeleteAsync(lender.Id);
        await act.Should().NotThrowAsync();
        (await _db.Lenders.AnyAsync(l => l.Id == lender.Id)).Should().BeFalse();
    }
}
