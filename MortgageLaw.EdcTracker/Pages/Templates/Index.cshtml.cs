using Microsoft.AspNetCore.Mvc.RazorPages;
using MortgageLaw.EdcTracker.Services;

namespace MortgageLaw.EdcTracker.Pages.Templates;

public class IndexModel : PageModel
{
    private readonly SubStepTemplateService _svc;
    public IndexModel(SubStepTemplateService svc) => _svc = svc;

    public IReadOnlyList<TemplateSummary> Summaries { get; private set; } = Array.Empty<TemplateSummary>();

    public async Task OnGetAsync() => Summaries = await _svc.ListSummariesAsync();
}
