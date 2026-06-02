using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Microsoft.EntityFrameworkCore;
using MortgageLaw.EdcTracker.Data;
using MortgageLaw.EdcTracker.Models;
using MortgageLaw.EdcTracker.Services;

namespace MortgageLaw.EdcTracker.Pages.Lenders;

public class StepModel : PageModel
{
    private readonly AppDbContext _db;
    private readonly WorkflowService _wf;
    private readonly EmailService _email;

    public StepModel(AppDbContext db, WorkflowService wf, EmailService email)
    {
        _db = db; _wf = wf; _email = email;
    }

    public LenderClient Lender { get; private set; } = null!;
    public OnboardingRun Run { get; private set; } = null!;
    public WorkflowStep Step { get; private set; } = null!;
    public IReadOnlyList<WorkflowStepEvent> Events { get; private set; } = Array.Empty<WorkflowStepEvent>();
    public IReadOnlyList<EmailDraft> Drafts { get; private set; } = Array.Empty<EmailDraft>();
    public IReadOnlyList<TemplateDescriptor> Templates { get; private set; } = Array.Empty<TemplateDescriptor>();

    public async Task<IActionResult> OnGetAsync(Guid id, Guid stepId)
    {
        var lender = await _db.Lenders.FindAsync(id);
        if (lender is null) return NotFound();
        Lender = lender;

        var step = await _db.Steps
            .Include(s => s.Events)
            .FirstOrDefaultAsync(s => s.Id == stepId);
        if (step is null) return NotFound();
        Step = step;

        var run = await _db.Runs.FirstOrDefaultAsync(r => r.Id == step.OnboardingRunId);
        if (run is null || run.LenderClientId != id) return NotFound();
        Run = run;

        Events = step.Events.OrderByDescending(e => e.OccurredUtc).ToList();
        Drafts = await _db.EmailDrafts
            .Where(d => d.WorkflowStepId == stepId)
            .OrderByDescending(d => d.CreatedUtc)
            .ToListAsync();
        Templates = _email.TemplatesForRun(run);
        return Page();
    }

    public Task<IActionResult> OnPostAdvanceAsync(Guid id, Guid stepId, StepStatus status, string? note, string? blocker)
        => RunSvc(id, stepId, () => _wf.AdvanceStepAsync(stepId, status, note, blocker));

    public Task<IActionResult> OnPostNoteAsync(Guid id, Guid stepId, string note)
        => RunSvc(id, stepId, () => _wf.AddNoteAsync(stepId, note));

    public Task<IActionResult> OnPostReassignAsync(Guid id, Guid stepId, OwnerRole owner)
        => RunSvc(id, stepId, () => _wf.ReassignAsync(stepId, owner));

    public async Task<IActionResult> OnPostGenerateEmailAsync(Guid id, Guid stepId, Guid runId, string templateKey)
    {
        try
        {
            var draft = await _email.GenerateDraftAsync(runId, stepId, templateKey);
            return RedirectToPage("EmailDraft", new { id = draft.Id, lenderId = id });
        }
        catch (WorkflowException ex)
        {
            TempData["Error"] = ex.Message;
            return RedirectToPage("Step", new { id, stepId });
        }
    }

    private async Task<IActionResult> RunSvc(Guid id, Guid stepId, Func<Task> action)
    {
        try { await action(); }
        catch (WorkflowException ex) { TempData["Error"] = ex.Message; }
        return RedirectToPage("Step", new { id, stepId });
    }
}
