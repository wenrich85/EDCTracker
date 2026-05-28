using Microsoft.AspNetCore.Mvc.RazorPages;
using Microsoft.EntityFrameworkCore;
using MortgageLaw.EdcTracker.Data;
using MortgageLaw.EdcTracker.Models;

namespace MortgageLaw.EdcTracker.Pages;

public class IndexModel : PageModel
{
    private readonly AppDbContext _db;
    public IndexModel(AppDbContext db) => _db = db;

    public record Row(Guid LenderId, string Lender, string Env, string RunStatus, int StepNo, string? Step, string? Owner, int Days, bool Blocked);
    public List<Row> Rows { get; private set; } = new();

    public async Task OnGetAsync()
    {
        var runs = await _db.Runs.Include(r => r.Steps).Where(r => r.Status != RunStatus.Cancelled).ToListAsync();
        var lenders = await _db.Lenders.ToDictionaryAsync(l => l.Id, l => l.Name);
        Rows = runs.Select(r =>
        {
            var cur = r.Steps.Where(s => s.Status is not StepStatus.Completed and not StepStatus.Skipped)
                             .OrderBy(s => s.SequenceNumber).FirstOrDefault();
            var days = cur?.StartedUtc is null ? 0 : Math.Max(0, (int)(DateTime.UtcNow - cur.StartedUtc.Value).TotalDays);
            return new Row(r.LenderClientId, lenders.GetValueOrDefault(r.LenderClientId, "?"), r.EnvironmentType.ToString(),
                r.Status.ToString(), cur?.SequenceNumber ?? r.Steps.Count, cur?.DisplayName, cur?.OwnerRole.ToString(),
                days, r.Steps.Any(s => s.Status == StepStatus.Blocked));
        }).OrderByDescending(x => x.Days).ToList();
    }
}
