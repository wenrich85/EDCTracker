using System.Text.Json;
using System.Text.RegularExpressions;
using Microsoft.AspNetCore.Http;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using MortgageLaw.EdcTracker.Data;
using MortgageLaw.EdcTracker.Models;

namespace MortgageLaw.EdcTracker.Services;

public class AttachmentService
{
    private static readonly Regex SafeExtension = new(@"^\.?[a-z0-9]{0,15}$", RegexOptions.Compiled);

    private readonly AppDbContext _db;
    private readonly AttachmentStorageOptions _options;
    private readonly WorkflowService _wf;

    public AttachmentService(AppDbContext db, IOptions<AttachmentStorageOptions> options, WorkflowService wf)
    {
        _db = db;
        _options = options.Value;
        _wf = wf;
    }

    public async Task<Attachment> UploadAsync(Guid stepId, Guid? subStepId, IFormFile file, string? caption, CancellationToken ct = default)
    {
        if (file is null || file.Length == 0)
            throw new WorkflowException("File is empty.");
        if (file.Length > _options.MaxBytes)
            throw new WorkflowException($"File too large ({file.Length:N0} bytes; max {_options.MaxBytes:N0}).");

        var step = await _db.Steps.FindAsync(new object?[] { stepId }, ct)
            ?? throw new WorkflowException("Step not found.");

        var lenderId = await _db.Runs
            .Where(r => r.Id == step.OnboardingRunId)
            .Select(r => r.LenderClientId)
            .FirstAsync(ct);

        if (subStepId is { } subId)
        {
            var belongs = await _db.SubSteps.AnyAsync(s => s.Id == subId && s.WorkflowStepId == stepId, ct);
            if (!belongs) throw new WorkflowException("Sub-step does not belong to this step.");
        }

        var attachmentId = Guid.NewGuid();
        var rawExt = Path.GetExtension(file.FileName).ToLowerInvariant();
        var ext = (rawExt.Length <= 16 && SafeExtension.IsMatch(rawExt)) ? rawExt : "";
        var storedFileName = $"{attachmentId:N}{ext}";

        var dir = Path.Combine(_options.RootPath, lenderId.ToString("N"), stepId.ToString("N"));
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
            throw new WorkflowException("Failed to save uploaded file.");
        }

        var contentType = string.IsNullOrWhiteSpace(file.ContentType) ? "application/octet-stream" : file.ContentType;
        var att = Attachment.Create(
            id: attachmentId,
            workflowStepId: stepId,
            workflowSubStepId: subStepId,
            originalFileName: file.FileName,
            storedFileName: storedFileName,
            contentType: contentType,
            sizeBytes: file.Length,
            caption: caption);

        _db.Attachments.Add(att);

        var payload = JsonSerializer.Serialize(new
        {
            attachmentId = att.Id,
            originalFileName = file.FileName,
            subStepId,
        });

        try
        {
            await _wf.AddSystemEventAsync(stepId, AuditEventType.AttachmentUploaded, payload);
        }
        catch (DbUpdateException)
        {
            try { File.Delete(diskPath); } catch { }
            throw;
        }

        return att;
    }

    public async Task<(Stream stream, Attachment attachment)> OpenForDownloadAsync(Guid attachmentId, CancellationToken ct = default)
    {
        var att = await _db.Attachments.FindAsync(new object?[] { attachmentId }, ct)
            ?? throw new WorkflowException("Attachment not found.");

        var lenderId = await _db.Runs
            .Where(r => r.Steps.Any(s => s.Id == att.WorkflowStepId))
            .Select(r => r.LenderClientId)
            .FirstAsync(ct);

        var path = Path.Combine(_options.RootPath, lenderId.ToString("N"), att.WorkflowStepId.ToString("N"), att.StoredFileName);
        if (!File.Exists(path))
            throw new WorkflowException("Attachment file missing from disk.");

        return (File.OpenRead(path), att);
    }

    public async Task DeleteAsync(Guid attachmentId, CancellationToken ct = default)
    {
        var att = await _db.Attachments.FindAsync(new object?[] { attachmentId }, ct)
            ?? throw new WorkflowException("Attachment not found.");

        var lenderId = await _db.Runs
            .Where(r => r.Steps.Any(s => s.Id == att.WorkflowStepId))
            .Select(r => r.LenderClientId)
            .FirstAsync(ct);

        var path = Path.Combine(_options.RootPath, lenderId.ToString("N"), att.WorkflowStepId.ToString("N"), att.StoredFileName);
        var originalName = att.OriginalFileName;
        var parentStepId = att.WorkflowStepId;

        _db.Attachments.Remove(att);

        var payload = JsonSerializer.Serialize(new { attachmentId = att.Id, originalFileName = originalName });
        await _wf.AddSystemEventAsync(parentStepId, AuditEventType.AttachmentDeleted, payload);

        try { File.Delete(path); } catch { /* orphan file is OK */ }
    }

    public async Task EditCaptionAsync(Guid attachmentId, string? caption, CancellationToken ct = default)
    {
        var att = await _db.Attachments.FindAsync(new object?[] { attachmentId }, ct)
            ?? throw new WorkflowException("Attachment not found.");
        att.EditCaption(caption);
        await _db.SaveChangesAsync(ct);
    }
}
