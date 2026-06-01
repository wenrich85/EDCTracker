using MortgageLaw.EdcTracker.Models;

namespace MortgageLaw.EdcTracker.Services;

public static class MailtoBuilder
{
    public static string Build(EmailDraft draft)
    {
        var to = Uri.EscapeDataString(draft.ToCsv);
        var parts = new List<string>
        {
            "subject=" + Uri.EscapeDataString(draft.Subject),
            "body=" + Uri.EscapeDataString(draft.Body)
        };
        if (!string.IsNullOrWhiteSpace(draft.CcCsv))
            parts.Insert(0, "cc=" + Uri.EscapeDataString(draft.CcCsv));
        return $"mailto:{to}?{string.Join("&", parts)}";
    }
}
