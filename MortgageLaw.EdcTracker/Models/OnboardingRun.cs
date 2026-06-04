namespace MortgageLaw.EdcTracker.Models;

public class OnboardingRun
{
    private readonly List<WorkflowStep> _steps = new();

    public Guid Id { get; private set; } = Guid.NewGuid();
    public Guid LenderClientId { get; private set; }
    public EnvironmentType EnvironmentType { get; private set; }
    public Guid WorkflowTemplateId { get; private set; }
    public int WorkflowTemplateVersion { get; private set; }
    public RunStatus Status { get; private set; } = RunStatus.NotStarted;
    public DateTime? StartedUtc { get; private set; }
    public DateTime? CompletedUtc { get; private set; }
    public Guid? ParentRunId { get; private set; }

    public IReadOnlyList<WorkflowStep> Steps => _steps;

    private OnboardingRun() { }

    public static OnboardingRun Create(Guid lenderId, EnvironmentType env, Guid templateId, int version,
        IEnumerable<(string Key, string DisplayName, OwnerRole Owner)> stepDefs, Guid? parentRunId = null)
    {
        var run = new OnboardingRun
        {
            LenderClientId = lenderId, EnvironmentType = env,
            WorkflowTemplateId = templateId, WorkflowTemplateVersion = version, ParentRunId = parentRunId
        };
        var seq = 1;
        foreach (var d in stepDefs)
            run._steps.Add(WorkflowStep.Create(run.Id, d.Key, d.DisplayName, seq++, d.Owner));
        if (run._steps.Count == 0) throw new WorkflowException("A template must define at least one step.");
        return run;
    }

    public void Start(ActorType actor = ActorType.User)
    {
        if (Status != RunStatus.NotStarted) throw new WorkflowException($"Run is already {Status}.");
        Status = RunStatus.InProgress;
        StartedUtc = DateTime.UtcNow;
        _steps.OrderBy(s => s.SequenceNumber).First().TransitionTo(StepStatus.InProgress, actor);
    }

    public void AdvanceStep(Guid stepId, StepStatus newStatus, ActorType actor, string? note = null, string? blockerReason = null)
    {
        var step = _steps.FirstOrDefault(s => s.Id == stepId) ?? throw new WorkflowException("Step not found.");
        if (newStatus == StepStatus.Completed && !PredecessorsClosed(step))
            throw new WorkflowException($"Finish earlier steps before completing step #{step.SequenceNumber}.");
        step.TransitionTo(newStatus, actor, note, blockerReason);
        Recompute();
        // Auto-advance the next NotStarted step only when the user closed a step (forward motion).
        // Skipping this on reverse transitions (reopen / reset) prevents the auto-advance from
        // immediately undoing the user's manual reset.
        if (newStatus is StepStatus.Completed or StepStatus.Skipped)
            AdvanceNextStep(actor);
    }

    public void AppendStepNote(Guid stepId, string note, ActorType actor)
        => (_steps.FirstOrDefault(s => s.Id == stepId) ?? throw new WorkflowException("Step not found.")).AppendNote(note, actor);

    public void ReassignStep(Guid stepId, OwnerRole owner, ActorType actor)
        => (_steps.FirstOrDefault(s => s.Id == stepId) ?? throw new WorkflowException("Step not found.")).Reassign(owner, actor);

    public void RenameStep(Guid stepId, string newDisplayName, ActorType actor)
        => (_steps.FirstOrDefault(s => s.Id == stepId)
            ?? throw new WorkflowException("Step not found.")).Rename(newDisplayName, actor);

    public void SetStepNotes(Guid stepId, string? notes, ActorType actor)
        => (_steps.FirstOrDefault(s => s.Id == stepId)
            ?? throw new WorkflowException("Step not found.")).SetNotes(notes, actor);

    public void EditStepBlockerReason(Guid stepId, string reason, ActorType actor)
        => (_steps.FirstOrDefault(s => s.Id == stepId)
            ?? throw new WorkflowException("Step not found.")).EditBlockerReason(reason, actor);

    public void AppendStepSystemEvent(Guid stepId, AuditEventType eventType, string payloadJson)
        => (_steps.FirstOrDefault(s => s.Id == stepId) ?? throw new WorkflowException("Step not found."))
            .AppendSystemEvent(eventType, payloadJson);

    public void Cancel()
    {
        if (Status == RunStatus.Completed) throw new WorkflowException("Cannot cancel a completed run.");
        if (Status == RunStatus.Cancelled) throw new WorkflowException("Run is already cancelled.");
        Status = RunStatus.Cancelled;
        CompletedUtc ??= DateTime.UtcNow;
    }

    public bool CanPromoteToProduction => EnvironmentType == EnvironmentType.UAT && Status == RunStatus.Completed;

    private bool PredecessorsClosed(WorkflowStep step) =>
        _steps.Where(s => s.SequenceNumber < step.SequenceNumber)
              .All(s => s.Status is StepStatus.Completed or StepStatus.Skipped);

    private void Recompute()
    {
        if (_steps.All(s => s.Status is StepStatus.Completed or StepStatus.Skipped))
        {
            Status = RunStatus.Completed; CompletedUtc = DateTime.UtcNow; return;
        }
        Status = _steps.Any(s => s.Status == StepStatus.Blocked) ? RunStatus.Blocked : RunStatus.InProgress;
    }

    private void AdvanceNextStep(ActorType actor)
    {
        if (Status is RunStatus.Completed or RunStatus.Cancelled) return;
        var next = _steps.OrderBy(s => s.SequenceNumber).FirstOrDefault(s => s.Status == StepStatus.NotStarted);
        if (next is null) return;
        if (!_steps.Where(s => s.SequenceNumber < next.SequenceNumber).All(s => s.Status is StepStatus.Completed or StepStatus.Skipped)) return;
        next.TransitionTo(next.OwnerRole == OwnerRole.MortgageLaw ? StepStatus.InProgress : StepStatus.Waiting, actor);
    }
}
