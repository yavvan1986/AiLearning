using System.Text.Json;
using System.Text.Json.Serialization;
using Microsoft.Extensions.AI;
using Polly;

namespace ComplaintClassifier.Services;

// Translates one framework model turn to the existing OpenRouter Chat Completions protocol.
public sealed class OpenRouterChatClient(
    HttpClient httpClient,
    string model,
    ResiliencePipeline<HttpResponseMessage> httpPipeline,
    ComplaintAgentOptions agentOptions,
    ILogger<OpenRouterComplaintAnalysisService> logger) : IChatClient
{
    private static readonly JsonElement ClassificationSchema = JsonSerializer.SerializeToElement(new
    {
        type = "object",
        properties = new
        {
            intent = new { type = "string" },
            department = DepartmentGuidanceTool.DepartmentSchema,
            urgency = new { type = "string", @enum = new[] { "low", "medium", "high" } }
        },
        required = new[] { "intent", "department", "urgency" },
        additionalProperties = false
    });

    private static readonly JsonElement ToolDefinition = JsonSerializer.SerializeToElement(new
    {
        type = "function",
        function = new
        {
            name = DepartmentGuidanceTool.Name,
            description = DepartmentGuidanceTool.Description,
            parameters = new
            {
                type = "object",
                properties = new { department = DepartmentGuidanceTool.DepartmentSchema },
                required = new[] { "department" },
                additionalProperties = false
            }
        }
    });

    public async Task<ChatResponse> GetResponseAsync(IEnumerable<ChatMessage> messages, ChatOptions? options = null,
        CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var history = messages.ToList();
        var previousCalls = history.SelectMany(message => message.Contents.OfType<FunctionCallContent>()).ToList();
        var canExecuteTool = previousCalls.Count < agentOptions.MaxToolExecutions;
        var request = new
        {
            model,
            messages = history.Select(ToWireMessage).ToArray(),
            tools = new[] { ToolDefinition },
            tool_choice = canExecuteTool ? "auto" : "none",
            response_format = new
            {
                type = "json_schema",
                json_schema = new { name = "complaint_analysis", strict = true, schema = ClassificationSchema }
            },
            provider = new { require_parameters = true }
        };

        using var response = await httpPipeline.ExecuteAsync(
            async token => await httpClient.PostAsJsonAsync("chat/completions", request, token), cancellationToken);
        if (!response.IsSuccessStatusCode)
        {
            logger.LogWarning("OpenRouter request failed with HTTP status {StatusCode}.", (int)response.StatusCode);
            throw new ComplaintAnalysisException();
        }

        var completion = await response.Content.ReadFromJsonAsync<ChatCompletion>(cancellationToken);
        if (completion?.Error is not null ||
            completion?.Choices is not [ChatChoice { Error: null, Message: { } message } choice] ||
            !string.IsNullOrWhiteSpace(message.Refusal))
        {
            logger.LogWarning("OpenRouter did not return a usable completion.");
            throw new ComplaintAnalysisException();
        }

        if (choice.FinishReason == "tool_calls")
        {
            if (!canExecuteTool)
            {
                logger.LogWarning("The complaint analysis tool execution limit was reached.");
                throw new ComplaintAnalysisException();
            }

            if (message is not { Role: "assistant", ToolCalls: [var call] } ||
                call is not { Type: "function", Function: { Name: DepartmentGuidanceTool.Name, Arguments: { } arguments } } ||
                string.IsNullOrWhiteSpace(call.Id) || previousCalls.Any(previous => previous.CallId == call.Id))
            {
                logger.LogWarning("OpenRouter returned an unsupported tool call.");
                throw new ComplaintAnalysisException();
            }

            var department = ReadToolDepartment(arguments);
            var tool = new FunctionCallContent(call.Id, DepartmentGuidanceTool.Name,
                new Dictionary<string, object?> { ["department"] = department });
            return new ChatResponse(new ChatMessage(ChatRole.Assistant, [tool])
            {
                // Replay OpenRouter's original arguments and optional reasoning metadata.
                RawRepresentation = message with
                {
                    Refusal = null,
                    Reasoning = message.ReasoningDetails is { Length: > 0 } ? null : message.Reasoning
                }
            }) { FinishReason = ChatFinishReason.ToolCalls };
        }

        if (choice.FinishReason != "stop" || message.ToolCalls is { Length: > 0 } ||
            string.IsNullOrWhiteSpace(message.Content))
        {
            logger.LogWarning("OpenRouter did not return a complete classification.");
            throw new ComplaintAnalysisException();
        }

        return new ChatResponse(new ChatMessage(ChatRole.Assistant, message.Content)) { FinishReason = ChatFinishReason.Stop };
    }

    private static object ToWireMessage(ChatMessage message)
    {
        if (message.RawRepresentation is WireMessage assistant)
        {
            return assistant;
        }

        if (message.Role == ChatRole.Tool && message.Contents is [FunctionResultContent result])
        {
            var guidance = result.Result switch
            {
                string text => text,
                JsonElement { ValueKind: JsonValueKind.String } json => json.GetString(),
                _ => null
            };
            if (result.Exception is not null || guidance is null)
            {
                throw new ComplaintAnalysisException();
            }

            return new { role = "tool", tool_call_id = result.CallId, content = guidance };
        }

        return new { role = message.Role.Value, content = message.Text };
    }

    public IAsyncEnumerable<ChatResponseUpdate> GetStreamingResponseAsync(IEnumerable<ChatMessage> messages,
        ChatOptions? options = null, CancellationToken cancellationToken = default) => throw new NotSupportedException();

    public object? GetService(Type serviceType, object? serviceKey = null) =>
        serviceKey is null && serviceType.IsInstanceOfType(this) ? this : null;

    public void Dispose() => httpClient.Dispose();

    private string ReadToolDepartment(string arguments)
    {
        using var document = JsonDocument.Parse(arguments);
        if (document.RootElement.ValueKind == JsonValueKind.Object)
        {
            var properties = document.RootElement.EnumerateObject();
            if (properties.MoveNext() && properties.Current.NameEquals("department") &&
                properties.Current.Value.ValueKind == JsonValueKind.String &&
                properties.Current.Value.GetString() is { } department &&
                !properties.MoveNext() && DepartmentGuidanceTool.Supports(department))
            {
                return department;
            }
        }

        logger.LogWarning("OpenRouter returned invalid department guidance arguments.");
        throw new ComplaintAnalysisException();
    }

    private sealed record ChatCompletion(ChatChoice?[]? Choices, JsonElement? Error);

    private sealed record ChatChoice(
        [property: JsonPropertyName("finish_reason")] string? FinishReason, WireMessage? Message, JsonElement? Error);

    private sealed record WireMessage(
        string? Role,
        string? Content,
        [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? Refusal,
        [property: JsonPropertyName("tool_calls"), JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
        ToolCall?[]? ToolCalls,
        [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? Reasoning,
        [property: JsonPropertyName("reasoning_details"), JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
        JsonElement[]? ReasoningDetails);

    private sealed record ToolCall(string? Id, string? Type, ToolFunction? Function);

    private sealed record ToolFunction(string? Name, string? Arguments);
}
