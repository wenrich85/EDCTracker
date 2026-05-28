using System.Text.Json;

namespace MortgageLaw.EdcTracker.Models;

public record TemplateStep(string Key, string DisplayName, int SequenceNumber, OwnerRole OwnerRole);

public class WorkflowTemplate
{
    public Guid Id { get; private set; } = Guid.NewGuid();
    public int Version { get; private set; }
    public EnvironmentType EnvironmentType { get; private set; }
    public string Name { get; private set; } = "";
    public string DefinitionJson { get; private set; } = "[]";
    public bool IsActive { get; private set; } = true;
    public DateTime CreatedUtc { get; private set; } = DateTime.UtcNow;

    private WorkflowTemplate() { }

    public static WorkflowTemplate Create(EnvironmentType env, int version, string name, IReadOnlyList<TemplateStep> steps)
        => new() { EnvironmentType = env, Version = version, Name = name, DefinitionJson = JsonSerializer.Serialize(steps) };

    public IReadOnlyList<TemplateStep> GetSteps()
        => JsonSerializer.Deserialize<List<TemplateStep>>(DefinitionJson) ?? new();

    public IEnumerable<(string, string, OwnerRole)> StepDefs()
        => GetSteps().OrderBy(s => s.SequenceNumber).Select(s => (s.Key, s.DisplayName, s.OwnerRole));
}
