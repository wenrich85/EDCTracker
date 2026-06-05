using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using MortgageLaw.EdcTracker.Data;
using MortgageLaw.EdcTracker.Models;
using MortgageLaw.EdcTracker.Services;
using Xunit;

namespace EdcTracker.Tests;

public class Tier1PolishTests : IDisposable
{
    private readonly string _dbPath;
    private readonly string _artifactRoot;
    private readonly AppDbContext _db;
    private readonly SubStepTemplateService _svc;

    public Tier1PolishTests()
    {
        _dbPath = Path.Combine(Path.GetTempPath(), $"edc-tier1-{Guid.NewGuid():N}.db");
        _artifactRoot = Path.Combine(Path.GetTempPath(), $"edc-artifacts-{Guid.NewGuid():N}");
        Directory.CreateDirectory(_artifactRoot);

        var opts = new DbContextOptionsBuilder<AppDbContext>().UseSqlite($"Data Source={_dbPath}").Options;
        _db = new AppDbContext(opts);
        _db.Database.EnsureCreated();
        DbSeeder.SeedAsync(_db).GetAwaiter().GetResult();

        var storageOpts = Options.Create(new AttachmentStorageOptions { RootPath = _artifactRoot, MaxBytes = 10_000_000 });
        _svc = new SubStepTemplateService(_db, storageOpts);
    }

    public void Dispose()
    {
        _db.Dispose();
        try { File.Delete(_dbPath); } catch { }
        try { if (Directory.Exists(_artifactRoot)) Directory.Delete(_artifactRoot, recursive: true); } catch { }
    }

    private static OnboardingRun MakeRun(int stepCount = 2)
    {
        var defs = Enumerable.Range(1, stepCount).Select(i => ($"key_{i}", $"Step {i}", OwnerRole.MortgageLaw));
        return OnboardingRun.Create(Guid.NewGuid(), EnvironmentType.UAT, Guid.NewGuid(), 1, defs);
    }

    // ============ TouchUpdated regression ============

    [Fact]
    public async Task DeleteItemAsync_touches_parent_template_UpdatedUtc()
    {
        var added = await _svc.AddItemAsync("request_credentials", EnvironmentType.UAT, "Initial item", OwnerRole.MortgageLaw);
        var template = await _svc.GetAsync("request_credentials", EnvironmentType.UAT);
        var before = template!.UpdatedUtc;

        await Task.Delay(20);

        await _svc.DeleteItemAsync(added.Id);

        var reloaded = await _db.SubStepTemplates.AsNoTracking().FirstAsync(t => t.Id == template.Id);
        reloaded.UpdatedUtc.Should().BeAfter(before);
    }

    // ============ Humanizer (8 tests) ============

    [Fact]
    public void Timeline_humanizes_SubStepAdded()
    {
        var run = MakeRun();
        run.Start();
        var step = run.Steps[0];
        run.AppendStepSystemEvent(step.Id, AuditEventType.SubStepAdded, "{\"subStepId\":\"" + Guid.NewGuid() + "\",\"name\":\"Verify approval\"}");
        var items = CardModelProjection.AuditTimeline(step);
        items.Should().Contain(i => i.Text.Contains("Verify approval") && i.Text.Contains("added") && i.Icon == "play");
    }

    [Fact]
    public void Timeline_humanizes_SubStepRenamed()
    {
        var run = MakeRun();
        run.Start();
        var step = run.Steps[0];
        run.AppendStepSystemEvent(step.Id, AuditEventType.SubStepRenamed, "{\"subStepId\":\"" + Guid.NewGuid() + "\",\"from\":\"Old\",\"to\":\"New Name\"}");
        var items = CardModelProjection.AuditTimeline(step);
        items.Should().Contain(i => i.Text.Contains("New Name") && i.Text.Contains("renamed") && i.Icon == "edit");
    }

    [Fact]
    public void Timeline_humanizes_SubStepOwnerChanged()
    {
        var run = MakeRun();
        run.Start();
        var step = run.Steps[0];
        run.AppendStepSystemEvent(step.Id, AuditEventType.SubStepOwnerChanged, "{\"subStepId\":\"" + Guid.NewGuid() + "\",\"to\":\"LenderAdmin\"}");
        var items = CardModelProjection.AuditTimeline(step);
        items.Should().Contain(i => i.Text.Contains("LenderAdmin") && i.Text.Contains("owner") && i.Icon == "user");
    }

    [Fact]
    public void Timeline_humanizes_SubStepStatusChanged()
    {
        var run = MakeRun();
        run.Start();
        var step = run.Steps[0];
        run.AppendStepSystemEvent(step.Id, AuditEventType.SubStepStatusChanged, "{\"subStepId\":\"" + Guid.NewGuid() + "\",\"from\":\"NotStarted\",\"to\":\"InProgress\"}");
        var items = CardModelProjection.AuditTimeline(step);
        items.Should().Contain(i => i.Text.Contains("NotStarted") && i.Text.Contains("InProgress") && i.Icon == "progress");
    }

    [Fact]
    public void Timeline_humanizes_SubStepNoteAdded()
    {
        var run = MakeRun();
        run.Start();
        var step = run.Steps[0];
        run.AppendStepSystemEvent(step.Id, AuditEventType.SubStepNoteAdded, "{\"subStepId\":\"" + Guid.NewGuid() + "\"}");
        var items = CardModelProjection.AuditTimeline(step);
        items.Should().Contain(i => i.Text == "Sub-step note added" && i.Icon == "note");
    }

    [Fact]
    public void Timeline_humanizes_SubStepDeleted()
    {
        var run = MakeRun();
        run.Start();
        var step = run.Steps[0];
        run.AppendStepSystemEvent(step.Id, AuditEventType.SubStepDeleted, "{\"subStepId\":\"" + Guid.NewGuid() + "\",\"name\":\"Verify approval\"}");
        var items = CardModelProjection.AuditTimeline(step);
        items.Should().Contain(i => i.Text.Contains("Verify approval") && i.Text.Contains("deleted") && i.Icon == "x");
    }

    [Fact]
    public void Timeline_humanizes_AttachmentUploaded()
    {
        var run = MakeRun();
        run.Start();
        var step = run.Steps[0];
        run.AppendStepSystemEvent(step.Id, AuditEventType.AttachmentUploaded, "{\"attachmentId\":\"" + Guid.NewGuid() + "\",\"originalFileName\":\"screenshot.png\"}");
        var items = CardModelProjection.AuditTimeline(step);
        items.Should().Contain(i => i.Text.Contains("screenshot.png") && i.Text.Contains("uploaded") && i.Icon == "paperclip");
    }

    [Fact]
    public void Timeline_humanizes_AttachmentDeleted()
    {
        var run = MakeRun();
        run.Start();
        var step = run.Steps[0];
        run.AppendStepSystemEvent(step.Id, AuditEventType.AttachmentDeleted, "{\"attachmentId\":\"" + Guid.NewGuid() + "\",\"originalFileName\":\"old.pdf\"}");
        var items = CardModelProjection.AuditTimeline(step);
        items.Should().Contain(i => i.Text.Contains("old.pdf") && i.Text.Contains("removed") && i.Icon == "x");
    }
}
