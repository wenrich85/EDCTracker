namespace MortgageLaw.EdcTracker.Models;

public class SubStepTemplateItem
{
    public Guid Id { get; private set; } = Guid.NewGuid();
    public Guid SubStepTemplateId { get; private set; }
    public int SequenceNumber { get; private set; }
    public string DisplayName { get; private set; } = "";
    public OwnerRole? OwnerRole { get; private set; }
    public string? Notes { get; private set; }
    public DateTime CreatedUtc { get; private set; } = DateTime.UtcNow;

    private SubStepTemplateItem() { }

    public static SubStepTemplateItem Create(Guid subStepTemplateId, string displayName, int sequenceNumber, OwnerRole? ownerRole)
    {
        if (string.IsNullOrWhiteSpace(displayName)) throw new WorkflowException("Item name is required.");
        if (sequenceNumber <= 0) throw new WorkflowException("Sequence number must be positive.");
        return new SubStepTemplateItem
        {
            SubStepTemplateId = subStepTemplateId,
            SequenceNumber = sequenceNumber,
            DisplayName = displayName.Trim(),
            OwnerRole = ownerRole,
        };
    }

    public void Rename(string newName)
    {
        if (string.IsNullOrWhiteSpace(newName)) throw new WorkflowException("Item name is required.");
        DisplayName = newName.Trim();
    }

    public void Reassign(OwnerRole? ownerRole) => OwnerRole = ownerRole;

    public void EditNotes(string? notes)
    {
        var trimmed = notes?.Trim();
        if (trimmed is { Length: > 500 }) throw new WorkflowException("Notes too long (max 500 chars).");
        Notes = string.IsNullOrEmpty(trimmed) ? null : trimmed;
    }

    public void SetSequence(int newSequence)
    {
        if (newSequence <= 0) throw new WorkflowException("Sequence number must be positive.");
        SequenceNumber = newSequence;
    }
}
