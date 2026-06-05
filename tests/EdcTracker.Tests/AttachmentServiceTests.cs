using System.Text;
using System.Text.Json;
using FluentAssertions;
using Microsoft.AspNetCore.Http;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using MortgageLaw.EdcTracker.Data;
using MortgageLaw.EdcTracker.Models;
using MortgageLaw.EdcTracker.Services;
using Xunit;

namespace EdcTracker.Tests;

public class AttachmentServiceTests : IDisposable
{
    private readonly string _root;
    private readonly string _dbPath;
    private readonly AppDbContext _db;
    private readonly WorkflowService _wf;
    private readonly AttachmentService _svc;

    public AttachmentServiceTests()
    {
        _root = Path.Combine(Path.GetTempPath(), $"edc-att-{Guid.NewGuid():N}");
        Directory.CreateDirectory(_root);

        _dbPath = Path.Combine(Path.GetTempPath(), $"edc-att-{Guid.NewGuid():N}.db");
        var opts = new DbContextOptionsBuilder<AppDbContext>().UseSqlite($"Data Source={_dbPath}").Options;
        _db = new AppDbContext(opts);
        _db.Database.EnsureCreated();
        DbSeeder.SeedAsync(_db).GetAwaiter().GetResult();
        _wf = new WorkflowService(_db);
        var options = Options.Create(new AttachmentStorageOptions { RootPath = _root, MaxBytes = 1024 * 1024 });
        _svc = new AttachmentService(_db, options, _wf);
    }

    public void Dispose()
    {
        _db.Dispose();
        try { File.Delete(_dbPath); } catch { }
        try { Directory.Delete(_root, recursive: true); } catch { }
    }

    private async Task<(LenderClient lender, WorkflowStep step)> NewLenderAndStep1()
    {
        var lender = await _wf.CreateLenderAsync("Acme",
            $"acme-{Guid.NewGuid():N}"[..12], "Dana", "dana@acme.test", startUat: true);
        var run = await _db.Runs.Include(r => r.Steps).FirstAsync(r => r.LenderClientId == lender.Id);
        var step1 = run.Steps.Single(s => s.SequenceNumber == 1);
        return (lender, step1);
    }

    private static IFormFile MakeFile(string name, string contentType, byte[] bytes)
    {
        var stream = new MemoryStream(bytes);
        return new FormFile(stream, 0, bytes.Length, "file", name)
        {
            Headers = new HeaderDictionary(),
            ContentType = contentType,
        };
    }

    [Fact]
    public async Task Upload_creates_row_and_file_on_disk()
    {
        var (lender, step) = await NewLenderAndStep1();
        var bytes = Encoding.UTF8.GetBytes("hello world");
        var file = MakeFile("hello.txt", "text/plain", bytes);

        var att = await _svc.UploadAsync(step.Id, subStepId: null, file: file, caption: "greeting");

        att.Should().NotBeNull();
        att.OriginalFileName.Should().Be("hello.txt");
        att.WorkflowStepId.Should().Be(step.Id);
        att.WorkflowSubStepId.Should().BeNull();
        att.SizeBytes.Should().Be(bytes.Length);
        att.Caption.Should().Be("greeting");

        var expectedDir = Path.Combine(_root, lender.Id.ToString("N"), step.Id.ToString("N"));
        Directory.Exists(expectedDir).Should().BeTrue();
        var expectedPath = Path.Combine(expectedDir, att.StoredFileName);
        File.Exists(expectedPath).Should().BeTrue();
        (await File.ReadAllBytesAsync(expectedPath)).Should().BeEquivalentTo(bytes);

        (await _db.Attachments.FindAsync(att.Id)).Should().NotBeNull();
    }

    [Fact]
    public async Task Upload_rejects_oversized_file()
    {
        var (_, step) = await NewLenderAndStep1();
        var big = new byte[1024 * 1024 + 1];   // 1 byte over MaxBytes
        var file = MakeFile("big.bin", "application/octet-stream", big);

        var act = () => _svc.UploadAsync(step.Id, null, file, null);
        await act.Should().ThrowAsync<WorkflowException>().WithMessage("*too large*");
    }

    [Fact]
    public async Task Upload_rejects_empty_file()
    {
        var (_, step) = await NewLenderAndStep1();
        var file = MakeFile("empty.txt", "text/plain", Array.Empty<byte>());
        var act = () => _svc.UploadAsync(step.Id, null, file, null);
        await act.Should().ThrowAsync<WorkflowException>().WithMessage("*empty*");
    }

