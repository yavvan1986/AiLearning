using System.ComponentModel.DataAnnotations;
using ComplaintClassifier.Models;
using Xunit;

namespace ComplaintClassifier.Tests;

public sealed class AnalyzeComplaintRequestTests
{
    [Theory]
    [InlineData("", false)]
    [InlineData("   ", false)]
    [InlineData("My parcel has not arrived.", true)]
    public void Complaint_must_contain_text(string complaint, bool expectedValidity)
    {
        var request = new AnalyzeComplaintRequest { Complaint = complaint };

        Assert.Equal(expectedValidity, IsValid(request));
    }

    [Theory]
    [InlineData(4000, true)]
    [InlineData(4001, false)]
    public void Complaint_has_a_length_limit(int length, bool expectedValidity)
    {
        var request = new AnalyzeComplaintRequest { Complaint = new string('a', length) };

        Assert.Equal(expectedValidity, IsValid(request));
    }

    private static bool IsValid(AnalyzeComplaintRequest request)
    {
        return Validator.TryValidateObject(request, new ValidationContext(request), null,
            validateAllProperties: true);
    }
}
