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
