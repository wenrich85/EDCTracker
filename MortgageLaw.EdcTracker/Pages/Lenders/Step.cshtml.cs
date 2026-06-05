using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Microsoft.EntityFrameworkCore;
using MortgageLaw.EdcTracker.Data;
using MortgageLaw.EdcTracker.Models;
using MortgageLaw.EdcTracker.Services;

namespace MortgageLaw.EdcTracker.Pages.Lenders;

public class StepModel : PageModel
{
    private readonly AppDbContext _db;
    private readonly WorkflowService _wf;
    private readonly EmailService _email;
    private readonly AttachmentService _attachments;

    public StepModel(AppDbContext db, WorkflowService wf, EmailService email, AttachmentService attachments)
    {
        _db = db; _wf = wf; _email = email; _attachments = attachments;
    }

    public LenderClient Lender { get; private set; } = null!;
    public OnboardingRun Run { get; private set; } = null!;
    public WorkflowStep Step { get; private set; } = null!;
    public Guid? PrevStepId { get; private set; }
    public Guid? NextStepId { get; private set; }
    public DateTime? DueDate { get; private set; }
    public bool IsOverdue { get; private set; }
    public IReadOnlyList<WorkflowStepEvent> Events { get; private set; } = Array.Empty<WorkflowStepEvent>();
    public IReadOnlyList<EmailDraft> Drafts { get; private set; } = Array.Empty<EmailDraft>();
    public IReadOnlyList<TemplateDescriptor> Templates { get; private set; } = Array.Empty<TemplateDescriptor>();
    public IReadOnlyList<WorkflowSubStep> SubSteps { get; private set; } = Array.Empty<WorkflowSubStep>();
    public IReadOnlyList<string> SubStepNameSuggestions { get; private set; } = Array.Empty<string>();

    private ILookup<Guid?, Attachment> _attachmentsByOwner = Enumerable.Empty<Attachment>().ToLookup(_ => (Guid?)null);
    public IReadOnlyList<Attachment> AttachmentsFor(Guid? subStepId) => _attachmentsByOwner[subStepId].ToList();

    private IReadOnlyDictionary<Guid, IReadOnlyList<SubStepTemplateItemAttachment>> _templatePhotosBySubStepId
        = new Dictionary<Guid, IReadOnlyList<SubStepTemplateItemAttachment>>();
    public IReadOnlyList<SubStepTemplateItemAttachment> TemplatePhotosFor(Guid subStepId)
        => _templatePhotosBySubStepId.TryGetValue(subStepId, out var list) ? list : Array.Empty<SubStepTemplateItemAttachment>();

    public static string FormatBytes(long bytes)
    {
        if (bytes < 1000) return $"{bytes} B";
        if (bytes < 1_000_000) return $"{bytes / 1000.0:F1} KB";
        return $"{bytes / 1_000_000.0:F1} MB";
    }

    public async Task<IActionResult> OnGetAsync(Guid id, Guid stepId)
    {
        var lender = await _db.Lenders.FindAsync(id);
        if (lender is null) return NotFound();
        Lender = lender;

        var step = await _db.Steps
            .Include(s => s.Events)
            .FirstOrDefaultAsync(s => s.Id == stepId);
        if (step is null) return NotFound();
        Step = step;
        var now = DateTime.UtcNow;
        DueDate = CardModelProjection.DueDateForStep(step, now);
        IsOverdue = CardModelProjection.IsOverdue(step, now);

        var run = await _db.Runs.Include(r => r.Steps).FirstOrDefaultAsync(r => r.Id == step.OnboardingRunId);
        if (run is null || run.LenderClientId != id) return NotFound();
        Run = run;

        var ordered = run.Steps.OrderBy(s => s.SequenceNumber).ToList();
        var idx = ordered.FindIndex(s => s.Id == step.Id);
        PrevStepId = idx > 0 ? ordered[idx - 1].Id : null;
        NextStepId = idx >= 0 && idx < ordered.Count - 1 ? ordered[idx + 1].Id : null;

        Events = step.Events.OrderByDescending(e => e.OccurredUtc).ToList();
        Drafts = await _db.EmailDrafts
            .Where(d => d.WorkflowStepId == stepId)
            .OrderByDescending(d => d.CreatedUtc)
            .ToListAsync();
        Templates = _email.TemplatesForRun(run);

        SubSteps = await _db.SubSteps
            .Where(s => s.WorkflowStepId == stepId)
            .OrderBy(s => s.SequenceNumber)
            .ToListAsync();

        SubStepNameSuggestions = await SubStepNameSuggestionBuilder.BuildAsync(
            _db, stepId, step.TemplateStepKey, run.EnvironmentType, SubSteps.Select(s => s.DisplayName));

        var attachments = await _db.Attachments
            .Where(a => a.WorkflowStepId == stepId)
            .OrderBy(a => a.UploadedUtc)
            .ToListAsync();
        _attachmentsByOwner = attachments.ToLookup(a => a.WorkflowSubStepId);

        // Load template-reference photos for any sub-steps that came from a template
        var sourceItemIds = SubSteps
            .Where(s => s.SourceTemplateItemId is not null)
            .Select(s => s.SourceTemplateItemId!.Value)
            .Distinct()
            .ToList();
        if (sourceItemIds.Count > 0)
        {
            var photos = await _db.SubStepTemplateItemAttachments
                .Where(a => sourceItemIds.Contains(a.SubStepTemplateItemId))
                .OrderBy(a => a.UploadedUtc)
                .ToListAsync();
            var photosByItem = photos
                .GroupBy(a => a.SubStepTemplateItemId)
                .ToDictionary(g => g.Key, g => (IReadOnlyList<SubStepTemplateItemAttachment>)g.ToList());
            _templatePhotosBySubStepId = SubSteps
                .Where(s => s.SourceTemplateItemId is not null && photosByItem.ContainsKey(s.SourceTemplateItemId!.Value))
                .ToDictionary(s => s.Id, s => photosByItem[s.SourceTemplateItemId!.Value]);
        }

        return Page();
    }

