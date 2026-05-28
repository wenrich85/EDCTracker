using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Microsoft.EntityFrameworkCore;
using MortgageLaw.EdcTracker.Data;
using MortgageLaw.EdcTracker.Models;
using MortgageLaw.EdcTracker.Services;

namespace MortgageLaw.EdcTracker.Pages.Lenders;

public class DetailModel : PageModel
{
    private readonly AppDbContext _db;
    private readonly WorkflowService _svc;
    public DetailModel(AppDbContext db, WorkflowService svc) { _db = db; _svc = svc; }

    public LenderClient Lender { get; private set; } = null!;
    public List<OnboardingRun> Runs { get; private set; } = new();

    public async Task<IActionResult> OnGetAsync(Guid id)
    {
        var lender = await _db.Lenders.Include(l => l.Contacts).FirstOrDefaultAsync(l => l.Id == id);
        if (lender is null) return NotFound();
        Lender = lender;
        Runs = await _db.Runs.Include(r => r.Steps).Where(r => r.LenderClientId == id)
                             .OrderBy(r => r.EnvironmentType).ToListAsync();
        return Page();
    }

    public async Task<IActionResult> OnPostAdvanceAsync(Guid id, Guid stepId, StepStatus status, string? note, string? blocker)
        => await Run(id, () => _svc.AdvanceStepAsync(stepId, status, note, blocker));

    public async Task<IActionResult> OnPostNoteAsync(Guid id, Guid stepId, string note)
        => await Run(id, () => _svc.AddNoteAsync(stepId, note));

    public async Task<IActionResult> OnPostStartAsync(Guid id, EnvironmentType env)
        => await Run(id, () => _svc.StartRunAsync(id, env));

    public async Task<IActionResult> OnPostPromoteAsync(Guid id, Guid runId)
        => await Run(id, () => _svc.PromoteToProductionAsync(runId));

    private async Task<IActionResult> Run(Guid id, Func<Task> action)
    {
        try { await action(); }
        catch (WorkflowException ex) { TempData["Error"] = ex.Message; }
        return RedirectToPage("Detail", new { id });
    }
}
