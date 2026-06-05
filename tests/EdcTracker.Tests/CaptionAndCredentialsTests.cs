using FluentAssertions;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.Http;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using MortgageLaw.EdcTracker.Data;
using MortgageLaw.EdcTracker.Models;
using MortgageLaw.EdcTracker.Services;
using MortgageLaw.EdcTracker.Services.Encompass;
using Xunit;

namespace EdcTracker.Tests;

public class CaptionAndCredentialsTests : IDisposable
{
    private readonly string _dbPath;
    private readonly string _artifactRoot;
    private readonly AppDbContext _db;
    private readonly WorkflowService _wf;
    private readonly AttachmentService _attach;
    private readonly TemplateAttachmentService _tplAttach;
    private readonly EncompassProbeService _probe;

    public CaptionAndCredentialsTests()
    {
        _dbPath = Path.Combine(Path.GetTempPath(), $"edc-capcred-{Guid.NewGuid():N}.db");
        _artifactRoot = Path.Combine(Path.GetTempPath(), $"edc-artifacts-{Guid.NewGuid():N}");
        Directory.CreateDirectory(_artifactRoot);

        var opts = new DbContextOptionsBuilder<AppDbContext>().UseSqlite($"Data Source={_dbPath}").Options;
        _db = new AppDbContext(opts);
        _db.Database.EnsureCreated();
        DbSeeder.SeedAsync(_db).GetAwaiter().GetResult();

        var storageOpts = Options.Create(new AttachmentStorageOptions { RootPath = _artifactRoot, MaxBytes = 10_000_000 });
        _wf = new WorkflowService(_db);
        _attach = new AttachmentService(_db, storageOpts, _wf);
        _tplAttach = new TemplateAttachmentService(_db, storageOpts);

        var dp = DataProtectionProvider.Create("edc-test");
        var cipher = new CredentialCipher(dp);
        var client = new StubEncompassClient();
        _probe = new EncompassProbeService(_db, _wf, client, cipher);
    }

    public void Dispose()
    {
        _db.Dispose();
        try { File.Delete(_dbPath); } catch { }
        try { if (Directory.Exists(_artifactRoot)) Directory.Delete(_artifactRoot, recursive: true); } catch { }
    }

    private async Task<(LenderClient lender, WorkflowStep step)> SeedRunWithStep()
    {
        var lender = await _wf.CreateLenderAsync("Acme", $"acme-{Guid.NewGuid():N}"[..12], "Dana", "dana@acme.test", startUat: true);
        var run = await _db.Runs.Include(r => r.Steps).FirstAsync(r => r.LenderClientId == lender.Id);
        return (lender, run.Steps.First());
    }

    private async Task<Attachment> UploadOne(Guid stepId, string caption = "initial")
    {
        var file = new FormFile(new MemoryStream(new byte[] { 1, 2, 3 }), 0, 3, "file", "doc.txt")
        {
            Headers = new HeaderDictionary(),
            ContentType = "text/plain",
        };
        return await _attach.UploadAsync(stepId, null, file, caption);
    }

    private async Task<(SubStepTemplate template, SubStepTemplateItem item)> SeedTemplateItem()
    {
        var template = SubStepTemplate.Create("request_credentials", EnvironmentType.UAT);
        _db.SubStepTemplates.Add(template);
        var item = SubStepTemplateItem.Create(template.Id, "Verify approval", 1, OwnerRole.MortgageLaw);
        _db.SubStepTemplateItems.Add(item);
        await _db.SaveChangesAsync();
        return (template, item);
    }

    private async Task<SubStepTemplateItemAttachment> UploadTemplatePhoto(Guid itemId, string caption = "initial")
    {
        var file = new FormFile(new MemoryStream(new byte[] { 1, 2, 3 }), 0, 3, "file", "hero.png")
        {
            Headers = new HeaderDictionary(),
            ContentType = "image/png",
        };
        return await _tplAttach.UploadAsync(itemId, file, caption);
    }

    // ============ Workflow attachment captions ============

