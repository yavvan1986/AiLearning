using System.Text.Json.Serialization;

namespace ComplaintClassifier.Models;

public sealed record ComplaintAnalysis(
    [property: JsonPropertyName("intent")] string Intent,
    [property: JsonPropertyName("department")] string Department,
    [property: JsonPropertyName("urgency")] string Urgency);
