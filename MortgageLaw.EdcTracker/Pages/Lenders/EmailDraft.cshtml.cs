using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using MortgageLaw.EdcTracker.Data;
using MortgageLaw.EdcTracker.Models;
using MortgageLaw.EdcTracker.Services;

namespace MortgageLaw.EdcTracker.Pages.Lenders;

public class EmailDraftModel : PageModel
{
    private readonly AppDbContext _db;
    private readonly EmailService _svc;
    public EmailDraftModel(AppDbContext db, EmailService svc) { _db = db; _svc = svc; }

    public EmailDraft Draft { get; private set; } = null!;
    public LenderClient Lender { get; private set; } = null!;
    public Guid LenderId { get; private set; }

    [BindProperty] public string Subject { get; set; } = "";
    [BindProperty] public string Body { get; set; } = "";
    [BindProperty] public string ToCsv { get; set; } = "";
    [BindProperty] public string CcCsv { get; set; } = "";

    public async Task<IActionResult> OnGetAsync(Guid id, Guid lenderId)
    {
        var draft = await _db.EmailDrafts.FindAsync(id);
        if (draft is null) return NotFound();
        var lender = await _db.Lenders.FindAsync(lenderId);
        if (lender is null) return NotFound();
        Draft = draft;
        Lender = lender;
        LenderId = lenderId;
        Subject = draft.Subject;
        Body = draft.Body;
        ToCsv = draft.ToCsv;
        CcCsv = draft.CcCsv;
        return Page();
    }

    public async Task<IActionResult> OnPostSaveAsync(Guid id, Guid lenderId)
    {
        try { await _svc.EditAsync(id, Subject, Body, ToCsv, CcCsv); }
        catch (WorkflowException ex) { TempData["Error"] = ex.Message; }
        return RedirectToPage("EmailDraft", new { id, lenderId });
    }

    public async Task<IActionResult> OnPostApproveAsync(Guid id, Guid lenderId)
    {
        try
        {
            var mailto = await _svc.ApproveAndBuildMailtoAsync(id);
            return Redirect(mailto);
        }
        catch (WorkflowException ex)
        {
            TempData["Error"] = ex.Message;
            return RedirectToPage("EmailDraft", new { id, lenderId });
        }
    }

    public async Task<IActionResult> OnPostDismissAsync(Guid id, Guid lenderId)
    {
        try { await _svc.DismissAsync(id); }
        catch (WorkflowException ex) { TempData["Error"] = ex.Message; }
        return RedirectToPage("EmailDraft", new { id, lenderId });
    }
}
