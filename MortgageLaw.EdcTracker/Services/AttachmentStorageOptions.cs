namespace MortgageLaw.EdcTracker.Services;

public class AttachmentStorageOptions
{
    public string RootPath { get; set; } = "./data/artifacts";
    public long MaxBytes { get; set; } = 26_214_400;
}
