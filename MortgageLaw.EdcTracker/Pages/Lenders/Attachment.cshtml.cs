using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using MortgageLaw.EdcTracker.Models;
using MortgageLaw.EdcTracker.Services;

namespace MortgageLaw.EdcTracker.Pages.Lenders;

public class AttachmentModel : PageModel
{
    private readonly AttachmentService _svc;
    public AttachmentModel(AttachmentService svc) => _svc = svc;

    public async Task<IActionResult> OnGetAsync(Guid id, CancellationToken ct)
    {
        try
        {
            var (stream, attachment) = await _svc.OpenForDownloadAsync(id, ct);
            return File(stream, attachment.ContentType, attachment.OriginalFileName);
        }
        catch (WorkflowException ex)
        {
            return NotFound(ex.Message);
        }
    }
}
