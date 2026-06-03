using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Microsoft.EntityFrameworkCore;
using MortgageLaw.EdcTracker.Data;
using MortgageLaw.EdcTracker.Models;
using MortgageLaw.EdcTracker.Services;

namespace MortgageLaw.EdcTracker.Pages.Lenders;

public class EditModel : PageModel
{
    private readonly AppDbContext _db;
    private readonly LenderService _svc;
    public EditModel(AppDbContext db, LenderService svc) { _db = db; _svc = svc; }

    public LenderClient Lender { get; private set; } = null!;

    [BindProperty] public string Name { get; set; } = "";
    [BindProperty] public string Slug { get; set; } = "";
    [BindProperty] public LenderStatus Status { get; set; }
    [BindProperty] public string? Notes { get; set; }

    public async Task<IActionResult> OnGetAsync(Guid id)
    {
        var lender = await _db.Lenders.FindAsync(id);
        if (lender is null) return NotFound();
        Lender = lender;
        Name = lender.Name;
        Slug = lender.Slug;
        Status = lender.Status;
        Notes = lender.Notes;
        return Page();
    }

    public async Task<IActionResult> OnPostAsync(Guid id)
    {
        try
        {
            await _svc.UpdateAsync(id, Name, Slug, Status, Notes);
            return RedirectToPage("Detail", new { id });
        }
        catch (WorkflowException ex)
        {
            TempData["Error"] = ex.Message;
            var lender = await _db.Lenders.FindAsync(id);
            if (lender is null) return NotFound();
            Lender = lender;
            return Page();
        }
    }
}
