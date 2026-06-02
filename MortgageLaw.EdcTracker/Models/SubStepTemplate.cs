namespace MortgageLaw.EdcTracker.Models;

public class SubStepTemplate
{
    public Guid Id { get; private set; } = Guid.NewGuid();
    public string TemplateStepKey { get; private set; } = "";
    public EnvironmentType EnvironmentType { get; private set; }
    public string? Notes { get; private set; }
    public DateTime CreatedUtc { get; private set; } = DateTime.UtcNow;
    public DateTime UpdatedUtc { get; private set; } = DateTime.UtcNow;

    private SubStepTemplate() { }

    public static SubStepTemplate Create(string templateStepKey, EnvironmentType environmentType)
    {
        if (string.IsNullOrWhiteSpace(templateStepKey)) throw new WorkflowException("Template step key is required.");
        return new SubStepTemplate
        {
            TemplateStepKey = templateStepKey.Trim(),
            EnvironmentType = environmentType,
        };
    }

    public void EditNotes(string? notes)
    {
        var trimmed = notes?.Trim();
        if (trimmed is { Length: > 500 }) throw new WorkflowException("Notes too long (max 500 chars).");
        Notes = string.IsNullOrEmpty(trimmed) ? null : trimmed;
    }

    public void TouchUpdated() => UpdatedUtc = DateTime.UtcNow;
}
