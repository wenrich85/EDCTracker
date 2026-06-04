using Microsoft.EntityFrameworkCore;
using MortgageLaw.EdcTracker.Data;
using MortgageLaw.EdcTracker.Models;

namespace MortgageLaw.EdcTracker.Services;

public class WorkflowService
{
    private readonly AppDbContext _db;
    public WorkflowService(AppDbContext db) => _db = db;

    public async Task<LenderClient> CreateLenderAsync(string name, string slug, string contactName, string contactEmail, bool startUat)
    {
        slug = slug.Trim().ToLowerInvariant();
        if (await _db.Lenders.AnyAsync(l => l.Slug == slug))
            throw new WorkflowException($"A lender with slug '{slug}' already exists.");
        var lender = LenderClient.Create(name, slug);
        lender.AddContact(contactName, contactEmail, ContactRole.ProjectLead, isPrimary: true);
        _db.Lenders.Add(lender);
        await _db.SaveChangesAsync();
        if (startUat) await StartRunAsync(lender.Id, EnvironmentType.UAT);
        return lender;
    }

    public async Task<OnboardingRun> StartRunAsync(Guid lenderId, EnvironmentType env)
    {
        var lender = await _db.Lenders.FindAsync(lenderId) ?? throw new WorkflowException("Lender not found.");
        if (await _db.Runs.AnyAsync(r => r.LenderClientId == lenderId && r.EnvironmentType == env && r.Status != RunStatus.Cancelled))
            throw new WorkflowException($"An active {env} run already exists.");
        var template = await ActiveTemplateAsync(env);
        var run = OnboardingRun.Create(lenderId, env, template.Id, template.Version, template.StepDefs());
        run.Start();
        lender.BeginOnboarding();
        _db.Runs.Add(run);

        await SeedSubStepsFromTemplatesAsync(run);

        var skippedUat = env == EnvironmentType.Production
            && !await _db.Runs.AnyAsync(r => r.LenderClientId == lenderId && r.EnvironmentType == EnvironmentType.UAT);
        var payload = skippedUat
            ? $"{{\"env\":\"{env}\",\"skippedUat\":true}}"
            : $"{{\"env\":\"{env}\"}}";
        _db.RunEvents.Add(RunEvent.Create(run.Id, ActorType.User, "RunStarted", payload));

        await _db.SaveChangesAsync();
        return run;
    }

    private async Task SeedSubStepsFromTemplatesAsync(OnboardingRun run)
    {
        var templates = await _db.SubStepTemplates
            .Where(t => t.EnvironmentType == run.EnvironmentType)
            .ToListAsync();
        if (templates.Count == 0) return;

        var templateIds = templates.Select(t => t.Id).ToList();
        var items = await _db.SubStepTemplateItems
            .Where(i => templateIds.Contains(i.SubStepTemplateId))
            .OrderBy(i => i.SequenceNumber)
            .ToListAsync();
        var itemsByTemplate = items.GroupBy(i => i.SubStepTemplateId).ToDictionary(g => g.Key, g => g.ToList());

        foreach (var step in run.Steps)
        {
            var template = templates.FirstOrDefault(t => t.TemplateStepKey == step.TemplateStepKey);
            if (template is null) continue;
            if (!itemsByTemplate.TryGetValue(template.Id, out var templateItems)) continue;

            var seq = 0;
            foreach (var item in templateItems)
            {
                seq++;
                var owner = item.OwnerRole ?? step.OwnerRole;
                var sub = WorkflowSubStep.Create(step.Id, item.DisplayName, seq, owner, sourceTemplateItemId: item.Id);
                _db.SubSteps.Add(sub);
            }
        }
    }

