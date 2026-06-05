using FluentAssertions;
using Microsoft.AspNetCore.Http;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using MortgageLaw.EdcTracker.Data;
using MortgageLaw.EdcTracker.Models;
using MortgageLaw.EdcTracker.Services;
using Xunit;

namespace EdcTracker.Tests;

public class TemplateAttachmentServiceTests : IDisposable
{
    private readonly string _dbPath;
    private readonly string _artifactRoot;
    private readonly AppDbContext _db;
    private readonly TemplateAttachmentService _svc;
    private SubStepTemplate _template = null!;
    private SubStepTemplateItem _item = null!;

    public TemplateAttachmentServiceTests()
    {
        _dbPath = Path.Combine(Path.GetTempPath(), $"edc-tplphoto-{Guid.NewGuid():N}.db");
        _artifactRoot = Path.Combine(Path.GetTempPath(), $"edc-artifacts-{Guid.NewGuid():N}");
        Directory.CreateDirectory(_artifactRoot);

        var opts = new DbContextOptionsBuilder<AppDbContext>().UseSqlite($"Data Source={_dbPath}").Options;
        _db = new AppDbContext(opts);
        _db.Database.EnsureCreated();
        DbSeeder.SeedAsync(_db).GetAwaiter().GetResult();

        _template = SubStepTemplate.Create("request_credentials", EnvironmentType.UAT);
        _db.SubStepTemplates.Add(_template);
        _item = SubStepTemplateItem.Create(_template.Id, "Verify marketplace approval", 1, OwnerRole.MortgageLaw);
        _db.SubStepTemplateItems.Add(_item);
        _db.SaveChanges();

        var storageOpts = Options.Create(new AttachmentStorageOptions { RootPath = _artifactRoot, MaxBytes = 10_000_000 });
        _svc = new TemplateAttachmentService(_db, storageOpts);
    }

    public void Dispose()
    {
        _db.Dispose();
        try { File.Delete(_dbPath); } catch { }
        try { if (Directory.Exists(_artifactRoot)) Directory.Delete(_artifactRoot, recursive: true); } catch { }
    }

    private static IFormFile MakeImageFile(string name = "hero.png", string contentType = "image/png", int bytes = 256)
    {
        var data = new byte[bytes];
        new Random(42).NextBytes(data);
        var stream = new MemoryStream(data);
        return new FormFile(stream, 0, bytes, "file", name)
        {
            Headers = new HeaderDictionary(),
            ContentType = contentType,
        };
    }

    [Fact]
    public async Task UploadAsync_rejects_non_image_content_type()
    {
        var file = MakeImageFile("doc.txt", "text/plain");
        var act = () => _svc.UploadAsync(_item.Id, file, caption: null);
        await act.Should().ThrowAsync<WorkflowException>().WithMessage("*JPEG, PNG, GIF, or WebP*");
    }

    [Fact]
    public async Task UploadAsync_rejects_oversized_file()
    {
        var file = MakeImageFile(bytes: 6 * 1024 * 1024);
        var act = () => _svc.UploadAsync(_item.Id, file, caption: null);
        await act.Should().ThrowAsync<WorkflowException>().WithMessage("*too large*");
    }

    [Fact]
    public async Task UploadAsync_persists_row_and_writes_file_to_disk()
    {
        var file = MakeImageFile("screen.png", "image/png", bytes: 512);
        var att = await _svc.UploadAsync(_item.Id, file, caption: "Marketplace screen");

        var reloaded = await _db.SubStepTemplateItemAttachments.FindAsync(att.Id);
        reloaded.Should().NotBeNull();
        reloaded!.OriginalFileName.Should().Be("screen.png");
        reloaded.ContentType.Should().Be("image/png");
        reloaded.SizeBytes.Should().Be(512);
        reloaded.Caption.Should().Be("Marketplace screen");

        var diskPath = Path.Combine(_artifactRoot, "template-items", _item.Id.ToString("N"), reloaded.StoredFileName);
        File.Exists(diskPath).Should().BeTrue();
        new FileInfo(diskPath).Length.Should().Be(512);
    }

    [Fact]
    public async Task UploadAsync_creates_per_item_subdirectory()
    {
        var file = MakeImageFile();
        await _svc.UploadAsync(_item.Id, file, caption: null);

        var itemDir = Path.Combine(_artifactRoot, "template-items", _item.Id.ToString("N"));
        Directory.Exists(itemDir).Should().BeTrue();
    }

    [Fact]
    public async Task DeleteAsync_removes_row_and_file()
    {
        var file = MakeImageFile();
        var att = await _svc.UploadAsync(_item.Id, file, caption: null);
        var diskPath = Path.Combine(_artifactRoot, "template-items", _item.Id.ToString("N"), att.StoredFileName);
        File.Exists(diskPath).Should().BeTrue();

        await _svc.DeleteAsync(att.Id);

        (await _db.SubStepTemplateItemAttachments.AnyAsync(a => a.Id == att.Id)).Should().BeFalse();
        File.Exists(diskPath).Should().BeFalse();
    }

    [Fact]
    public async Task DeleteAsync_idempotent_when_file_missing_from_disk()
    {
        var file = MakeImageFile();
        var att = await _svc.UploadAsync(_item.Id, file, caption: null);
        var diskPath = Path.Combine(_artifactRoot, "template-items", _item.Id.ToString("N"), att.StoredFileName);
        File.Delete(diskPath);

        var act = () => _svc.DeleteAsync(att.Id);
        await act.Should().NotThrowAsync();
        (await _db.SubStepTemplateItemAttachments.AnyAsync(a => a.Id == att.Id)).Should().BeFalse();
    }

    [Fact]
    public async Task OpenForDownloadAsync_returns_stream_with_correct_content_type()
    {
        var file = MakeImageFile("hero.png", "image/png", bytes: 100);
        var att = await _svc.UploadAsync(_item.Id, file, caption: null);

        var (stream, reloaded) = await _svc.OpenForDownloadAsync(att.Id);
        try
        {
            reloaded.ContentType.Should().Be("image/png");
            stream.CanRead.Should().BeTrue();
            stream.Length.Should().Be(100);
        }
        finally
        {
            await stream.DisposeAsync();
        }
    }
}