    [Fact]
    public async Task EditCaptionAsync_persists_new_caption()
    {
        var (_, step) = await SeedRunWithStep();
        var att = await UploadOne(step.Id, "first");

        await _attach.EditCaptionAsync(att.Id, "updated");

        var reloaded = await _db.Attachments.AsNoTracking().FirstAsync(a => a.Id == att.Id);
        reloaded.Caption.Should().Be("updated");
    }

    [Fact]
    public async Task EditCaptionAsync_clears_on_whitespace()
    {
        var (_, step) = await SeedRunWithStep();
        var att = await UploadOne(step.Id, "first");

        await _attach.EditCaptionAsync(att.Id, "   ");

        var reloaded = await _db.Attachments.AsNoTracking().FirstAsync(a => a.Id == att.Id);
        reloaded.Caption.Should().BeNull();
    }

    // ============ Template photo captions ============

    [Fact]
    public async Task Template_EditCaptionAsync_persists_new_caption()
    {
        var (_, item) = await SeedTemplateItem();
        var photo = await UploadTemplatePhoto(item.Id, "first");

        await _tplAttach.EditCaptionAsync(photo.Id, "marketplace example");

        var reloaded = await _db.SubStepTemplateItemAttachments.AsNoTracking().FirstAsync(a => a.Id == photo.Id);
        reloaded.Caption.Should().Be("marketplace example");
    }

    [Fact]
    public async Task Template_EditCaptionAsync_throws_when_attachment_missing()
    {
        var act = () => _tplAttach.EditCaptionAsync(Guid.NewGuid(), "x");
        await act.Should().ThrowAsync<WorkflowException>().WithMessage("*not found*");
    }

    // ============ Credentials delete ============

    [Fact]
    public async Task DeleteCredentialsAsync_removes_environment_row()
    {
        var (lender, _) = await SeedRunWithStep();
        var env = await _probe.SaveCredentialsAsync(lender.Id, EnvironmentType.UAT, "instance-1", "client-id", "client-secret");

        await _probe.DeleteCredentialsAsync(env.Id);

        (await _db.EncompassEnvironments.AnyAsync(e => e.Id == env.Id)).Should().BeFalse();
    }

    [Fact]
    public async Task DeleteCredentialsAsync_throws_when_missing()
    {
        var act = () => _probe.DeleteCredentialsAsync(Guid.NewGuid());
        await act.Should().ThrowAsync<WorkflowException>().WithMessage("*not found*");
    }

    [Fact]
    public async Task DeleteCredentialsAsync_preserves_unrelated_envs_for_same_lender()
    {
        var (lender, _) = await SeedRunWithStep();
        var uat = await _probe.SaveCredentialsAsync(lender.Id, EnvironmentType.UAT, "instance-uat", "client-id", "client-secret");
        var prod = await _probe.SaveCredentialsAsync(lender.Id, EnvironmentType.Production, "instance-prod", "client-id-2", "client-secret-2");

        await _probe.DeleteCredentialsAsync(uat.Id);

        (await _db.EncompassEnvironments.AnyAsync(e => e.Id == prod.Id)).Should().BeTrue();
    }

    [Fact]
    public async Task DeleteCredentialsAsync_preserves_other_lenders_credentials()
    {
        var (acme, _) = await SeedRunWithStep();
        var bravo = await _wf.CreateLenderAsync("Bravo", "bravo", "Bobby", "bobby@bravo.test", startUat: false);
        var acmeCreds = await _probe.SaveCredentialsAsync(acme.Id, EnvironmentType.UAT, "instance-acme", "c1", "s1");
        var bravoCreds = await _probe.SaveCredentialsAsync(bravo.Id, EnvironmentType.UAT, "instance-bravo", "c2", "s2");

        await _probe.DeleteCredentialsAsync(acmeCreds.Id);

        (await _db.EncompassEnvironments.AnyAsync(e => e.Id == bravoCreds.Id)).Should().BeTrue();
    }

    // ---- Stub Encompass client (no HTTP) ----
    private sealed class StubEncompassClient : IEncompassClient
    {
        public Task<EncompassTokenResult> AcquireTokenAsync(string clientId, string clientSecret, string instanceId, CancellationToken ct = default)
            => Task.FromResult(new EncompassTokenResult(true, 200, null, null, null));
    }
}
