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
    private readonly EmailService _email;
    public DetailModel(AppDbContext db, WorkflowService svc, EmailService email)
    {
        _db = db; _svc = svc; _email = email;
    }

    public LenderClient Lender { get; private set; } = null!;
    public List<OnboardingRun> Runs { get; private set; } = new();
    private Dictionary<Guid, List<EmailDraft>> _draftsByRun = new();

    public List<EncompassEnvironment> EnvCreds { get; private set; } = new();
    public EncompassEnvironment? CredsFor(EnvironmentType env)
        => EnvCreds.FirstOrDefault(x => x.EnvironmentType == env);

    public IReadOnlyList<TemplateDescriptor> TemplatesFor(OnboardingRun run) => _email.TemplatesForRun(run);
    public IReadOnlyList<EmailDraft> DraftsFor(OnboardingRun run) =>
        _draftsByRun.TryGetValue(run.Id, out var list) ? list : Array.Empty<EmailDraft>();

    public async Task<IActionResult> OnGetAsync(Guid id)
    {
        var lender = await _db.Lenders.Include(l => l.Contacts).FirstOrDefaultAsync(l => l.Id == id);
        if (lender is null) return NotFound();
        Lender = lender;
        Runs = await _db.Runs.Include(r => r.Steps).Where(r => r.LenderClientId == id)
                             .OrderBy(r => r.EnvironmentType).ToListAsync();

        var runIds = Runs.Select(r => r.Id).ToList();
        var drafts = await _db.EmailDrafts
            .Where(d => runIds.Contains(d.OnboardingRunId))
            .OrderByDescending(d => d.CreatedUtc)
            .ToListAsync();
        _draftsByRun = drafts.GroupBy(d => d.OnboardingRunId)
                             .ToDictionary(g => g.Key, g => g.Take(10).ToList());

        EnvCreds = await _db.EncompassEnvironments
            .Where(x => x.LenderClientId == id)
            .ToListAsync();
        return Page();
    }

    public Task<IActionResult> OnPostAdvanceAsync(Guid id, Guid stepId, StepStatus status, string? note, string? blocker)
        => Run(id, () => _svc.AdvanceStepAsync(stepId, status, note, blocker));

    public Task<IActionResult> OnPostNoteAsync(Guid id, Guid stepId, string note)
        => Run(id, () => _svc.AddNoteAsync(stepId, note));

    public Task<IActionResult> OnPostStartAsync(Guid id, EnvironmentType env)
        => Run(id, () => _svc.StartRunAsync(id, env));

    public Task<IActionResult> OnPostPromoteAsync(Guid id, Guid runId)
        => Run(id, () => _svc.PromoteToProductionAsync(runId));

    public async Task<IActionResult> OnPostGenerateEmailAsync(Guid id, Guid runId, Guid stepId, string templateKey)
    {
        try
        {
            var draft = await _email.GenerateDraftAsync(runId, stepId, templateKey);
            return RedirectToPage("EmailDraft", new { id = draft.Id, lenderId = id });
        }
        catch (WorkflowException ex)
        {
            TempData["Error"] = ex.Message;
            return RedirectToPage("Detail", new { id });
        }
    }

    private async Task<IActionResult> Run(Guid id, Func<Task> action)
    {
        try { await action(); }
        catch (WorkflowException ex) { TempData["Error"] = ex.Message; }
        return RedirectToPage("Detail", new { id });
    }
}
