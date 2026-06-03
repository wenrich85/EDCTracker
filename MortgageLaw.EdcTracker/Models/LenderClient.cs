namespace MortgageLaw.EdcTracker.Models;

public class LenderClient
{
    private readonly List<LenderContact> _contacts = new();

    public Guid Id { get; private set; } = Guid.NewGuid();
    public string Name { get; private set; } = "";
    public string Slug { get; private set; } = "";
    public LenderStatus Status { get; private set; } = LenderStatus.Prospect;
    public string? Notes { get; private set; }
    public DateTime CreatedUtc { get; private set; } = DateTime.UtcNow;

    public IReadOnlyList<LenderContact> Contacts => _contacts;

    private LenderClient() { }

    public static LenderClient Create(string name, string slug)
    {
        if (string.IsNullOrWhiteSpace(name)) throw new WorkflowException("Lender name is required.");
        if (string.IsNullOrWhiteSpace(slug)) throw new WorkflowException("Slug is required.");
        return new LenderClient { Name = name.Trim(), Slug = slug.Trim().ToLowerInvariant() };
    }

    public LenderContact AddContact(string fullName, string email, ContactRole role, bool isPrimary)
    {
        if (isPrimary) foreach (var c in _contacts) c.SetPrimary(false);
        var contact = LenderContact.Create(Id, fullName, email, role, isPrimary);
        _contacts.Add(contact);
        return contact;
    }

    public void BeginOnboarding() { if (Status == LenderStatus.Prospect) Status = LenderStatus.InOnboarding; }
    public void MarkLiveUat() => Status = LenderStatus.LiveUAT;
    public void MarkLiveProd() => Status = LenderStatus.LiveProd;

    public void Rename(string newName)
    {
        if (string.IsNullOrWhiteSpace(newName)) throw new WorkflowException("Lender name is required.");
        var trimmed = newName.Trim();
        if (trimmed.Length > 200) throw new WorkflowException("Lender name too long (max 200 chars).");
        Name = trimmed;
    }

    public void ChangeSlug(string newSlug)
    {
        if (string.IsNullOrWhiteSpace(newSlug)) throw new WorkflowException("Slug is required.");
        var normalized = newSlug.Trim().ToLowerInvariant();
        if (normalized.Length > 80) throw new WorkflowException("Slug too long (max 80 chars).");
        if (!System.Text.RegularExpressions.Regex.IsMatch(normalized, "^[a-z0-9_-]+$"))
            throw new WorkflowException("Slug may only contain lowercase letters, digits, hyphen, and underscore.");
        Slug = normalized;
    }

    public void SetStatus(LenderStatus status) => Status = status;

    public void EditNotes(string? notes)
    {
        var trimmed = notes?.Trim();
        if (trimmed is { Length: > 2000 }) throw new WorkflowException("Notes too long (max 2000 chars).");
        Notes = string.IsNullOrEmpty(trimmed) ? null : trimmed;
    }

    public void RemoveContact(Guid contactId)
    {
        var c = _contacts.FirstOrDefault(x => x.Id == contactId)
            ?? throw new WorkflowException("Contact not found.");
        _contacts.Remove(c);
    }

    public void PromoteContactToPrimary(Guid contactId)
    {
        var c = _contacts.FirstOrDefault(x => x.Id == contactId)
            ?? throw new WorkflowException("Contact not found.");
        foreach (var other in _contacts.Where(x => x.Id != contactId))
            other.SetPrimary(false);
        c.SetPrimary(true);
    }

    public void RenameContact(Guid contactId, string newName)
    {
        var c = _contacts.FirstOrDefault(x => x.Id == contactId)
            ?? throw new WorkflowException("Contact not found.");
        c.Rename(newName);
    }

    public void ChangeContactEmail(Guid contactId, string newEmail)
    {
        var c = _contacts.FirstOrDefault(x => x.Id == contactId)
            ?? throw new WorkflowException("Contact not found.");
        c.ChangeEmail(newEmail);
    }

    public void ChangeContactRole(Guid contactId, ContactRole newRole)
    {
        var c = _contacts.FirstOrDefault(x => x.Id == contactId)
            ?? throw new WorkflowException("Contact not found.");
        c.ChangeRole(newRole);
    }
}
