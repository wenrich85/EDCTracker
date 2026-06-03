using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using MortgageLaw.EdcTracker.Models;
using MortgageLaw.EdcTracker.Services;

namespace MortgageLaw.EdcTracker.Pages.Templates;

public class PhotoDownloadModel : PageModel
{
    private readonly TemplateAttachmentService _svc;
    public PhotoDownloadModel(TemplateAttachmentService svc) => _svc = svc;

    public async Task<IActionResult> OnGetAsync(Guid id, CancellationToken ct)
    {
        try
        {
            var (stream, att) = await _svc.OpenForDownloadAsync(id, ct);
            return File(stream, att.ContentType);
        }
        catch (WorkflowException)
        {
            return NotFound();
        }
    }
}
