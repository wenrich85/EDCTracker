using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Microsoft.EntityFrameworkCore;
using MortgageLaw.EdcTracker.Data;
using MortgageLaw.EdcTracker.Models;
using MortgageLaw.EdcTracker.Services;

namespace MortgageLaw.EdcTracker.Pages.Templates;

public class EditModel : PageModel
{
    private readonly AppDbContext _db;
    private readonly SubStepTemplateService _svc;
    private readonly TemplateAttachmentService _photos;

    public EditModel(AppDbContext db, SubStepTemplateService svc, TemplateAttachmentService photos)
    {
        _db = db; _svc = svc; _photos = photos;
    }

    public string TemplateStepKey { get; private set; } = "";
    public EnvironmentType EnvironmentType { get; private set; }
    public SubStepTemplate? Template { get; private set; }
    public IReadOnlyList<SubStepTemplateItem> Items { get; private set; } = Array.Empty<SubStepTemplateItem>();
    public IReadOnlyDictionary<Guid, IReadOnlyList<SubStepTemplateItemAttachment>> PhotosByItem { get; private set; }
        = new Dictionary<Guid, IReadOnlyList<SubStepTemplateItemAttachment>>();

    [BindProperty] public string DisplayName { get; set; } = "";
    [BindProperty] public OwnerRole? OwnerRole { get; set; }

    public async Task<IActionResult> OnGetAsync(string key, EnvironmentType env)
    {
        TemplateStepKey = key;
        EnvironmentType = env;
        Template = await _svc.GetAsync(key, env);
        Items = Template is null ? Array.Empty<SubStepTemplateItem>() : await _svc.GetItemsAsync(Template.Id);
        var itemIds = Items.Select(i => i.Id).ToList();
        var photos = itemIds.Count == 0
            ? new List<SubStepTemplateItemAttachment>()
            : await _db.SubStepTemplateItemAttachments
                .Where(a => itemIds.Contains(a.SubStepTemplateItemId))
                .OrderBy(a => a.UploadedUtc)
                .ToListAsync();
        PhotosByItem = photos.GroupBy(a => a.SubStepTemplateItemId)
            .ToDictionary(g => g.Key, g => (IReadOnlyList<SubStepTemplateItemAttachment>)g.ToList());
        return Page();
    }

    public async Task<IActionResult> OnPostAddItemAsync(string key, EnvironmentType env, IFormFile? photo, string? photoCaption)
    {
        try
        {
            var item = await _svc.AddItemAsync(key, env, DisplayName, OwnerRole);
            if (photo is not null && photo.Length > 0)
            {
                await _photos.UploadAsync(item.Id, photo, photoCaption);
            }
        }
        catch (WorkflowException ex)
        {
            TempData["Error"] = ex.Message;
        }
        return RedirectToPage("Edit", new { key, env });
    }

    public Task<IActionResult> OnPostRenameItemAsync(string key, EnvironmentType env, Guid itemId, string displayName)
        => Run(key, env, () => _svc.RenameItemAsync(itemId, displayName));

    public Task<IActionResult> OnPostReassignItemAsync(string key, EnvironmentType env, Guid itemId, OwnerRole? ownerRole)
        => Run(key, env, () => _svc.ReassignItemAsync(itemId, ownerRole));

    public Task<IActionResult> OnPostEditItemNotesAsync(string key, EnvironmentType env, Guid itemId, string? notes)
        => Run(key, env, () => _svc.EditItemNotesAsync(itemId, notes));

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

    public async Task<IActionResult> OnPostUploadPhotoAsync(string key, EnvironmentType env, Guid itemId, IFormFile file, string? caption)
    {
        try { await _photos.UploadAsync(itemId, file, caption); }
        catch (WorkflowException ex) { TempData["Error"] = ex.Message; }
        return RedirectToPage("Edit", new { key, env });
    }

    public async Task<IActionResult> OnPostDeletePhotoAsync(string key, EnvironmentType env, Guid attachmentId)
    {
        try { await _photos.DeleteAsync(attachmentId); }
        catch (WorkflowException ex) { TempData["Error"] = ex.Message; }
        return RedirectToPage("Edit", new { key, env });
    }

    public async Task<IActionResult> OnPostEditPhotoCaptionAsync(string key, EnvironmentType env, Guid attachmentId, string? caption)
    {
        try { await _photos.EditCaptionAsync(attachmentId, caption); }
        catch (WorkflowException ex) { TempData["Error"] = ex.Message; }
        return RedirectToPage("Edit", new { key, env });
    }

    private async Task<IActionResult> Run(string key, EnvironmentType env, Func<Task> action)
    {
        try { await action(); }
        catch (WorkflowException ex) { TempData["Error"] = ex.Message; }
        return RedirectToPage("Edit", new { key, env });
    }
}
