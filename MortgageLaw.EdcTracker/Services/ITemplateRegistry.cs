namespace MortgageLaw.EdcTracker.Services;

public interface ITemplateRegistry
{
    IReadOnlyList<TemplateDescriptor> All();
    TemplateDescriptor? Get(string key);
}
