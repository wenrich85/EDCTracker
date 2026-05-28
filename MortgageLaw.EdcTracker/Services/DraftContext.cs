using MortgageLaw.EdcTracker.Models;

namespace MortgageLaw.EdcTracker.Services;

public enum RecipientStrategy { PrimaryContact = 1, TechContacts = 2, Custom = 3 }

public record TemplateDescriptor(
    string Key,
    string SubjectTemplate,
    string BodyTemplate,
    EnvironmentType? Environment,
    RecipientStrategy RecipientStrategy,
    string Label);

public record DraftLender(string Name, string Slug, string Status);
public record DraftContact(string FullName, string FirstName, string Email, string Role);
public record DraftRun(string Status, DateTime? StartedUtc, int CurrentStepNumber);
public record DraftStep(string Key, string DisplayName, string OwnerRole, string? BlockerReason);

public record DraftContext(
    DraftLender Lender,
    DraftContact Contact,
    string Env,
    DraftRun Run,
    DraftStep? Step,
    DateTime NowUtc,
    string SenderName);
