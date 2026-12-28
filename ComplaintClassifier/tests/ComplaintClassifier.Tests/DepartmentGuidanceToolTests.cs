using ComplaintClassifier.Services;
using Xunit;

namespace ComplaintClassifier.Tests;

public sealed class DepartmentGuidanceToolTests
{
    [Theory]
    [InlineData("billing", "Review the invoice and payment history, and check refund eligibility.")]
    [InlineData("shipping", "Check the shipment tracking and confirm the delivery status.")]
    [InlineData("technical_support", "Collect the error details and check for a known technical issue.")]
    [InlineData("customer_service", "Review the customer's history and identify the next support step.")]
    public void Returns_fixed_guidance_for_each_department(string department, string expected)
    {
        Assert.Equal(expected, DepartmentGuidanceTool.Lookup(department));
    }
}
