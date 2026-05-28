namespace MortgageLaw.EdcTracker.Services;

public interface ITemplateRenderer
{
    string Render(string template, object context);
}
