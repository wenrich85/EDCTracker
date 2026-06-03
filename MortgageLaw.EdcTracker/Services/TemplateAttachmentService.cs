using System.Text.RegularExpressions;
using Microsoft.AspNetCore.Http;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using MortgageLaw.EdcTracker.Data;
using MortgageLaw.EdcTracker.Models;

namespace MortgageLaw.EdcTracker.Services;

public class TemplateAttachmentService
{
    public const long MaxPhotoBytes = 5_242_880;  // 5 MB

    private static readonly HashSet<string> AllowedContentTypes = new(StringComparer.OrdinalIgnoreCase)
    {
        "image/jpeg", "image/jpg", "image/png", "image/gif", "image/webp"
    };

    private static readonly Regex SafeExtension = new(@"^\.?[a-z0-9]{0,15}$", RegexOptions.Compiled);

    private readonly AppDbContext _db;
    private readonly AttachmentStorageOptions _options;

    public TemplateAttachmentService(AppDbContext db, IOptions<AttachmentStorageOptions> options)
    {
        _db = db;
        _options = options.Value;
    }

    public async Task<SubStepTemplateItemAttachment> UploadAsync(Guid templateItemId, IFormFile file, string? caption, CancellationToken ct = default)
    {
        if (file is null || file.Length == 0)
            throw new WorkflowException("File is empty.");
        if (file.Length > MaxPhotoBytes)
            throw new WorkflowException($"Photo too large ({file.Length:N0} bytes; max {MaxPhotoBytes:N0}).");
        if (!AllowedContentTypes.Contains(file.ContentType))
            throw new WorkflowException($"Photo must be JPEG, PNG, GIF, or WebP (got '{file.ContentType}').");

        var item = await _db.SubStepTemplateItems.FindAsync(new object?[] { templateItemId }, ct)
            ?? throw new WorkflowException("Template item not found.");

        var attachmentId = Guid.NewGuid();
        var rawExt = Path.GetExtension(file.FileName).ToLowerInvariant();
        var ext = (rawExt.Length <= 16 && SafeExtension.IsMatch(rawExt)) ? rawExt : "";
        var storedFileName = $"{attachmentId:N}{ext}";

        var dir = Path.Combine(_options.RootPath, "template-items", templateItemId.ToString("N"));
        Directory.CreateDirectory(dir);
        var diskPath = Path.Combine(dir, storedFileName);

        try
        {
            await using var fs = File.Create(diskPath);
            await file.CopyToAsync(fs, ct);
        }
        catch (IOException)
        {
            try { File.Delete(diskPath); } catch { }
            throw new WorkflowException("Failed to save uploaded photo.");
        }

        var attachment = SubStepTemplateItemAttachment.Create(
            id: attachmentId,
            subStepTemplateItemId: templateItemId,
            originalFileName: file.FileName,
            storedFileName: storedFileName,
            contentType: file.ContentType,
            sizeBytes: file.Length,
            caption: caption);

        _db.SubStepTemplateItemAttachments.Add(attachment);
        await _db.SaveChangesAsync(ct);
        return attachment;
    }

    public async Task<(Stream stream, SubStepTemplateItemAttachment attachment)> OpenForDownloadAsync(Guid attachmentId, CancellationToken ct = default)
    {
        var att = await _db.SubStepTemplateItemAttachments.FindAsync(new object?[] { attachmentId }, ct)
            ?? throw new WorkflowException("Photo not found.");
        var path = Path.Combine(_options.RootPath, "template-items", att.SubStepTemplateItemId.ToString("N"), att.StoredFileName);
        if (!File.Exists(path))
            throw new WorkflowException("Photo file missing from disk.");
        return (File.OpenRead(path), att);
    }

    public async Task DeleteAsync(Guid attachmentId, CancellationToken ct = default)
    {
        var att = await _db.SubStepTemplateItemAttachments.FindAsync(new object?[] { attachmentId }, ct)
            ?? throw new WorkflowException("Photo not found.");
        var path = Path.Combine(_options.RootPath, "template-items", att.SubStepTemplateItemId.ToString("N"), att.StoredFileName);
        _db.SubStepTemplateItemAttachments.Remove(att);
        await _db.SaveChangesAsync(ct);
        try { File.Delete(path); } catch { /* orphan file acceptable */ }
    }

    public async Task EditCaptionAsync(Guid attachmentId, string? caption, CancellationToken ct = default)
    {
        var att = await _db.SubStepTemplateItemAttachments.FindAsync(new object?[] { attachmentId }, ct)
            ?? throw new WorkflowException("Photo not found.");
        att.EditCaption(caption);
        await _db.SaveChangesAsync(ct);
    }
}
