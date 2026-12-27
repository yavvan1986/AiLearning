using System.ComponentModel.DataAnnotations;

namespace ComplaintClassifier.Models;

public sealed class AnalyzeComplaintRequest
{
    [Required(ErrorMessage = "Enter a complaint.")]
    [StringLength(4000, ErrorMessage = "The complaint must be 4,000 characters or fewer.")]
    public string Complaint { get; init; } = string.Empty;
}
