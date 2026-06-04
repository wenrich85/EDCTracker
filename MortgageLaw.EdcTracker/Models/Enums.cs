namespace MortgageLaw.EdcTracker.Models;

public enum EnvironmentType { UAT = 1, Production = 2 }
public enum LenderStatus { Prospect = 1, InOnboarding = 2, LiveUAT = 3, LiveProd = 4, Paused = 5, Cancelled = 6 }
public enum RunStatus { NotStarted = 1, InProgress = 2, Blocked = 3, Completed = 4, Cancelled = 5 }
public enum StepStatus { NotStarted = 1, Waiting = 2, InProgress = 3, Blocked = 4, Completed = 5, Skipped = 6 }
public enum OwnerRole { MortgageLaw = 1, LenderAdmin = 2, ICEEncompass = 3, MLInternal = 4 }
public enum ContactRole { EncompassAdmin = 1, ProjectLead = 2, TechContact = 3, Executive = 4 }
public enum ActorType { User = 1, System = 2 }

public enum AuditEventType
{
    StatusChanged = 1,
    OwnerChanged = 2,
    NoteAdded = 3,
    TokenProbe = 4,

    SubStepAdded = 10,
    SubStepRenamed = 11,
    SubStepOwnerChanged = 12,
    SubStepStatusChanged = 13,
    SubStepNoteAdded = 14,
    SubStepDeleted = 15,
    SubStepReordered = 16,
    SubStepSyncedToTemplate = 17,

    AttachmentUploaded = 20,
    AttachmentDeleted = 21,

    StepRenamed = 30,
    NotesEdited = 31,
    BlockerReasonEdited = 32,
}