    public async Task AdvanceStepAsync(Guid stepId, StepStatus status, string? note, string? blockerReason)
    {
        var run = await RunForStepAsync(stepId);

        if (status == StepStatus.Completed)
        {
            var anyOpenSubStep = await _db.SubSteps
                .Where(s => s.WorkflowStepId == stepId)
                .AnyAsync(s => s.Status != StepStatus.Completed && s.Status != StepStatus.Skipped);
            if (anyOpenSubStep)
                throw new WorkflowException("Complete all sub-steps before completing this step.");
        }

        var statusBefore = run.Status;
        run.AdvanceStep(stepId, status, ActorType.User, note, blockerReason);

        // Auto-progress lender status when a run completes. Upgrades only — never downgrades.
        if (run.Status == RunStatus.Completed)
        {
            var lender = await _db.Lenders.FindAsync(run.LenderClientId);
            if (lender is not null)
            {
                if (run.EnvironmentType == EnvironmentType.UAT
                    && (lender.Status == LenderStatus.Prospect || lender.Status == LenderStatus.InOnboarding))
                {
                    lender.MarkLiveUat();
                }
                else if (run.EnvironmentType == EnvironmentType.Production
                    && lender.Status != LenderStatus.LiveProd)
                {
                    lender.MarkLiveProd();
                }
            }

            // Emit RunCompleted exactly once at the transition boundary.
            if (statusBefore != RunStatus.Completed)
            {
                _db.RunEvents.Add(RunEvent.Create(run.Id, ActorType.User, "RunCompleted",
                    $"{{\"steps\":{run.Steps.Count}}}"));
            }
        }

        await _db.SaveChangesAsync();
    }

    public async Task AddNoteAsync(Guid stepId, string note)
    {
        var run = await RunForStepAsync(stepId);
        run.AppendStepNote(stepId, note, ActorType.User);
        await _db.SaveChangesAsync();
    }

    public async Task ReassignAsync(Guid stepId, OwnerRole owner)
    {
        var run = await RunForStepAsync(stepId);
        run.ReassignStep(stepId, owner, ActorType.User);
        await _db.SaveChangesAsync();
    }

    public async Task RenameStepAsync(Guid stepId, string newDisplayName)
    {
        var run = await RunForStepAsync(stepId);
        run.RenameStep(stepId, newDisplayName, ActorType.User);
        await _db.SaveChangesAsync();
    }

    public async Task SetStepNotesAsync(Guid stepId, string? notes)
    {
        var run = await RunForStepAsync(stepId);
        run.SetStepNotes(stepId, notes, ActorType.User);
        await _db.SaveChangesAsync();
    }

    public async Task EditStepBlockerReasonAsync(Guid stepId, string reason)
    {
        var run = await RunForStepAsync(stepId);
        run.EditStepBlockerReason(stepId, reason, ActorType.User);
        await _db.SaveChangesAsync();
    }

    public async Task AddSystemEventAsync(Guid stepId, AuditEventType eventType, string payloadJson)
    {
        var step = await _db.Steps.FindAsync(stepId) ?? throw new WorkflowException("Step not found.");
        step.AppendSystemEvent(eventType, payloadJson);
        await _db.SaveChangesAsync();
    }

    public async Task<WorkflowSubStep> AddSubStepAsync(Guid stepId, string displayName, OwnerRole? ownerRole = null)
    {
        var step = await _db.Steps.FindAsync(stepId) ?? throw new WorkflowException("Step not found.");
        var owner = ownerRole ?? step.OwnerRole;
        var maxSeq = await _db.SubSteps
            .Where(s => s.WorkflowStepId == stepId)
            .Select(s => (int?)s.SequenceNumber)
            .MaxAsync() ?? 0;
        var sub = WorkflowSubStep.Create(stepId, displayName, maxSeq + 1, owner);
        _db.SubSteps.Add(sub);

        var payload = System.Text.Json.JsonSerializer.Serialize(new { subStepId = sub.Id, name = sub.DisplayName });
        await AddSystemEventAsync(stepId, AuditEventType.SubStepAdded, payload);
        return sub;
    }

    public async Task RenameSubStepAsync(Guid subStepId, string newName)
    {
        var sub = await _db.SubSteps.FindAsync(subStepId) ?? throw new WorkflowException("Sub-step not found.");
        var oldName = sub.DisplayName;
        sub.Rename(newName);
        var payload = System.Text.Json.JsonSerializer.Serialize(new { subStepId = sub.Id, from = oldName, to = sub.DisplayName });
        await AddSystemEventAsync(sub.WorkflowStepId, AuditEventType.SubStepRenamed, payload);
    }

    public async Task ReassignSubStepAsync(Guid subStepId, OwnerRole owner)
    {
        var sub = await _db.SubSteps.FindAsync(subStepId) ?? throw new WorkflowException("Sub-step not found.");
        sub.Reassign(owner);
        var payload = System.Text.Json.JsonSerializer.Serialize(new { subStepId = sub.Id, name = sub.DisplayName, to = owner.ToString() });
        await AddSystemEventAsync(sub.WorkflowStepId, AuditEventType.SubStepOwnerChanged, payload);
    }

