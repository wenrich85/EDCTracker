using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using MortgageLaw.EdcTracker.Data;
using MortgageLaw.EdcTracker.Models;

namespace MortgageLaw.EdcTracker.Services;

public record TemplateSummary(string TemplateStepKey, EnvironmentType EnvironmentType, int ItemCount, Guid? TemplateId);

public class SubStepTemplateService
{
    private readonly AppDbContext _db;
    private readonly AttachmentStorageOptions _storage;

    public SubStepTemplateService(AppDbContext db, IOptions<AttachmentStorageOptions> storage)
    {
        _db = db;
        _storage = storage.Value;
    }

    private static readonly IReadOnlyList<(string Key, EnvironmentType Env)> KnownKeys = BuildKnownKeys();

    private static IReadOnlyList<(string Key, EnvironmentType Env)> BuildKnownKeys()
    {
        var list = new List<(string, EnvironmentType)>();
        foreach (var step in WorkflowTemplates.Uat()) list.Add((step.Key, EnvironmentType.UAT));
        foreach (var step in WorkflowTemplates.Production()) list.Add((step.Key, EnvironmentType.Production));
        return list;
    }

    public async Task<IReadOnlyList<TemplateSummary>> ListSummariesAsync()
    {
        var existing = await _db.SubStepTemplates
            .Select(t => new
            {
                t.Id,
                t.TemplateStepKey,
                t.EnvironmentType,
                Count = _db.SubStepTemplateItems.Count(i => i.SubStepTemplateId == t.Id),
            })
            .ToListAsync();

        var byKey = existing.ToDictionary(e => (e.TemplateStepKey, e.EnvironmentType), e => e);

        var summaries = new List<TemplateSummary>(KnownKeys.Count);
        foreach (var (key, env) in KnownKeys)
        {
            if (byKey.TryGetValue((key, env), out var hit))
                summaries.Add(new TemplateSummary(key, env, hit.Count, hit.Id));
            else
                summaries.Add(new TemplateSummary(key, env, 0, null));
        }
        return summaries;
    }

    public async Task<SubStepTemplate?> GetAsync(string templateStepKey, EnvironmentType env)
    {
        var key = templateStepKey.Trim();
        return await _db.SubStepTemplates
            .FirstOrDefaultAsync(t => t.TemplateStepKey == key && t.EnvironmentType == env);
    }

    public async Task<IReadOnlyList<SubStepTemplateItem>> GetItemsAsync(Guid templateId)
    {
        return await _db.SubStepTemplateItems
            .Where(i => i.SubStepTemplateId == templateId)
            .OrderBy(i => i.SequenceNumber)
            .ToListAsync();
    }

    public async Task<SubStepTemplate> GetOrCreateAsync(string templateStepKey, EnvironmentType env)
    {
        var existing = await GetAsync(templateStepKey, env);
        if (existing is not null) return existing;
        var t = SubStepTemplate.Create(templateStepKey, env);
        _db.SubStepTemplates.Add(t);
        await _db.SaveChangesAsync();
        return t;
    }

    public async Task EditTemplateNotesAsync(Guid templateId, string? notes)
    {
        var t = await _db.SubStepTemplates.FindAsync(templateId) ?? throw new WorkflowException("Template not found.");
        t.EditNotes(notes);
        t.TouchUpdated();
        await _db.SaveChangesAsync();
    }

    public async Task DeleteTemplateAsync(Guid templateId)
    {
        var template = await _db.SubStepTemplates.FindAsync(templateId)
            ?? throw new WorkflowException("Template not found.");

        var itemIds = await _db.SubStepTemplateItems
            .Where(i => i.SubStepTemplateId == templateId)
            .Select(i => i.Id)
            .ToListAsync();

        _db.SubStepTemplates.Remove(template);
        await _db.SaveChangesAsync();

        foreach (var itemId in itemIds)
        {
            var photoDir = Path.Combine(_storage.RootPath, "template-items", itemId.ToString("N"));
            if (Directory.Exists(photoDir))
            {
                try { Directory.Delete(photoDir, recursive: true); }
                catch { /* orphan directory acceptable */ }
            }
        }
    }

