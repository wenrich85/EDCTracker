namespace MortgageLaw.EdcTracker.Models;

public class LenderContact
{
    public Guid Id { get; private set; } = Guid.NewGuid();
    public Guid LenderClientId { get; private set; }
    public string FullName { get; private set; } = "";
    public string Email { get; private set; } = "";
    public ContactRole Role { get; private set; }
    public bool IsPrimary { get; private set; }

    private LenderContact() { }

    internal static LenderContact Create(Guid lenderId, string fullName, string email, ContactRole role, bool isPrimary)
    {
        if (string.IsNullOrWhiteSpace(fullName)) throw new WorkflowException("Contact name is required.");
        if (string.IsNullOrWhiteSpace(email) || !email.Contains('@')) throw new WorkflowException("A valid contact email is required.");
        return new LenderContact
        {
            LenderClientId = lenderId,
            FullName = fullName.Trim(),
            Email = email.Trim().ToLowerInvariant(),
            Role = role,
            IsPrimary = isPrimary
        };
    }

    internal void SetPrimary(bool isPrimary) => IsPrimary = isPrimary;

    public void Rename(string newName)
    {
        if (string.IsNullOrWhiteSpace(newName)) throw new WorkflowException("Contact name is required.");
        FullName = newName.Trim();
    }

    public void ChangeEmail(string newEmail)
    {
        if (string.IsNullOrWhiteSpace(newEmail) || !newEmail.Contains('@'))
            throw new WorkflowException("A valid contact email is required.");
        Email = newEmail.Trim().ToLowerInvariant();
    }

    public void ChangeRole(ContactRole role) => Role = role;
}
