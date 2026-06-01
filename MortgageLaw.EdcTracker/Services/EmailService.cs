using Microsoft.EntityFrameworkCore;
using MortgageLaw.EdcTracker.Data;
using MortgageLaw.EdcTracker.Models;

namespace MortgageLaw.EdcTracker.Services;

public class EmailService
{
    private readonly AppDbContext _db;
    private readonly ITemplateRegistry _templates;
    private readonly ITemplateRenderer _renderer;
    private const string SenderName = "Mortgage Law EDC Team";

    public EmailService(AppDbContext db, ITemplateRegistry templates, ITemplateRenderer renderer)
    {
        _db = db;
        _templates = templates;
        _renderer = renderer;
    }

    public IReadOnlyList<TemplateDescriptor> TemplatesForRun(OnboardingRun run)
        => _templates.All()
            .Where(t => t.Environment is null || t.Environment == run.EnvironmentType)
            .OrderBy(t => t.Label)
            .ToList();

    public async Task<EmailDraft> GenerateDraftAsync(Guid runId, Guid? stepId, string templateKey)
    {
        var run = await _db.Runs.Include(r => r.Steps).FirstOrDefaultAsync(r => r.Id == runId)
            ?? throw new WorkflowException("Run not found.");
        var lender = await _db.Lenders.Include(l => l.Contacts).FirstOrDefaultAsync(l => l.Id == run.LenderClientId)
            ?? throw new WorkflowException("Lender not found.");

        var template = _templates.Get(templateKey)
            ?? throw new WorkflowException($"Unknown template '{templateKey}'.");
        if (template.Environment is not null && template.Environment != run.EnvironmentType)
            throw new WorkflowException($"Template '{templateKey}' is not valid for {run.EnvironmentType}.");

        var step = stepId is null ? null : run.Steps.FirstOrDefault(s => s.Id == stepId);

        var ctx = BuildContext(lender, run, step);
        var subject = _renderer.Render(template.SubjectTemplate, ctx);
        var body = _renderer.Render(template.BodyTemplate, ctx);
        var to = ResolveRecipients(template.RecipientStrategy, lender);

        var draft = EmailDraft.Create(run.Id, step?.Id, templateKey, subject, body, to, ccCsv: "");
        _db.EmailDrafts.Add(draft);
        await _db.SaveChangesAsync();
        return draft;
    }

    public async Task EditAsync(Guid draftId, string subject, string body, string toCsv, string ccCsv)
    {
        var draft = await _db.EmailDrafts.FindAsync(draftId)
            ?? throw new WorkflowException("Draft not found.");
        draft.Edit(subject, body, toCsv, ccCsv);
        await _db.SaveChangesAsync();
    }

    public async Task<string> ApproveAndBuildMailtoAsync(Guid draftId)
    {
        var draft = await _db.EmailDrafts.FindAsync(draftId)
            ?? throw new WorkflowException("Draft not found.");
        draft.Approve();
        await _db.SaveChangesAsync();
        return MailtoBuilder.Build(draft);
    }

    public async Task DismissAsync(Guid draftId)
    {
        var draft = await _db.EmailDrafts.FindAsync(draftId)
            ?? throw new WorkflowException("Draft not found.");
        draft.Dismiss();
        await _db.SaveChangesAsync();
    }

    private DraftContext BuildContext(LenderClient lender, OnboardingRun run, WorkflowStep? step)
    {
        var primary = lender.Contacts.FirstOrDefault(c => c.IsPrimary)
            ?? throw new WorkflowException("Lender has no primary contact; add one before generating an email.");
        var firstName = primary.FullName.Split(' ', 2)[0];
        var current = step ?? run.Steps
            .Where(s => s.Status is not StepStatus.Completed and not StepStatus.Skipped)
            .OrderBy(s => s.SequenceNumber)
            .FirstOrDefault();
        var stepDto = current is null ? null : new DraftStep(
            current.TemplateStepKey, current.DisplayName, current.OwnerRole.ToString(), current.BlockerReason);

        return new DraftContext(
            new DraftLender(lender.Name, lender.Slug, lender.Status.ToString()),
            new DraftContact(primary.FullName, firstName, primary.Email, primary.Role.ToString()),
            run.EnvironmentType.ToString(),
            new DraftRun(run.Status.ToString(), run.StartedUtc, current?.SequenceNumber ?? run.Steps.Count),
            stepDto,
            DateTime.UtcNow,
            SenderName);
    }

    private static string ResolveRecipients(RecipientStrategy strategy, LenderClient lender) => strategy switch
    {
        RecipientStrategy.PrimaryContact =>
            lender.Contacts.FirstOrDefault(c => c.IsPrimary)?.Email
            ?? throw new WorkflowException("Lender has no primary contact; add one before generating an email."),
        RecipientStrategy.TechContacts =>
            string.Join(",", lender.Contacts.Where(c => c.Role == ContactRole.TechContact).Select(c => c.Email))
                is var techCsv && !string.IsNullOrWhiteSpace(techCsv)
                ? techCsv
                : throw new WorkflowException("Lender has no tech contacts."),
        RecipientStrategy.Custom => "",
        _ => throw new WorkflowException($"Unknown recipient strategy '{strategy}'.")
    };
}
