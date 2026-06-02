namespace MortgageLaw.EdcTracker.Models;

public class WorkflowStepEvent
{
    public long Id { get; private set; }
    public Guid WorkflowStepId { get; private set; }
    public ActorType ActorType { get; private set; }
    public AuditEventType EventType { get; private set; }
    public string PayloadJson { get; private set; } = "";
    public DateTime OccurredUtc { get; private set; } = DateTime.UtcNow;

    private WorkflowStepEvent() { }

    internal static WorkflowStepEvent Create(Guid stepId, ActorType actor, AuditEventType eventType, string payloadJson)
        => new() { WorkflowStepId = stepId, ActorType = actor, EventType = eventType, PayloadJson = payloadJson };
}