    public async Task AdvanceSubStepAsync(Guid subStepId, StepStatus status, string? note, string? blockerReason)
    {
        var sub = await _db.SubSteps.FindAsync(subStepId) ?? throw new WorkflowException("Sub-step not found.");
        var from = sub.Status;
        sub.TransitionTo(status, note, blockerReason);
        var payload = System.Text.Json.JsonSerializer.Serialize(new
        {
            subStepId = sub.Id,
            name = sub.DisplayName,
            from = from.ToString(),
            to = status.ToString(),
            note = Truncate(note, 500),
            blocker = Truncate(blockerReason, 500),
        });
        await AddSystemEventAsync(sub.WorkflowStepId, AuditEventType.SubStepStatusChanged, payload);
    }

    public async Task AppendSubStepNoteAsync(Guid subStepId, string note)
    {
        var sub = await _db.SubSteps.FindAsync(subStepId) ?? throw new WorkflowException("Sub-step not found.");
        if (string.IsNullOrWhiteSpace(note)) return;
        sub.AppendNote(note);
        var len = note.Trim().Length;
        var payload = System.Text.Json.JsonSerializer.Serialize(new { subStepId = sub.Id, name = sub.DisplayName, length = len });
        await AddSystemEventAsync(sub.WorkflowStepId, AuditEventType.SubStepNoteAdded, payload);
    }

    public async Task SyncSubStepToTemplateAsync(Guid subStepId)
    {
        var sub = await _db.SubSteps.FindAsync(subStepId) ?? throw new WorkflowException("Sub-step not found.");
        var step = await _db.Steps.FindAsync(sub.WorkflowStepId) ?? throw new WorkflowException("Step not found.");
        var run = await _db.Runs.FindAsync(step.OnboardingRunId) ?? throw new WorkflowException("Run not found.");

        if (sub.SourceTemplateItemId is { } sourceId)
        {
            var item = await _db.SubStepTemplateItems.FindAsync(sourceId);
            if (item is null)
            {
                // Source item was deleted from the template since this run was seeded. Re-create.
                var newItem = await CreateTemplateItemForAsync(step.TemplateStepKey, run.EnvironmentType, sub.DisplayName, sub.OwnerRole);
                sub.LinkToTemplateItem(newItem.Id);
                var payload = System.Text.Json.JsonSerializer.Serialize(new { subStepId = sub.Id, itemId = newItem.Id, action = "recreated" });
                await AddSystemEventAsync(step.Id, AuditEventType.SubStepSyncedToTemplate, payload);
            }
            else
            {
                var nameChanged = item.DisplayName != sub.DisplayName;
                var ownerChanged = item.OwnerRole != sub.OwnerRole;
                if (!nameChanged && !ownerChanged) return; // no-op
                if (nameChanged) item.Rename(sub.DisplayName);
                if (ownerChanged) item.Reassign(sub.OwnerRole);
                var template = await _db.SubStepTemplates.FindAsync(item.SubStepTemplateId);
                template?.TouchUpdated();
                var payload = System.Text.Json.JsonSerializer.Serialize(new { subStepId = sub.Id, itemId = item.Id, action = "updated" });
                await AddSystemEventAsync(step.Id, AuditEventType.SubStepSyncedToTemplate, payload);
            }
        }
        else
        {
            var newItem = await CreateTemplateItemForAsync(step.TemplateStepKey, run.EnvironmentType, sub.DisplayName, sub.OwnerRole);
            sub.LinkToTemplateItem(newItem.Id);
            var payload = System.Text.Json.JsonSerializer.Serialize(new { subStepId = sub.Id, itemId = newItem.Id, action = "added" });
            await AddSystemEventAsync(step.Id, AuditEventType.SubStepSyncedToTemplate, payload);
        }
    }

    private async Task<SubStepTemplateItem> CreateTemplateItemForAsync(string templateStepKey, EnvironmentType env, string displayName, OwnerRole ownerRole)
    {
        var template = await _db.SubStepTemplates.FirstOrDefaultAsync(t => t.TemplateStepKey == templateStepKey && t.EnvironmentType == env);
        if (template is null)
        {
            template = SubStepTemplate.Create(templateStepKey, env);
            _db.SubStepTemplates.Add(template);
        }
        var maxSeq = await _db.SubStepTemplateItems
            .Where(i => i.SubStepTemplateId == template.Id)
            .Select(i => (int?)i.SequenceNumber)
            .MaxAsync() ?? 0;
        var item = SubStepTemplateItem.Create(template.Id, displayName, maxSeq + 1, ownerRole);
        _db.SubStepTemplateItems.Add(item);
        template.TouchUpdated();
        return item;
    }

