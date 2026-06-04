namespace MortgageLaw.EdcTracker.Models;

public class WorkflowSubStep
{
    public Guid Id { get; private set; } = Guid.NewGuid();
    public Guid WorkflowStepId { get; private set; }
    public int SequenceNumber { get; private set; }
    public string DisplayName { get; private set; } = "";
    public StepStatus Status { get; private set; } = StepStatus.NotStarted;
    public OwnerRole OwnerRole { get; private set; }
    public string? BlockerReason { get; private set; }
    public string? Notes { get; private set; }
    public Guid? SourceTemplateItemId { get; private set; }
    public DateTime CreatedUtc { get; private set; } = DateTime.UtcNow;
    public DateTime? StartedUtc { get; private set; }
    public DateTime? CompletedUtc { get; private set; }

    private WorkflowSubStep() { }

    public static WorkflowSubStep Create(Guid workflowStepId, string displayName, int sequenceNumber, OwnerRole ownerRole, Guid? sourceTemplateItemId = null)
    {
        if (string.IsNullOrWhiteSpace(displayName)) throw new WorkflowException("Sub-step name is required.");
        if (sequenceNumber <= 0) throw new WorkflowException("Sequence number must be positive.");
        return new WorkflowSubStep
        {
            WorkflowStepId = workflowStepId,
            DisplayName = displayName.Trim(),
            SequenceNumber = sequenceNumber,
            OwnerRole = ownerRole,
            SourceTemplateItemId = sourceTemplateItemId,
        };
    }

    public void Rename(string newName)
    {
        if (string.IsNullOrWhiteSpace(newName)) throw new WorkflowException("Sub-step name is required.");
        DisplayName = newName.Trim();
    }

    public void Reassign(OwnerRole owner) => OwnerRole = owner;

    public void Reorder(int newSequence)
    {
        if (newSequence <= 0) throw new WorkflowException("Sequence number must be positive.");
        SequenceNumber = newSequence;
    }

    public void LinkToTemplateItem(Guid templateItemId)
    {
        if (templateItemId == Guid.Empty) throw new WorkflowException("Template item id is required.");
        SourceTemplateItemId = templateItemId;
    }

    public void TransitionTo(StepStatus newStatus, string? note = null, string? blockerReason = null)
    {
        if (!WorkflowStep.IsValidTransition(Status, newStatus))
            throw new WorkflowException($"Cannot move sub-step '{DisplayName}' from {Status} to {newStatus}.");
        if (newStatus == StepStatus.Blocked && string.IsNullOrWhiteSpace(blockerReason))
            throw new WorkflowException("A blocker reason is required.");

        Status = newStatus;

        if (newStatus == StepStatus.InProgress && StartedUtc is null)
            StartedUtc = DateTime.UtcNow;
        if (newStatus is StepStatus.Completed or StepStatus.Skipped)
            CompletedUtc = DateTime.UtcNow;
        else
            CompletedUtc = null;

        BlockerReason = newStatus == StepStatus.Blocked ? blockerReason!.Trim() : null;

        if (!string.IsNullOrWhiteSpace(note))
            AppendNote(note);
    }

    public void AppendNote(string note)
    {
        if (string.IsNullOrWhiteSpace(note)) return;
        var trimmed = note.Trim();
        Notes = string.IsNullOrEmpty(Notes) ? trimmed : $"{Notes}\n---\n{trimmed}";
    }
}
