namespace MortgageLaw.EdcTracker.Models;

public class WorkflowStep
{
    private readonly List<WorkflowStepEvent> _events = new();

    public Guid Id { get; private set; } = Guid.NewGuid();
    public Guid OnboardingRunId { get; private set; }
    public string TemplateStepKey { get; private set; } = "";
    public string DisplayName { get; private set; } = "";
    public int SequenceNumber { get; private set; }
    public StepStatus Status { get; private set; } = StepStatus.NotStarted;
    public OwnerRole OwnerRole { get; private set; }
    public string? BlockerReason { get; private set; }
    public string? Notes { get; private set; }
    public DateTime? StartedUtc { get; private set; }
    public DateTime? CompletedUtc { get; private set; }

    public IReadOnlyList<WorkflowStepEvent> Events => _events;

    private WorkflowStep() { }

    internal static WorkflowStep Create(Guid runId, string key, string displayName, int seq, OwnerRole owner)
        => new() { OnboardingRunId = runId, TemplateStepKey = key, DisplayName = displayName, SequenceNumber = seq, OwnerRole = owner };

    public static bool IsValidTransition(StepStatus from, StepStatus to) => (from, to) switch
    {
        (StepStatus.NotStarted, StepStatus.Waiting) => true,
        (StepStatus.NotStarted, StepStatus.InProgress) => true,
        (StepStatus.NotStarted, StepStatus.Skipped) => true,
        (StepStatus.Waiting, StepStatus.InProgress) => true,
        (StepStatus.Waiting, StepStatus.Blocked) => true,
        (StepStatus.Waiting, StepStatus.Completed) => true,
        (StepStatus.Waiting, StepStatus.Skipped) => true,
        (StepStatus.InProgress, StepStatus.Waiting) => true,
        (StepStatus.InProgress, StepStatus.Blocked) => true,
        (StepStatus.InProgress, StepStatus.Completed) => true,
        (StepStatus.InProgress, StepStatus.Skipped) => true,
        (StepStatus.Blocked, StepStatus.InProgress) => true,
        (StepStatus.Blocked, StepStatus.Waiting) => true,
        (StepStatus.Blocked, StepStatus.Completed) => true,

        // Uncheck — reopen from a terminal state.
        (StepStatus.Completed, StepStatus.InProgress) => true,
        (StepStatus.Completed, StepStatus.NotStarted) => true,
        (StepStatus.Skipped, StepStatus.InProgress) => true,
        (StepStatus.Skipped, StepStatus.NotStarted) => true,

        _ => false
    };

    internal void TransitionTo(StepStatus newStatus, ActorType actor, string? note = null, string? blockerReason = null)
    {
        if (!IsValidTransition(Status, newStatus))
            throw new WorkflowException($"Cannot move step '{DisplayName}' from {Status} to {newStatus}.");
        if (newStatus == StepStatus.Blocked && string.IsNullOrWhiteSpace(blockerReason))
            throw new WorkflowException("A blocker reason is required.");

        var from = Status;
        Status = newStatus;
        if (newStatus == StepStatus.InProgress && StartedUtc is null) StartedUtc = DateTime.UtcNow;
        if (newStatus is StepStatus.Completed or StepStatus.Skipped) CompletedUtc = DateTime.UtcNow;
        else CompletedUtc = null;
        BlockerReason = newStatus == StepStatus.Blocked ? blockerReason!.Trim() : null;

        _events.Add(WorkflowStepEvent.Create(Id, actor, AuditEventType.StatusChanged, $"{{\"from\":\"{from}\",\"to\":\"{newStatus}\"}}"));
        if (!string.IsNullOrWhiteSpace(note)) AppendNote(note, actor);
    }

    internal void AppendNote(string note, ActorType actor)
    {
        if (string.IsNullOrWhiteSpace(note)) return;
        Notes = string.IsNullOrEmpty(Notes) ? note.Trim() : $"{Notes}\n---\n{note.Trim()}";
        _events.Add(WorkflowStepEvent.Create(Id, actor, AuditEventType.NoteAdded, $"{{\"length\":{note.Trim().Length}}}"));
    }

    internal void Reassign(OwnerRole owner, ActorType actor)
    {
        OwnerRole = owner;
        _events.Add(WorkflowStepEvent.Create(Id, actor, AuditEventType.OwnerChanged, $"{{\"to\":\"{owner}\"}}"));
    }

    internal void Rename(string newDisplayName, ActorType actor)
    {
        if (string.IsNullOrWhiteSpace(newDisplayName)) throw new WorkflowException("Step display name is required.");
        var trimmed = newDisplayName.Trim();
        if (trimmed.Length > 200) throw new WorkflowException("Step display name too long (max 200 chars).");
        var old = DisplayName;
        DisplayName = trimmed;
        _events.Add(WorkflowStepEvent.Create(Id, actor, AuditEventType.StepRenamed,
            $"{{\"from\":\"{EscapeJson(old)}\",\"to\":\"{EscapeJson(trimmed)}\"}}"));
    }

    internal void SetNotes(string? notes, ActorType actor)
    {
        var trimmed = notes?.Trim();
        if (trimmed is { Length: > 5000 }) throw new WorkflowException("Notes too long (max 5000 chars).");
        Notes = string.IsNullOrEmpty(trimmed) ? null : trimmed;
        _events.Add(WorkflowStepEvent.Create(Id, actor, AuditEventType.NotesEdited,
            $"{{\"length\":{trimmed?.Length ?? 0}}}"));
    }

    internal void EditBlockerReason(string reason, ActorType actor)
    {
        if (Status != StepStatus.Blocked)
            throw new WorkflowException("Blocker reason can only be edited while the step is Blocked.");
        if (string.IsNullOrWhiteSpace(reason)) throw new WorkflowException("A blocker reason is required.");
        BlockerReason = reason.Trim();
        _events.Add(WorkflowStepEvent.Create(Id, actor, AuditEventType.BlockerReasonEdited,
            $"{{\"length\":{BlockerReason.Length}}}"));
    }

    private static string EscapeJson(string s) => s.Replace("\\", "\\\\").Replace("\"", "\\\"");

    public void AppendSystemEvent(AuditEventType eventType, string payloadJson)
    {
        _events.Add(WorkflowStepEvent.Create(Id, ActorType.System, eventType, payloadJson ?? ""));
    }
}
