namespace MortgageLaw.EdcTracker.Models;

public class RunEvent
{
    public long Id { get; private set; }
    public Guid OnboardingRunId { get; private set; }
    public ActorType ActorType { get; private set; }
    public string EventType { get; private set; } = "";
    public string PayloadJson { get; private set; } = "";
    public DateTime OccurredUtc { get; private set; } = DateTime.UtcNow;

    private RunEvent() { }

    internal static RunEvent Create(Guid runId, ActorType actor, string eventType, string payloadJson = "")
    {
        if (string.IsNullOrWhiteSpace(eventType)) throw new WorkflowException("Event type is required.");
        return new RunEvent
        {
            OnboardingRunId = runId,
            ActorType = actor,
            EventType = eventType,
            PayloadJson = payloadJson ?? "",
        };
    }
}
