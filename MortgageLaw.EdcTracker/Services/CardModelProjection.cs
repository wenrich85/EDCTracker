using System.Text.Json;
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

    private static readonly HashSet<StepStatus> Active = new()
    {
        StepStatus.InProgress, StepStatus.Waiting, StepStatus.Blocked,
    };

    public static DateTime? DueDateForStep(WorkflowStep step, DateTime now)
    {
        if (Terminal.Contains(step.Status)) return null;
        if (step.Status == StepStatus.NotStarted) return null;
        if (step.StartedUtc is null) return null;
        var days = step.Status switch
        {
            StepStatus.Waiting => 10,
            StepStatus.Blocked => 6,
            _ => 5,
        };
        return step.StartedUtc.Value.AddDays(days);
    }

    public static bool IsOverdue(WorkflowStep step, DateTime now)
    {
        var due = DueDateForStep(step, now);
        return due is not null && Active.Contains(step.Status) && due.Value < now;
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
        var now = DateTime.UtcNow;
        var due = DueDateForStep(current, now);
        var isOverdue = IsOverdue(current, now);

        return new CardModel(
            lender.Id, lender.Name, lender.Status,
            RunId: latest.Id,
            Phase: latest.EnvironmentType,
            Status: status,
            Progress: prog,
            CurrentStep: new StepSummary(current.SequenceNumber, current.DisplayName),
            Owner: current.OwnerRole,
            Due: due,
            IsBlocked: status == RunStatus.Blocked,
            IsOverdue: isOverdue,
            BlockerReason: blockerReason,
            HasPriorRun: runs.Count > 1);
    }

    public record AuditTimelineItem(string Icon, string Text, string Actor, DateTime When, bool IsBlocker);

    public static IReadOnlyList<AuditTimelineItem> AuditTimeline(WorkflowStep step)
    {
        var items = new List<AuditTimelineItem>();

        if (step.StartedUtc is not null)
            items.Add(new AuditTimelineItem("play", "Step started", "A team member", step.StartedUtc.Value, false));

        foreach (var ev in step.Events)
            items.Add(Humanize(ev));

        if (step.CompletedUtc is not null)
            items.Add(new AuditTimelineItem("check", "Step completed", "A team member", step.CompletedUtc.Value, false));

        if (step.Status == StepStatus.Blocked && !string.IsNullOrEmpty(step.BlockerReason))
        {
            var firstEventWhen = step.Events.Count > 0 ? step.Events[0].OccurredUtc : (DateTime?)null;
            var when = firstEventWhen ?? step.StartedUtc;
            if (when is not null)
                items.Add(new AuditTimelineItem("alert", step.BlockerReason!, "A team member", when.Value, true));
        }

        var seen = new HashSet<string>();
        return items
            .Where(x => seen.Add($"{x.Text}|{x.When:O}"))
            .OrderBy(x => x.When)
            .ToList();
    }

    private static AuditTimelineItem Humanize(WorkflowStepEvent ev)
    {
        var actor = ev.ActorType == ActorType.System ? "System" : "A team member";
        return ev.EventType switch
        {
            AuditEventType.StatusChanged => new AuditTimelineItem(
                "progress",
                $"Status changed from {ReadPayloadField(ev.PayloadJson, "from") ?? "?"} to {ReadPayloadField(ev.PayloadJson, "to") ?? "?"}",
                actor, ev.OccurredUtc, false),
            AuditEventType.OwnerChanged => new AuditTimelineItem(
                "user",
                $"Owner reassigned to {ReadPayloadField(ev.PayloadJson, "to") ?? "?"}",
                actor, ev.OccurredUtc, false),
            AuditEventType.NoteAdded => new AuditTimelineItem(
                "note", "Note added", actor, ev.OccurredUtc, false),
            AuditEventType.TokenProbe => HumanizeTokenProbe(ev, actor),
            AuditEventType.StepRenamed => new AuditTimelineItem(
                "edit",
                $"Step renamed to “{ReadPayloadField(ev.PayloadJson, "to") ?? "?"}”",
                actor, ev.OccurredUtc, false),
            AuditEventType.NotesEdited => new AuditTimelineItem(
                "note", "Notes edited", actor, ev.OccurredUtc, false),
            AuditEventType.BlockerReasonEdited => new AuditTimelineItem(
                "alert", "Blocker reason updated", actor, ev.OccurredUtc, false),

            AuditEventType.SubStepAdded => new AuditTimelineItem(
                "play",
                $"Sub-step added: “{ReadPayloadField(ev.PayloadJson, "name") ?? "?"}”",
                actor, ev.OccurredUtc, false),

            AuditEventType.SubStepRenamed => new AuditTimelineItem(
                "edit",
                $"Sub-step renamed to “{ReadPayloadField(ev.PayloadJson, "to") ?? "?"}”",
                actor, ev.OccurredUtc, false),

            AuditEventType.SubStepOwnerChanged => new AuditTimelineItem(
                "user",
                $"Sub-step owner reassigned to {ReadPayloadField(ev.PayloadJson, "to") ?? "?"}",
                actor, ev.OccurredUtc, false),

            AuditEventType.SubStepStatusChanged => new AuditTimelineItem(
                "progress",
                $"Sub-step status changed from {ReadPayloadField(ev.PayloadJson, "from") ?? "?"} to {ReadPayloadField(ev.PayloadJson, "to") ?? "?"}",
                actor, ev.OccurredUtc, false),

            AuditEventType.SubStepNoteAdded => new AuditTimelineItem(
                "note", "Sub-step note added", actor, ev.OccurredUtc, false),

            AuditEventType.SubStepDeleted => new AuditTimelineItem(
                "x",
                $"Sub-step deleted: “{ReadPayloadField(ev.PayloadJson, "name") ?? "?"}”",
                actor, ev.OccurredUtc, false),

            AuditEventType.AttachmentUploaded => new AuditTimelineItem(
                "paperclip",
                $"Attachment uploaded: “{ReadPayloadField(ev.PayloadJson, "originalFileName") ?? "?"}”",
                actor, ev.OccurredUtc, false),

            AuditEventType.AttachmentDeleted => new AuditTimelineItem(
                "x",
                $"Attachment removed: “{ReadPayloadField(ev.PayloadJson, "originalFileName") ?? "?"}”",
                actor, ev.OccurredUtc, false),

            _ => new AuditTimelineItem("circle", ev.EventType.ToString(), actor, ev.OccurredUtc, false),
        };
    }

    private static AuditTimelineItem HumanizeTokenProbe(WorkflowStepEvent ev, string actor)
    {
        var success = ReadPayloadField(ev.PayloadJson, "success") == "true"
            || ReadPayloadField(ev.PayloadJson, "Success") == "True";
        var env = ReadPayloadField(ev.PayloadJson, "env") ?? ReadPayloadField(ev.PayloadJson, "Environment") ?? "";
        return new AuditTimelineItem(
            success ? "check" : "alert",
            $"Token probe {(success ? "succeeded" : "failed")}{(string.IsNullOrEmpty(env) ? "" : $" ({env})")}",
            "System", ev.OccurredUtc, false);
    }

    private static string? ReadPayloadField(string? json, string field)
    {
        if (string.IsNullOrWhiteSpace(json)) return null;
        try
        {
            using var doc = JsonDocument.Parse(json);
            if (doc.RootElement.TryGetProperty(field, out var v))
                return v.ValueKind switch
                {
                    JsonValueKind.True => "true",
                    JsonValueKind.False => "false",
                    JsonValueKind.Null => null,
                    _ => v.ToString(),
                };
        }
        catch { /* malformed payload → return null */ }
        return null;
    }
}
