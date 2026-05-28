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
}
