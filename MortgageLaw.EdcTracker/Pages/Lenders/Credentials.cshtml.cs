using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Microsoft.EntityFrameworkCore;
using MortgageLaw.EdcTracker.Data;
using MortgageLaw.EdcTracker.Models;
using MortgageLaw.EdcTracker.Services;

namespace MortgageLaw.EdcTracker.Pages.Lenders;

public class CredentialsModel : PageModel
{
    private readonly AppDbContext _db;
    private readonly EncompassProbeService _svc;
    public CredentialsModel(AppDbContext db, EncompassProbeService svc) { _db = db; _svc = svc; }

    public LenderClient Lender { get; private set; } = null!;
    public EnvironmentType Env { get; private set; }
    public EncompassEnvironment? Current { get; private set; }
    public IReadOnlyList<WorkflowStepEvent> RecentProbes { get; private set; } = Array.Empty<WorkflowStepEvent>();

    [BindProperty] public string InstanceId { get; set; } = "";
    [BindProperty] public string ClientId { get; set; } = "";
    [BindProperty] public string ClientSecret { get; set; } = "";

    public async Task<IActionResult> OnGetAsync(Guid id, EnvironmentType env)
    {
        var lender = await _db.Lenders.FindAsync(id);
        if (lender is null) return NotFound();
        Lender = lender;
        Env = env;
        Current = await _db.EncompassEnvironments
            .FirstOrDefaultAsync(x => x.LenderClientId == id && x.EnvironmentType == env);
        if (Current is not null) InstanceId = Current.InstanceId;
        await LoadRecentProbesAsync(id, env);
        return Page();
    }

    public async Task<IActionResult> OnPostSaveAsync(Guid id, EnvironmentType env)
    {
        try
        {
            await _svc.SaveCredentialsAsync(id, env, InstanceId, ClientId, ClientSecret);
            TempData["Info"] = "Credentials saved.";
        }
        catch (WorkflowException ex)
        {
            TempData["Error"] = ex.Message;
        }
        return RedirectToPage("Credentials", new { id, env });
    }

    public async Task<IActionResult> OnPostDeleteCredentialsAsync(Guid id, EnvironmentType env, Guid environmentId)
    {
        try
        {
            await _svc.DeleteCredentialsAsync(environmentId);
            TempData["Info"] = "Credentials deleted.";
        }
        catch (WorkflowException ex)
        {
            TempData["Error"] = ex.Message;
        }
        return RedirectToPage("Credentials", new { id, env });
    }

    public async Task<IActionResult> OnPostProbeAsync(Guid id, EnvironmentType env)
    {
        var current = await _db.EncompassEnvironments
            .FirstOrDefaultAsync(x => x.LenderClientId == id && x.EnvironmentType == env);
        if (current is null)
        {
            TempData["Error"] = "Save credentials first.";
            return RedirectToPage("Credentials", new { id, env });
        }
        try
        {
            var outcome = await _svc.RunTokenProbeAsync(current.Id);
            if (outcome.Success)
            {
                TempData["Info"] = $"Token probe succeeded ({outcome.DurationMs} ms).";
            }
            else
            {
                var status = outcome.HttpStatus?.ToString() ?? "no response";
                var err = outcome.Error is null ? "" : (outcome.Error.Length > 200 ? outcome.Error[..200] : outcome.Error);
                TempData["Error"] = $"Token probe failed ({status}, {outcome.DurationMs} ms): {err}";
            }
        }
        catch (WorkflowException ex)
        {
            TempData["Error"] = ex.Message;
        }
        return RedirectToPage("Credentials", new { id, env });
    }

    private async Task LoadRecentProbesAsync(Guid lenderId, EnvironmentType env)
    {
        var query =
            from r in _db.Runs
            where r.LenderClientId == lenderId && r.EnvironmentType == env
            from s in r.Steps
            where s.TemplateStepKey == "store_credentials"
            from e in s.Events
            where e.EventType == AuditEventType.TokenProbe
            orderby e.OccurredUtc descending
            select e;
        RecentProbes = await query.Take(5).ToListAsync();
    }
}
