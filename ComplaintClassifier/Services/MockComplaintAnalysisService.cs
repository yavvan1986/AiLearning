using ComplaintClassifier.Models;

namespace ComplaintClassifier.Services;

public sealed class MockComplaintAnalysisService : IComplaintAnalysisService
{
    public Task<ComplaintAnalysis> AnalyzeAsync(string complaint, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();

        // These rules make local examples predictable and easy to test.
        var (intent, department) = complaint.ToLowerInvariant() switch
        {
            var text when text.Contains("refund") => ("request refund", "billing"),
            var text when text.Contains("charged") => ("dispute charge", "billing"),
            var text when text.Contains("delivery") => ("report delivery problem", "shipping"),
            var text when text.Contains("sign in") => ("report sign-in problem", "technical_support"),
            _ => ("report a problem", "customer_service")
        };

        var urgency = complaint.Contains("urgent", StringComparison.OrdinalIgnoreCase)
            ? "high"
            : "medium";

        return Task.FromResult(new ComplaintAnalysis(intent, department, urgency));
    }
}
