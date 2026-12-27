using ComplaintClassifier.Models;
using ComplaintClassifier.Services;
using Microsoft.AspNetCore.Mvc;

namespace ComplaintClassifier.Controllers;

[ApiController]
[Route("api/complaints")]
public sealed class ComplaintsController(IComplaintAnalysisService analysisService) : ControllerBase
{
    [HttpPost("analyze")]
    [ProducesResponseType<ComplaintAnalysis>(StatusCodes.Status200OK)]
    [ProducesResponseType<ValidationProblemDetails>(StatusCodes.Status400BadRequest)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status502BadGateway)]
    public async Task<ActionResult<ComplaintAnalysis>> Analyze(
        [FromBody] AnalyzeComplaintRequest request,
        CancellationToken cancellationToken)
    {
        try
        {
            var analysis = await analysisService.AnalyzeAsync(request.Complaint.Trim(), cancellationToken);
            return Ok(analysis);
        }
        catch (ComplaintAnalysisException)
        {
            return Problem(
                statusCode: StatusCodes.Status502BadGateway,
                title: "Complaint analysis is unavailable.");
        }
    }
}