    public async Task<SubStepTemplateItem> AddItemAsync(string templateStepKey, EnvironmentType env, string displayName, OwnerRole? ownerRole)
    {
        var template = await GetOrCreateAsync(templateStepKey, env);
        var maxSeq = await _db.SubStepTemplateItems
            .Where(i => i.SubStepTemplateId == template.Id)
            .Select(i => (int?)i.SequenceNumber)
            .MaxAsync() ?? 0;
        var item = SubStepTemplateItem.Create(template.Id, displayName, maxSeq + 1, ownerRole);
        _db.SubStepTemplateItems.Add(item);
        template.TouchUpdated();
        await _db.SaveChangesAsync();
        return item;
    }

    public async Task RenameItemAsync(Guid itemId, string newName)
    {
        var item = await _db.SubStepTemplateItems.FindAsync(itemId) ?? throw new WorkflowException("Item not found.");
        item.Rename(newName);
        var template = await _db.SubStepTemplates.FindAsync(item.SubStepTemplateId);
        template?.TouchUpdated();
        await _db.SaveChangesAsync();
    }

    public async Task ReassignItemAsync(Guid itemId, OwnerRole? ownerRole)
    {
        var item = await _db.SubStepTemplateItems.FindAsync(itemId) ?? throw new WorkflowException("Item not found.");
        item.Reassign(ownerRole);
        var template = await _db.SubStepTemplates.FindAsync(item.SubStepTemplateId);
        template?.TouchUpdated();
        await _db.SaveChangesAsync();
    }

    public async Task EditItemNotesAsync(Guid itemId, string? notes)
    {
        var item = await _db.SubStepTemplateItems.FindAsync(itemId) ?? throw new WorkflowException("Item not found.");
        item.EditNotes(notes);
        var template = await _db.SubStepTemplates.FindAsync(item.SubStepTemplateId);
        template?.TouchUpdated();
        await _db.SaveChangesAsync();
    }

    public async Task MoveItemUpAsync(Guid itemId)
    {
        var item = await _db.SubStepTemplateItems.FindAsync(itemId) ?? throw new WorkflowException("Item not found.");
        var prev = await _db.SubStepTemplateItems
            .Where(i => i.SubStepTemplateId == item.SubStepTemplateId && i.SequenceNumber < item.SequenceNumber)
            .OrderByDescending(i => i.SequenceNumber)
            .FirstOrDefaultAsync();
        if (prev is null) throw new WorkflowException("Already at top.");
        var current = item.SequenceNumber;
        item.SetSequence(prev.SequenceNumber);
        prev.SetSequence(current);
        var template = await _db.SubStepTemplates.FindAsync(item.SubStepTemplateId);
        template?.TouchUpdated();
        await _db.SaveChangesAsync();
    }

    public async Task MoveItemDownAsync(Guid itemId)
    {
        var item = await _db.SubStepTemplateItems.FindAsync(itemId) ?? throw new WorkflowException("Item not found.");
        var next = await _db.SubStepTemplateItems
            .Where(i => i.SubStepTemplateId == item.SubStepTemplateId && i.SequenceNumber > item.SequenceNumber)
            .OrderBy(i => i.SequenceNumber)
            .FirstOrDefaultAsync();
        if (next is null) throw new WorkflowException("Already at bottom.");
        var current = item.SequenceNumber;
        item.SetSequence(next.SequenceNumber);
        next.SetSequence(current);
        var template = await _db.SubStepTemplates.FindAsync(item.SubStepTemplateId);
        template?.TouchUpdated();
        await _db.SaveChangesAsync();
    }

    public async Task DeleteItemAsync(Guid itemId)
    {
        var item = await _db.SubStepTemplateItems.FindAsync(itemId)
            ?? throw new WorkflowException("Item not found.");
        var template = await _db.SubStepTemplates.FindAsync(item.SubStepTemplateId);

        var photoDir = Path.Combine(_storage.RootPath, "template-items", itemId.ToString("N"));

        _db.SubStepTemplateItems.Remove(item);
        template?.TouchUpdated();
        await _db.SaveChangesAsync();

        if (Directory.Exists(photoDir))
        {
            try { Directory.Delete(photoDir, recursive: true); }
            catch { /* orphan directory acceptable */ }
        }
    }
}
