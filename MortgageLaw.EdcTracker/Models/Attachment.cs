namespace MortgageLaw.EdcTracker.Models;

public class Attachment
{
    public Guid Id { get; private set; } = Guid.NewGuid();
    public Guid WorkflowStepId { get; private set; }
    public Guid? WorkflowSubStepId { get; private set; }
    public string OriginalFileName { get; private set; } = "";
    public string StoredFileName { get; private set; } = "";
    public string ContentType { get; private set; } = "";
    public long SizeBytes { get; private set; }
    public string? Caption { get; private set; }
    public DateTime UploadedUtc { get; private set; } = DateTime.UtcNow;

    private Attachment() { }

    public static Attachment Create(
        Guid id,
        Guid workflowStepId,
        Guid? workflowSubStepId,
        string originalFileName,
        string storedFileName,
        string contentType,
        long sizeBytes,
        string? caption)
    {
        if (string.IsNullOrWhiteSpace(originalFileName)) throw new WorkflowException("File name is required.");
        if (string.IsNullOrWhiteSpace(storedFileName)) throw new WorkflowException("Stored file name is required.");
        if (string.IsNullOrWhiteSpace(contentType)) throw new WorkflowException("Content type is required.");
        if (sizeBytes < 0) throw new WorkflowException("Size must be non-negative.");

        var trimmedCaption = caption?.Trim();
        if (trimmedCaption is { Length: > 500 })
            throw new WorkflowException("Caption too long (max 500 chars).");

        return new Attachment
        {
            Id = id,
            WorkflowStepId = workflowStepId,
            WorkflowSubStepId = workflowSubStepId,
            OriginalFileName = originalFileName.Trim(),
            StoredFileName = storedFileName,
            ContentType = contentType,
            SizeBytes = sizeBytes,
            Caption = string.IsNullOrEmpty(trimmedCaption) ? null : trimmedCaption,
        };
    }

    public void EditCaption(string? caption)
    {
        var trimmed = caption?.Trim();
        if (trimmed is { Length: > 500 })
            throw new WorkflowException("Caption too long (max 500 chars).");
        Caption = string.IsNullOrEmpty(trimmed) ? null : trimmed;
    }
}