    public Task<IActionResult> OnPostAdvanceAsync(Guid id, Guid stepId, StepStatus status, string? note, string? blocker)
        => RunSvc(id, stepId, () => _wf.AdvanceStepAsync(stepId, status, note, blocker));

    public Task<IActionResult> OnPostNoteAsync(Guid id, Guid stepId, string note)
        => RunSvc(id, stepId, () => _wf.AddNoteAsync(stepId, note));

    public Task<IActionResult> OnPostReassignAsync(Guid id, Guid stepId, OwnerRole owner)
        => RunSvc(id, stepId, () => _wf.ReassignAsync(stepId, owner));

    public Task<IActionResult> OnPostRenameStepAsync(Guid id, Guid stepId, string newDisplayName)
        => RunSvc(id, stepId, () => _wf.RenameStepAsync(stepId, newDisplayName));

    public Task<IActionResult> OnPostSetNotesAsync(Guid id, Guid stepId, string? notes)
        => RunSvc(id, stepId, () => _wf.SetStepNotesAsync(stepId, notes));

    public Task<IActionResult> OnPostEditBlockerAsync(Guid id, Guid stepId, string reason)
        => RunSvc(id, stepId, () => _wf.EditStepBlockerReasonAsync(stepId, reason));

    public async Task<IActionResult> OnPostGenerateEmailAsync(Guid id, Guid stepId, Guid runId, string templateKey)
    {
        try
        {
            var draft = await _email.GenerateDraftAsync(runId, stepId, templateKey);
            return RedirectToPage("EmailDraft", new { id = draft.Id, lenderId = id });
        }
        catch (WorkflowException ex)
        {
            TempData["Error"] = ex.Message;
            return RedirectToPage("Step", new { id, stepId });
        }
    }

    public Task<IActionResult> OnPostAddSubStepAsync(Guid id, Guid stepId, string displayName, OwnerRole? ownerRole)
        => RunSvc(id, stepId, () => _wf.AddSubStepAsync(stepId, displayName, ownerRole));

    public Task<IActionResult> OnPostAdvanceSubStepAsync(Guid id, Guid stepId, Guid subStepId, StepStatus status, string? note, string? blocker)
        => RunSvc(id, stepId, () => _wf.AdvanceSubStepAsync(subStepId, status, note, blocker));

    public Task<IActionResult> OnPostNoteSubStepAsync(Guid id, Guid stepId, Guid subStepId, string note)
        => RunSvc(id, stepId, () => _wf.AppendSubStepNoteAsync(subStepId, note));

    public Task<IActionResult> OnPostRenameSubStepAsync(Guid id, Guid stepId, Guid subStepId, string displayName)
        => RunSvc(id, stepId, () => _wf.RenameSubStepAsync(subStepId, displayName));

    public Task<IActionResult> OnPostReassignSubStepAsync(Guid id, Guid stepId, Guid subStepId, OwnerRole owner)
        => RunSvc(id, stepId, () => _wf.ReassignSubStepAsync(subStepId, owner));

    public Task<IActionResult> OnPostDeleteSubStepAsync(Guid id, Guid stepId, Guid subStepId)
        => RunSvc(id, stepId, () => _wf.DeleteSubStepAsync(subStepId));

    public Task<IActionResult> OnPostMoveSubStepAsync(Guid id, Guid stepId, Guid subStepId, int direction)
        => RunSvc(id, stepId, () => _wf.MoveSubStepAsync(subStepId, direction));

    public Task<IActionResult> OnPostSyncSubStepToTemplateAsync(Guid id, Guid stepId, Guid subStepId)
        => RunSvc(id, stepId, () => _wf.SyncSubStepToTemplateAsync(subStepId));

    public Task<IActionResult> OnPostUploadAttachmentAsync(Guid id, Guid stepId, IFormFile file, string? caption, Guid? subStepId)
        => RunSvc(id, stepId, async () => { await _attachments.UploadAsync(stepId, subStepId, file, caption); });

    public Task<IActionResult> OnPostDeleteAttachmentAsync(Guid id, Guid stepId, Guid attachmentId)
        => RunSvc(id, stepId, () => _attachments.DeleteAsync(attachmentId));

    public Task<IActionResult> OnPostEditAttachmentCaptionAsync(Guid id, Guid stepId, Guid attachmentId, string? caption)
        => RunSvc(id, stepId, () => _attachments.EditCaptionAsync(attachmentId, caption));

    private async Task<IActionResult> RunSvc(Guid id, Guid stepId, Func<Task> action)
    {
        try { await action(); }
        catch (WorkflowException ex) { TempData["Error"] = ex.Message; }
        return RedirectToPage("Step", new { id, stepId });
    }
}
