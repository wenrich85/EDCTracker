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
        if (env == EnvironmentType.UAT) lender.BeginOnboarding();
        _db.Runs.Add(run);
        await _db.SaveChangesAsync();
        return run;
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

        run.AdvanceStep(stepId, status, ActorType.User, note, blockerReason);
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

    public async Task AddSystemEventAsync(Guid stepId, string eventType, string payloadJson)
    {
        var run = await RunForStepAsync(stepId);
        run.AppendStepSystemEvent(stepId, eventType, payloadJson);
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
        await AddSystemEventAsync(stepId, "SubStepAdded", payload);
        await _db.SaveChangesAsync();
        return sub;
    }

    public async Task RenameSubStepAsync(Guid subStepId, string newName)
    {
        var sub = await _db.SubSteps.FindAsync(subStepId) ?? throw new WorkflowException("Sub-step not found.");
        var oldName = sub.DisplayName;
        sub.Rename(newName);
        var payload = System.Text.Json.JsonSerializer.Serialize(new { subStepId = sub.Id, from = oldName, to = sub.DisplayName });
        await AddSystemEventAsync(sub.WorkflowStepId, "SubStepRenamed", payload);
        await _db.SaveChangesAsync();
    }

    public async Task ReassignSubStepAsync(Guid subStepId, OwnerRole owner)
    {
        var sub = await _db.SubSteps.FindAsync(subStepId) ?? throw new WorkflowException("Sub-step not found.");
        sub.Reassign(owner);
        var payload = System.Text.Json.JsonSerializer.Serialize(new { subStepId = sub.Id, name = sub.DisplayName, to = owner.ToString() });
        await AddSystemEventAsync(sub.WorkflowStepId, "SubStepOwnerChanged", payload);
        await _db.SaveChangesAsync();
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
        await AddSystemEventAsync(sub.WorkflowStepId, "SubStepStatusChanged", payload);
        await _db.SaveChangesAsync();
    }

    public async Task AppendSubStepNoteAsync(Guid subStepId, string note)
    {
        var sub = await _db.SubSteps.FindAsync(subStepId) ?? throw new WorkflowException("Sub-step not found.");
        sub.AppendNote(note);
        var len = note?.Trim().Length ?? 0;
        if (len == 0) return;   // domain ignores empty notes; mirror that here so audit isn't spammed
        var payload = System.Text.Json.JsonSerializer.Serialize(new { subStepId = sub.Id, name = sub.DisplayName, length = len });
        await AddSystemEventAsync(sub.WorkflowStepId, "SubStepNoteAdded", payload);
        await _db.SaveChangesAsync();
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
        await AddSystemEventAsync(parentStepId, "SubStepDeleted", payload);
        await _db.SaveChangesAsync();
    }

    private static string? Truncate(string? s, int maxLen)
        => s is null ? null : (s.Length > maxLen ? s[..maxLen] : s);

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
}
