namespace MortgageLaw.EdcTracker.Models;

public class WorkflowException : Exception
{
    public WorkflowException(string message) : base(message) { }
}
