namespace ComplaintClassifier.Services;

public sealed class ComplaintAnalysisException : Exception
{
    public ComplaintAnalysisException() : base("The complaint could not be classified.")
    {
    }
}
