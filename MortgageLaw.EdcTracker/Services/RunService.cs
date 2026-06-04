using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using MortgageLaw.EdcTracker.Data;
using MortgageLaw.EdcTracker.Models;

namespace MortgageLaw.EdcTracker.Services;

public class RunService
{
    private readonly AppDbContext _db;
    private readonly AttachmentStorageOptions _storage;

    public RunService(AppDbContext db, IOptions<AttachmentStorageOptions> storage)
    {
        _db = db;
        _storage = storage.Value;
    }

    public async Task CancelAsync(Guid runId, string? reason = null)
    {
        var run = await _db.Runs.FindAsync(runId)
            ?? throw new WorkflowException("Run not found.");
        run.Cancel();
        var trimmedReason = reason?.Trim();
        var payload = string.IsNullOrEmpty(trimmedReason)
            ? "{}"
            : "{\"reason\":\"" + EscapeJson(trimmedReason) + "\"}";
        _db.RunEvents.Add(RunEvent.Create(run.Id, ActorType.User, "RunCancelled", payload));
        await _db.SaveChangesAsync();
    }

    private static string EscapeJson(string s) => s.Replace("\\", "\\\\").Replace("\"", "\\\"");

    public async Task DeleteAsync(Guid runId)
    {
        var run = await _db.Runs.Include(r => r.Steps).FirstOrDefaultAsync(r => r.Id == runId)
            ?? throw new WorkflowException("Run not found.");

        var lenderId = run.LenderClientId;
        var stepIds = run.Steps.Select(s => s.Id).ToList();

        _db.Runs.Remove(run);
        await _db.SaveChangesAsync();

        foreach (var stepId in stepIds)
        {
            var dir = Path.Combine(_storage.RootPath, lenderId.ToString("N"), stepId.ToString("N"));
            if (Directory.Exists(dir))
            {
                try { Directory.Delete(dir, recursive: true); }
                catch { /* orphan directory acceptable */ }
            }
        }
    }
}
