using Microsoft.AspNetCore.Mvc.RazorPages;
using Microsoft.EntityFrameworkCore;
using MortgageLaw.EdcTracker.Data;
using MortgageLaw.EdcTracker.Models;
using MortgageLaw.EdcTracker.Services;

namespace MortgageLaw.EdcTracker.Pages;

public class IndexModel : PageModel
{
    private readonly AppDbContext _db;
    public IndexModel(AppDbContext db) => _db = db;

    public List<CardModel> Cards { get; private set; } = new();
    public int LenderCount { get; private set; }
    public int TotalActive { get; private set; }
    public int BlockedCount { get; private set; }
    public int OverdueCount { get; private set; }

    public async Task OnGetAsync()
    {
        var lenders = await _db.Lenders.ToListAsync();
        var allRuns = await _db.Runs.Include(r => r.Steps).ToListAsync();
        var runsByLender = allRuns
            .GroupBy(r => r.LenderClientId)
            .ToDictionary(g => g.Key, g => (IReadOnlyList<OnboardingRun>)g.OrderBy(r => r.StartedUtc ?? DateTime.MinValue).ToList());

        LenderCount = lenders.Count;
        Cards = lenders
            .Select(l => CardModelProjection.BuildCardModel(l, runsByLender.GetValueOrDefault(l.Id, Array.Empty<OnboardingRun>())))
            .ToList();
        TotalActive = Cards.Count(c => c.Status != RunStatus.Cancelled);
        BlockedCount = Cards.Count(c => c.IsBlocked);
        OverdueCount = Cards.Count(c => c.IsOverdue && !c.IsBlocked);
    }
}
