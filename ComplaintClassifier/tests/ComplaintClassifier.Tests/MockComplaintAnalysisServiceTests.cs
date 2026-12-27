using ComplaintClassifier.Services;
using Xunit;

namespace ComplaintClassifier.Tests;

public sealed class MockComplaintAnalysisServiceTests
{
    [Theory]
    [InlineData("I want a REFUND", "request refund", "billing", "medium")]
    [InlineData("URGENT delivery issue", "report delivery problem", "shipping", "high")]
    [InlineData("I can't sign in", "report sign-in problem", "technical_support", "medium")]
    [InlineData("I have a complaint", "report a problem", "customer_service", "medium")]
    public async Task Classifies_complaints_using_predictable_rules(
        string complaint, string intent, string department, string urgency)
    {
        var service = new MockComplaintAnalysisService();

        var result = await service.AnalyzeAsync(complaint, CancellationToken.None);

        Assert.Equal(intent, result.Intent);
        Assert.Equal(department, result.Department);
        Assert.Equal(urgency, result.Urgency);
    }
}
