using MortgageLaw.EdcTracker.Models;

namespace MortgageLaw.EdcTracker.Services;

public record ProgressInfo(int Done, int Total, int Pct);

public record StepSummary(int SequenceNumber, string DisplayName);

public record CardModel(
    Guid LenderId,
    string LenderName,
    LenderStatus LenderStatus,
    Guid? RunId,
    EnvironmentType? Phase,
    RunStatus Status,
    ProgressInfo Progress,
    StepSummary? CurrentStep,
    OwnerRole? Owner,
    DateTime? Due,
    bool IsBlocked,
    bool IsOverdue,
    string? BlockerReason,
    bool HasPriorRun);

public static class CardModelProjection
{
    private static readonly HashSet<StepStatus> Terminal = new()
    {
        StepStatus.Completed, StepStatus.Skipped
    };

    public static RunStatus DeriveRunStatus(OnboardingRun run)
    {
        if (run.Status == RunStatus.Cancelled) return RunStatus.Cancelled;
        if (run.Steps.Any(s => s.Status == StepStatus.Blocked)) return RunStatus.Blocked;
        if (run.Steps.All(s => Terminal.Contains(s.Status))) return RunStatus.Completed;
        if (run.Steps.Any(s => s.Status != StepStatus.NotStarted)) return RunStatus.InProgress;
        return RunStatus.NotStarted;
    }

    public static WorkflowStep CurrentStep(OnboardingRun run)
    {
        var ordered = run.Steps.OrderBy(s => s.SequenceNumber).ToList();
        var next = ordered.FirstOrDefault(s => !Terminal.Contains(s.Status));
        return next ?? ordered.Last();
    }

    public static ProgressInfo Progress(OnboardingRun run)
    {
        var total = run.Steps.Count;
        var done = run.Steps.Count(s => Terminal.Contains(s.Status));
        var pct = total == 0 ? 0 : (int)Math.Round(done * 100.0 / total);
        return new ProgressInfo(done, total, pct);
    }

    public static CardModel BuildCardModel(LenderClient lender, IReadOnlyList<OnboardingRun> runs)
    {
        if (runs.Count == 0)
        {
            return new CardModel(
                lender.Id, lender.Name, lender.Status,
                RunId: null, Phase: null, Status: RunStatus.NotStarted,
                Progress: new ProgressInfo(0, 0, 0),
                CurrentStep: null, Owner: null, Due: null,
                IsBlocked: false, IsOverdue: false,
                BlockerReason: null, HasPriorRun: false);
        }

        var latest = runs.OrderBy(r => r.StartedUtc ?? DateTime.MinValue).Last();
        var status = DeriveRunStatus(latest);
        var current = CurrentStep(latest);
        var prog = Progress(latest);
        var blockerReason = latest.Steps
            .OrderBy(s => s.SequenceNumber)
            .FirstOrDefault(s => s.Status == StepStatus.Blocked)?.BlockerReason;

        return new CardModel(
            lender.Id, lender.Name, lender.Status,
            RunId: latest.Id,
            Phase: latest.EnvironmentType,
            Status: status,
            Progress: prog,
            CurrentStep: new StepSummary(current.SequenceNumber, current.DisplayName),
            Owner: current.OwnerRole,
            Due: null,
            IsBlocked: status == RunStatus.Blocked,
            IsOverdue: false,
            BlockerReason: blockerReason,
            HasPriorRun: runs.Count > 1);
    }
}
