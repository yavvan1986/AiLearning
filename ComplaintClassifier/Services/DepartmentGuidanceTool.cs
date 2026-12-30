using System.Text.Json;

namespace ComplaintClassifier.Services;

public static class DepartmentGuidanceTool
{
    internal const string Name = "lookup_department_guidance";
    internal const string Description = "Look up the handling guidance for a complaint department.";

    private static readonly Dictionary<string, string> Guidance = new(StringComparer.Ordinal)
    {
        ["billing"] = "Review the invoice and payment history, and check refund eligibility.",
        ["shipping"] = "Check the shipment tracking and confirm the delivery status.",
        ["technical_support"] = "Collect the error details and check for a known technical issue.",
        ["customer_service"] = "Review the customer's history and identify the next support step."
    };

    internal static JsonElement DepartmentSchema { get; } =
        JsonSerializer.SerializeToElement(new { type = "string", @enum = Guidance.Keys });

    internal static bool Supports(string? department) => department is not null && Guidance.ContainsKey(department);

    public static string Lookup(string department, CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        return Guidance[department];
    }
}
