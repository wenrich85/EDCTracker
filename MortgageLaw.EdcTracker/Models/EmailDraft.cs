namespace MortgageLaw.EdcTracker.Models;

public enum DraftStatus { Draft = 1, Approved = 2, Dismissed = 3 }

public class EmailDraft
{
    public Guid Id { get; private set; } = Guid.NewGuid();
    public Guid OnboardingRunId { get; private set; }
    public Guid? WorkflowStepId { get; private set; }
    public string TemplateKey { get; private set; } = "";
    public string Subject { get; private set; } = "";
    public string Body { get; private set; } = "";
    public string ToCsv { get; private set; } = "";
    public string CcCsv { get; private set; } = "";
    public DraftStatus Status { get; private set; } = DraftStatus.Draft;
    public DateTime CreatedUtc { get; private set; } = DateTime.UtcNow;
    public DateTime? ApprovedUtc { get; private set; }
    public DateTime? DismissedUtc { get; private set; }

    private EmailDraft() { }

    public static EmailDraft Create(Guid runId, Guid? stepId, string templateKey,
        string subject, string body, string toCsv, string ccCsv)
    {
        if (string.IsNullOrWhiteSpace(subject)) throw new WorkflowException("Subject is required.");
        if (string.IsNullOrWhiteSpace(toCsv)) throw new WorkflowException("At least one recipient is required.");
        return new EmailDraft
        {
            OnboardingRunId = runId,
            WorkflowStepId = stepId,
            TemplateKey = templateKey ?? "",
            Subject = subject.Trim(),
            Body = body ?? "",
            ToCsv = toCsv.Trim(),
            CcCsv = ccCsv.Trim()
        };
    }

    public void Edit(string subject, string body, string toCsv, string ccCsv)
    {
        if (Status != DraftStatus.Draft) throw new WorkflowException("Only Draft emails can be edited.");
        if (string.IsNullOrWhiteSpace(subject)) throw new WorkflowException("Subject is required.");
        if (string.IsNullOrWhiteSpace(toCsv)) throw new WorkflowException("At least one recipient is required.");
        Subject = subject.Trim();
        Body = body ?? "";
        ToCsv = toCsv.Trim();
        CcCsv = ccCsv.Trim();
    }

    public void Approve()
    {
        if (Status != DraftStatus.Draft) throw new WorkflowException($"Cannot approve a {Status} email.");
        Status = DraftStatus.Approved;
        ApprovedUtc = DateTime.UtcNow;
    }

    public void Dismiss()
    {
        if (Status == DraftStatus.Dismissed) return;
        Status = DraftStatus.Dismissed;
        DismissedUtc = DateTime.UtcNow;
    }
}
