using ComplaintClassifier.Controllers;
using ComplaintClassifier.Models;
using ComplaintClassifier.Services;
using Microsoft.AspNetCore.Mvc;
using Xunit;

namespace ComplaintClassifier.Tests;

public sealed class ComplaintsControllerTests
{
    [Fact]
    public async Task Analyze_returns_the_classification()
    {
        var controller = new ComplaintsController(new MockComplaintAnalysisService());
        var request = new AnalyzeComplaintRequest { Complaint = "I was charged twice." };

        var response = await controller.Analyze(request, CancellationToken.None);

        var ok = Assert.IsType<OkObjectResult>(response.Result);
        var analysis = Assert.IsType<ComplaintAnalysis>(ok.Value);
        Assert.Equal("billing", analysis.Department);
    }

    [Fact]
    public async Task Analyze_returns_a_generic_error_when_classification_fails()
    {
        var controller = new ComplaintsController(new FailingAnalysisService());
        var request = new AnalyzeComplaintRequest { Complaint = "My parcel is late." };

        var response = await controller.Analyze(request, CancellationToken.None);

        var error = Assert.IsType<ObjectResult>(response.Result);
        var problem = Assert.IsType<ProblemDetails>(error.Value);
        Assert.Equal(502, error.StatusCode);
        Assert.Equal("Complaint analysis is unavailable.", problem.Title);
        Assert.Null(problem.Detail);
    }

    private sealed class FailingAnalysisService : IComplaintAnalysisService
    {
        public Task<ComplaintAnalysis> AnalyzeAsync(string complaint, CancellationToken cancellationToken)
        {
            return Task.FromException<ComplaintAnalysis>(new ComplaintAnalysisException());
        }
    }
}
