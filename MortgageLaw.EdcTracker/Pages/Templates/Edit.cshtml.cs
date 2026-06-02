using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using MortgageLaw.EdcTracker.Models;
using MortgageLaw.EdcTracker.Services;

namespace MortgageLaw.EdcTracker.Pages.Templates;

public class EditModel : PageModel
{
    private readonly SubStepTemplateService _svc;
    public EditModel(SubStepTemplateService svc) => _svc = svc;

    public string TemplateStepKey { get; private set; } = "";
    public EnvironmentType EnvironmentType { get; private set; }
    public SubStepTemplate? Template { get; private set; }
    public IReadOnlyList<SubStepTemplateItem> Items { get; private set; } = Array.Empty<SubStepTemplateItem>();

    [BindProperty] public string DisplayName { get; set; } = "";
    [BindProperty] public OwnerRole? OwnerRole { get; set; }

    public async Task<IActionResult> OnGetAsync(string key, EnvironmentType env)
    {
        TemplateStepKey = key;
        EnvironmentType = env;
        Template = await _svc.GetAsync(key, env);
        Items = Template is null ? Array.Empty<SubStepTemplateItem>() : await _svc.GetItemsAsync(Template.Id);
        return Page();
    }

    public Task<IActionResult> OnPostAddItemAsync(string key, EnvironmentType env)
        => Run(key, env, async () => { await _svc.AddItemAsync(key, env, DisplayName, OwnerRole); });

    public Task<IActionResult> OnPostRenameItemAsync(string key, EnvironmentType env, Guid itemId, string displayName)
        => Run(key, env, () => _svc.RenameItemAsync(itemId, displayName));

    public Task<IActionResult> OnPostReassignItemAsync(string key, EnvironmentType env, Guid itemId, OwnerRole? ownerRole)
        => Run(key, env, () => _svc.ReassignItemAsync(itemId, ownerRole));

    public Task<IActionResult> OnPostMoveUpAsync(string key, EnvironmentType env, Guid itemId)
        => Run(key, env, () => _svc.MoveItemUpAsync(itemId));

    public Task<IActionResult> OnPostMoveDownAsync(string key, EnvironmentType env, Guid itemId)
        => Run(key, env, () => _svc.MoveItemDownAsync(itemId));

    public Task<IActionResult> OnPostDeleteItemAsync(string key, EnvironmentType env, Guid itemId)
        => Run(key, env, () => _svc.DeleteItemAsync(itemId));

    public Task<IActionResult> OnPostEditTemplateNotesAsync(string key, EnvironmentType env, Guid templateId, string? notes)
        => Run(key, env, () => _svc.EditTemplateNotesAsync(templateId, notes));

    public Task<IActionResult> OnPostDeleteTemplateAsync(string key, EnvironmentType env, Guid templateId)
        => Run(key, env, () => _svc.DeleteTemplateAsync(templateId));

    private async Task<IActionResult> Run(string key, EnvironmentType env, Func<Task> action)
    {
        try { await action(); }
        catch (WorkflowException ex) { TempData["Error"] = ex.Message; }
        return RedirectToPage("Edit", new { key, env });
    }
}