    [Fact]
    public async Task Upload_rejects_subStep_not_belonging_to_step()
    {
        var (_, step) = await NewLenderAndStep1();
        var run = await _db.Runs.Include(r => r.Steps).FirstAsync(r => r.Id == step.OnboardingRunId);
        var step2 = run.Steps.Single(s => s.SequenceNumber == 2);
        var foreignSub = await _wf.AddSubStepAsync(step2.Id, "foreign");

        var file = MakeFile("x.png", "image/png", new byte[] { 1, 2, 3 });
        var act = () => _svc.UploadAsync(step.Id, foreignSub.Id, file, null);
        await act.Should().ThrowAsync<WorkflowException>().WithMessage("*does not belong*");
    }

    [Fact]
    public async Task Upload_to_subStep_links_correctly()
    {
        var (_, step) = await NewLenderAndStep1();
        var sub = await _wf.AddSubStepAsync(step.Id, "sub a");
        var file = MakeFile("x.png", "image/png", new byte[] { 1, 2, 3 });
        var att = await _svc.UploadAsync(step.Id, sub.Id, file, null);
        att.WorkflowSubStepId.Should().Be(sub.Id);
    }

    [Fact]
    public async Task Upload_writes_AttachmentUploaded_audit_event_on_parent_step()
    {
        var (_, step) = await NewLenderAndStep1();
        var file = MakeFile("hi.png", "image/png", new byte[] { 1, 2, 3 });
        var att = await _svc.UploadAsync(step.Id, null, file, null);

        var events = await _db.StepEvents
            .Where(e => e.WorkflowStepId == step.Id && e.EventType == AuditEventType.AttachmentUploaded)
            .ToListAsync();
        events.Should().HaveCount(1);
        events[0].PayloadJson.Should().Contain(att.Id.ToString());
        events[0].PayloadJson.Should().Contain("hi.png");
    }

    [Fact]
    public async Task OpenForDownload_returns_stream_and_metadata()
    {
        var (_, step) = await NewLenderAndStep1();
        var bytes = Encoding.UTF8.GetBytes("payload");
        var file = MakeFile("doc.txt", "text/plain", bytes);
        var att = await _svc.UploadAsync(step.Id, null, file, null);

        var (stream, returned) = await _svc.OpenForDownloadAsync(att.Id);
        using (stream)
        {
            var read = new MemoryStream();
            await stream.CopyToAsync(read);
            read.ToArray().Should().BeEquivalentTo(bytes);
        }
        returned.Id.Should().Be(att.Id);
        returned.OriginalFileName.Should().Be("doc.txt");
    }

    [Fact]
    public async Task OpenForDownload_throws_when_file_missing_from_disk()
    {
        var (lender, step) = await NewLenderAndStep1();
        var file = MakeFile("doc.txt", "text/plain", Encoding.UTF8.GetBytes("payload"));
        var att = await _svc.UploadAsync(step.Id, null, file, null);

        var path = Path.Combine(_root, lender.Id.ToString("N"), step.Id.ToString("N"), att.StoredFileName);
        File.Delete(path);

        var act = () => _svc.OpenForDownloadAsync(att.Id);
        await act.Should().ThrowAsync<WorkflowException>().WithMessage("*missing from disk*");
    }

    [Fact]
    public async Task Delete_removes_row_and_file()
    {
        var (lender, step) = await NewLenderAndStep1();
        var file = MakeFile("doc.txt", "text/plain", Encoding.UTF8.GetBytes("x"));
        var att = await _svc.UploadAsync(step.Id, null, file, null);
        var path = Path.Combine(_root, lender.Id.ToString("N"), step.Id.ToString("N"), att.StoredFileName);
        File.Exists(path).Should().BeTrue();

        await _svc.DeleteAsync(att.Id);

        (await _db.Attachments.FindAsync(att.Id)).Should().BeNull();
        File.Exists(path).Should().BeFalse();
    }

    [Fact]
    public async Task Delete_succeeds_when_disk_file_already_missing()
    {
        var (lender, step) = await NewLenderAndStep1();
        var file = MakeFile("doc.txt", "text/plain", Encoding.UTF8.GetBytes("x"));
        var att = await _svc.UploadAsync(step.Id, null, file, null);
        var path = Path.Combine(_root, lender.Id.ToString("N"), step.Id.ToString("N"), att.StoredFileName);
        File.Delete(path);

        await _svc.DeleteAsync(att.Id);   // should not throw

        (await _db.Attachments.FindAsync(att.Id)).Should().BeNull();
    }

    [Fact]
    public async Task Delete_writes_AttachmentDeleted_audit_event()
    {
        var (_, step) = await NewLenderAndStep1();
        var file = MakeFile("doc.txt", "text/plain", Encoding.UTF8.GetBytes("x"));
        var att = await _svc.UploadAsync(step.Id, null, file, null);
        await _svc.DeleteAsync(att.Id);

        var events = await _db.StepEvents
            .Where(e => e.WorkflowStepId == step.Id && e.EventType == AuditEventType.AttachmentDeleted)
            .ToListAsync();
        events.Should().HaveCount(1);
        events[0].PayloadJson.Should().Contain("doc.txt");
    }
}
