using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using MortgageLaw.EdcTracker.Models;
using MortgageLaw.EdcTracker.Services;

namespace MortgageLaw.EdcTracker.Pages.Lenders;

public class CreateModel : PageModel
{
    private readonly WorkflowService _svc;
    public CreateModel(WorkflowService svc) => _svc = svc;

    [BindProperty] public string Name { get; set; } = "";
    [BindProperty] public string Slug { get; set; } = "";
    [BindProperty] public string ContactName { get; set; } = "";
    [BindProperty] public string ContactEmail { get; set; } = "";
    [BindProperty] public string StartMode { get; set; } = "UAT"; // None | UAT | Production

    public void OnGet() { }

    public async Task<IActionResult> OnPostAsync()
    {
        try
        {
            var startUat = StartMode == "UAT";
            var lender = await _svc.CreateLenderAsync(Name, Slug, ContactName, ContactEmail, startUat);
            if (StartMode == "Production")
                await _svc.StartRunAsync(lender.Id, EnvironmentType.Production);
            return RedirectToPage("Detail", new { id = lender.Id });
        }
        catch (WorkflowException ex)
        {
            ModelState.AddModelError(string.Empty, ex.Message);
            return Page();
        }
    }
}
