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
    private readonly LenderService _lenderSvc;
    private readonly RunService _runSvc;
    public DetailModel(AppDbContext db, WorkflowService svc, LenderService lenderSvc, RunService runSvc)
    {
        _db = db; _svc = svc; _lenderSvc = lenderSvc; _runSvc = runSvc;
    }

    public record SubStepRatio(int Done, int Total);

    public LenderClient Lender { get; private set; } = null!;
    public List<OnboardingRun> Runs { get; private set; } = new();
    public EnvironmentType ActivePhase { get; private set; }
    public Guid? CurrentStepId { get; private set; }
    private Dictionary<Guid, List<EmailDraft>> _draftsByRun = new();

    public List<EncompassEnvironment> EnvCreds { get; private set; } = new();
    public EncompassEnvironment? CredsFor(EnvironmentType env)
        => EnvCreds.FirstOrDefault(x => x.EnvironmentType == env);

    public IReadOnlyList<EmailDraft> DraftsFor(OnboardingRun run) =>
        _draftsByRun.TryGetValue(run.Id, out var list) ? list : Array.Empty<EmailDraft>();

    private IReadOnlyDictionary<Guid, SubStepRatio> _subStepRatiosByStep = new Dictionary<Guid, SubStepRatio>();
    public SubStepRatio? SubStepRatioFor(Guid stepId) =>
        _subStepRatiosByStep.TryGetValue(stepId, out var r) ? r : null;

    private IReadOnlyDictionary<Guid, IReadOnlyList<RunEvent>> _eventsByRun
        = new Dictionary<Guid, IReadOnlyList<RunEvent>>();
    public IReadOnlyList<RunEvent> RunEventsFor(Guid runId) =>
        _eventsByRun.TryGetValue(runId, out var list) ? list : Array.Empty<RunEvent>();

    public async Task<IActionResult> OnGetAsync(Guid id, EnvironmentType? env = null)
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

        var stepIds = Runs.SelectMany(r => r.Steps).Select(s => s.Id).ToList();
        var ratios = await _db.SubSteps
            .Where(s => stepIds.Contains(s.WorkflowStepId))
            .GroupBy(s => s.WorkflowStepId)
            .Select(g => new
            {
                StepId = g.Key,
                Done = g.Count(s => s.Status == StepStatus.Completed || s.Status == StepStatus.Skipped),
                Total = g.Count(),
            })
            .ToListAsync();
        _subStepRatiosByStep = ratios.ToDictionary(r => r.StepId, r => new SubStepRatio(r.Done, r.Total));

        if (runIds.Count > 0)
        {
            var runEvents = await _db.RunEvents
                .Where(e => runIds.Contains(e.OnboardingRunId))
                .OrderByDescending(e => e.OccurredUtc)
                .ToListAsync();
            _eventsByRun = runEvents
                .GroupBy(e => e.OnboardingRunId)
                .ToDictionary(g => g.Key, g => (IReadOnlyList<RunEvent>)g.ToList());
        }

        ActivePhase = env
            ?? Runs.OrderBy(r => r.StartedUtc ?? DateTime.MinValue).LastOrDefault()?.EnvironmentType
            ?? EnvironmentType.UAT;

        var activeRun = Runs.FirstOrDefault(r => r.EnvironmentType == ActivePhase);
        if (activeRun is not null)
        {
            var cur = activeRun.Steps
                .OrderBy(s => s.SequenceNumber)
                .FirstOrDefault(s => s.Status != StepStatus.Completed && s.Status != StepStatus.Skipped)
                ?? activeRun.Steps.OrderBy(s => s.SequenceNumber).LastOrDefault();
            CurrentStepId = cur?.Id;
        }

        return Page();
    }

    public Task<IActionResult> OnPostStartAsync(Guid id, EnvironmentType env)
        => Run(id, () => _svc.StartRunAsync(id, env));

    public Task<IActionResult> OnPostPromoteAsync(Guid id, Guid runId)
        => Run(id, () => _svc.PromoteToProductionAsync(runId));

    public async Task<IActionResult> OnPostDeleteAsync(Guid id)
    {
        try
        {
            await _lenderSvc.DeleteAsync(id);
            return RedirectToPage("/Index");
        }
        catch (WorkflowException ex)
        {
            TempData["Error"] = ex.Message;
            return RedirectToPage("Detail", new { id });
        }
    }

    public Task<IActionResult> OnPostAddContactAsync(Guid id, string fullName, string email, ContactRole role, bool isPrimary)
        => RunContact(id, () => _lenderSvc.AddContactAsync(id, fullName, email, role, isPrimary));

    public Task<IActionResult> OnPostRemoveContactAsync(Guid id, Guid contactId)
        => RunContact(id, () => _lenderSvc.RemoveContactAsync(id, contactId));

    public Task<IActionResult> OnPostPromoteContactAsync(Guid id, Guid contactId)
        => RunContact(id, () => _lenderSvc.PromoteContactToPrimaryAsync(id, contactId));

    public Task<IActionResult> OnPostRenameContactAsync(Guid id, Guid contactId, string fullName)
        => RunContact(id, () => _lenderSvc.RenameContactAsync(id, contactId, fullName));

    public Task<IActionResult> OnPostChangeContactEmailAsync(Guid id, Guid contactId, string email)
        => RunContact(id, () => _lenderSvc.ChangeContactEmailAsync(id, contactId, email));

    public Task<IActionResult> OnPostChangeContactRoleAsync(Guid id, Guid contactId, ContactRole role)
        => RunContact(id, () => _lenderSvc.ChangeContactRoleAsync(id, contactId, role));

    public Task<IActionResult> OnPostEditNotesAsync(Guid id, string? notes)
        => RunContact(id, () => _lenderSvc.EditNotesAsync(id, notes));

    private async Task<IActionResult> RunContact(Guid id, Func<Task> action)
    {
        try { await action(); }
        catch (WorkflowException ex) { TempData["Error"] = ex.Message; }
        return RedirectToPage("Detail", new { id });
    }

    private async Task<IActionResult> Run(Guid id, Func<Task> action)
    {
        try { await action(); }
        catch (WorkflowException ex) { TempData["Error"] = ex.Message; }
        return RedirectToPage("Detail", new { id });
    }

    public Task<IActionResult> OnPostCancelRunAsync(Guid id, Guid runId, string? reason)
        => RunRun(id, () => _runSvc.CancelAsync(runId, reason));

    public Task<IActionResult> OnPostDeleteRunAsync(Guid id, Guid runId)
        => RunRun(id, () => _runSvc.DeleteAsync(runId));

    private async Task<IActionResult> RunRun(Guid id, Func<Task> action)
    {
        try { await action(); }
        catch (WorkflowException ex) { TempData["Error"] = ex.Message; }
        return RedirectToPage("Detail", new { id });
    }
}