    public async Task MoveSubStepAsync(Guid subStepId, int direction)
    {
        if (direction is not (-1 or 1)) throw new WorkflowException("Direction must be -1 or 1.");
        var sub = await _db.SubSteps.FindAsync(subStepId) ?? throw new WorkflowException("Sub-step not found.");
        var siblings = await _db.SubSteps
            .Where(s => s.WorkflowStepId == sub.WorkflowStepId)
            .OrderBy(s => s.SequenceNumber)
            .ToListAsync();
        var idx = siblings.FindIndex(s => s.Id == subStepId);
        var targetIdx = idx + direction;
        if (targetIdx < 0 || targetIdx >= siblings.Count) return; // no-op at the edge
        var neighbor = siblings[targetIdx];
        var subSeq = sub.SequenceNumber;
        var neighborSeq = neighbor.SequenceNumber;
        sub.Reorder(neighborSeq);
        neighbor.Reorder(subSeq);
        var payload = System.Text.Json.JsonSerializer.Serialize(new { subStepId = sub.Id, name = sub.DisplayName, direction });
        await AddSystemEventAsync(sub.WorkflowStepId, AuditEventType.SubStepReordered, payload);
    }

    public async Task DeleteSubStepAsync(Guid subStepId)
    {
        var sub = await _db.SubSteps.FindAsync(subStepId) ?? throw new WorkflowException("Sub-step not found.");
        var hasAttachments = await _db.Attachments.AnyAsync(a => a.WorkflowSubStepId == subStepId);
        if (hasAttachments)
            throw new WorkflowException("Cannot delete sub-step: it has attachments. Remove them first.");
        var name = sub.DisplayName;
        var parentStepId = sub.WorkflowStepId;
        _db.SubSteps.Remove(sub);
        var payload = System.Text.Json.JsonSerializer.Serialize(new { subStepId = sub.Id, name });
        await AddSystemEventAsync(parentStepId, AuditEventType.SubStepDeleted, payload);
    }

    public async Task<OnboardingRun> PromoteToProductionAsync(Guid uatRunId)
    {
        var uat = await _db.Runs.Include(r => r.Steps).FirstOrDefaultAsync(r => r.Id == uatRunId)
            ?? throw new WorkflowException("Run not found.");
        if (!uat.CanPromoteToProduction) throw new WorkflowException("UAT run must be Completed first.");
        var lender = await _db.Lenders.FindAsync(uat.LenderClientId) ?? throw new WorkflowException("Lender not found.");
        var template = await ActiveTemplateAsync(EnvironmentType.Production);
        var prod = OnboardingRun.Create(lender.Id, EnvironmentType.Production, template.Id, template.Version, template.StepDefs(), parentRunId: uat.Id);
        prod.Start();
        lender.MarkLiveUat();
        _db.Runs.Add(prod);

        _db.RunEvents.Add(RunEvent.Create(uat.Id, ActorType.User, "RunPromoted",
            $"{{\"prodRunId\":\"{prod.Id}\"}}"));
        _db.RunEvents.Add(RunEvent.Create(prod.Id, ActorType.User, "RunStarted",
            $"{{\"env\":\"Production\",\"parentRunId\":\"{uat.Id}\"}}"));

        await _db.SaveChangesAsync();
        return prod;
    }

    private async Task<WorkflowTemplate> ActiveTemplateAsync(EnvironmentType env) =>
        await _db.Templates.Where(t => t.EnvironmentType == env && t.IsActive)
            .OrderByDescending(t => t.Version).FirstOrDefaultAsync()
        ?? throw new WorkflowException($"No active {env} template.");

    private async Task<OnboardingRun> RunForStepAsync(Guid stepId)
    {
        var step = await _db.Steps.FindAsync(stepId) ?? throw new WorkflowException("Step not found.");
        return await _db.Runs.Include(r => r.Steps).FirstAsync(r => r.Id == step.OnboardingRunId);
    }

    private static string? Truncate(string? s, int maxLen)
        => s is null ? null : (s.Length > maxLen ? s[..maxLen] : s);
}
