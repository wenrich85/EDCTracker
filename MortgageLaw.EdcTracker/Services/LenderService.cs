using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using MortgageLaw.EdcTracker.Data;
using MortgageLaw.EdcTracker.Models;

namespace MortgageLaw.EdcTracker.Services;

public class LenderService
{
    private readonly AppDbContext _db;
    private readonly AttachmentStorageOptions _storage;

    public LenderService(AppDbContext db, IOptions<AttachmentStorageOptions> storage)
    {
        _db = db;
        _storage = storage.Value;
    }

    public async Task UpdateAsync(Guid id, string name, string slug, LenderStatus status, string? notes)
    {
        var lender = await _db.Lenders.FindAsync(id)
            ?? throw new WorkflowException("Lender not found.");

        lender.Rename(name);
        lender.ChangeSlug(slug);
        lender.SetStatus(status);
        lender.EditNotes(notes);

        try
        {
            await _db.SaveChangesAsync();
        }
        catch (DbUpdateException ex) when (IsUniqueSlugViolation(ex))
        {
            throw new WorkflowException($"Slug '{slug.Trim().ToLowerInvariant()}' is already in use by another lender.");
        }
    }

    public async Task DeleteAsync(Guid id)
    {
        var lender = await _db.Lenders.FindAsync(id)
            ?? throw new WorkflowException("Lender not found.");

        var artifactDir = Path.Combine(_storage.RootPath, id.ToString("N"));

        // Runs has no FK constraint to Lenders in the schema (convention-only relationship),
        // so we must explicitly remove Runs before deleting the lender. EF's DB-level cascade
        // handles everything below Runs (Steps, StepEvents, SubSteps, Attachments, EmailDrafts).
        var runs = await _db.Runs.Where(r => r.LenderClientId == id).ToListAsync();
        _db.Runs.RemoveRange(runs);

        _db.Lenders.Remove(lender);
        await _db.SaveChangesAsync();

        if (Directory.Exists(artifactDir))
        {
            try { Directory.Delete(artifactDir, recursive: true); }
            catch { /* orphan directory acceptable */ }
        }
    }

    private static bool IsUniqueSlugViolation(DbUpdateException ex)
    {
        return ex.InnerException is Microsoft.Data.Sqlite.SqliteException sql
            && sql.SqliteErrorCode == 19
            && sql.Message?.Contains("Lenders") == true
            && sql.Message?.Contains("Slug") == true;
    }
}
