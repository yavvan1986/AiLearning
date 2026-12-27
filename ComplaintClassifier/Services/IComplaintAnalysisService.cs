using ComplaintClassifier.Models;

namespace ComplaintClassifier.Services;

public interface IComplaintAnalysisService
{
    Task<ComplaintAnalysis> AnalyzeAsync(string complaint, CancellationToken cancellationToken);
}
