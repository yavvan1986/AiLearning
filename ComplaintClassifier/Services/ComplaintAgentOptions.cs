namespace ComplaintClassifier.Services;

public sealed class ComplaintAgentOptions
{
    public const string SectionName = "LLM:Agent";

    public int MaxToolExecutions { get; set; } = 3;
    public TimeSpan ExecutionBudget { get; set; } = TimeSpan.FromSeconds(90);
}
