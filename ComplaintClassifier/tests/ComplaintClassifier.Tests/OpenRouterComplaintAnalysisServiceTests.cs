using System.Net;
using System.Text;
using System.Text.Json;
using ComplaintClassifier.Models;
using ComplaintClassifier.Services;
using Microsoft.Extensions.Logging.Abstractions;
using Polly;
using Xunit;

namespace ComplaintClassifier.Tests;

public sealed class OpenRouterComplaintAnalysisServiceTests : IDisposable
{
    private const string Model = "openrouter/free";
    private const string Complaint = "I was charged twice.";
    private const string ValidAnalysis = """{"intent":"dispute charge","department":"billing","urgency":"medium"}""";

    private readonly FakeModelHandler model = new();
    private readonly HttpClient httpClient;

    public OpenRouterComplaintAnalysisServiceTests()
    {
        httpClient = new HttpClient(model) { BaseAddress = new Uri("https://openrouter.ai/api/v1/") };
    }

    [Fact]
    public async Task Sends_strict_schema_and_returns_the_classification()
    {
        model.Respond = async (request, cancellationToken) =>
        {
            Assert.Equal(HttpMethod.Post, request.Method);
            Assert.Equal(new Uri("https://openrouter.ai/api/v1/chat/completions"), request.RequestUri);
            using var body = JsonDocument.Parse(await request.Content!.ReadAsStringAsync(cancellationToken));
            Assert.Equal(Model, body.RootElement.GetProperty("model").GetString());
            Assert.True(body.RootElement.GetProperty("provider").GetProperty("require_parameters").GetBoolean());
            Assert.False(body.RootElement.TryGetProperty("models", out _));

            var messages = body.RootElement.GetProperty("messages");
            Assert.Equal("system", messages[0].GetProperty("role").GetString());
            Assert.Contains("Classify the customer", messages[0].GetProperty("content").GetRawText());
            Assert.Equal("user", messages[1].GetProperty("role").GetString());
            Assert.Contains(Complaint, messages[1].GetProperty("content").GetRawText());

            var format = body.RootElement.GetProperty("response_format");
            Assert.Equal("json_schema", format.GetProperty("type").GetString());
            var definition = format.GetProperty("json_schema");
            Assert.True(definition.GetProperty("strict").GetBoolean());
            var schema = definition.GetProperty("schema");
            Assert.False(schema.GetProperty("additionalProperties").GetBoolean());
            Assert.Equal(["intent", "department", "urgency"], ReadStrings(schema.GetProperty("required")));
            var properties = schema.GetProperty("properties");
            Assert.Equal(["billing", "shipping", "technical_support", "customer_service"],
                ReadStrings(properties.GetProperty("department").GetProperty("enum")));
            Assert.Equal(["low", "medium", "high"],
                ReadStrings(properties.GetProperty("urgency").GetProperty("enum")));

            return Completion(ValidAnalysis);
        };

        var result = await CreateService().AnalyzeAsync(Complaint, CancellationToken.None);

        Assert.Equal(new ComplaintAnalysis("dispute charge", "billing", "medium"), result);
    }

    [Theory]
    [InlineData("""{"intent":" ","department":"billing","urgency":"medium"}""")]
    [InlineData("""{"intent":"dispute charge","department":"sales","urgency":"medium"}""")]
    [InlineData("""{"intent":"dispute charge","department":"billing","urgency":"urgent"}""")]
    [InlineData("""{"intent":"dispute charge","department":"billing"}""")]
    [InlineData("""{"intent":"dispute charge","department":"billing","urgency":"medium","extra":true}""")]
    [InlineData("{")]
    public async Task Rejects_invalid_model_output(string content)
    {
        model.Respond = (_, _) => Task.FromResult(Completion(content));

        await Assert.ThrowsAsync<ComplaintAnalysisException>(
            () => CreateService().AnalyzeAsync(Complaint, CancellationToken.None));
    }

    [Theory]
    [InlineData("stop", "I cannot classify this.", null)]
    [InlineData("length", null, ValidAnalysis)]
    [InlineData("content_filter", null, null)]
    [InlineData("stop", null, null)]
    public async Task Rejects_unusable_completions(string finishReason, string? refusal, string? content)
    {
        model.Respond = (_, _) => Task.FromResult(Completion(content, finishReason, refusal));

        await Assert.ThrowsAsync<ComplaintAnalysisException>(
            () => CreateService().AnalyzeAsync(Complaint, CancellationToken.None));
    }

    [Theory]
    [InlineData(HttpStatusCode.Unauthorized)]
    [InlineData(HttpStatusCode.Forbidden)]
    [InlineData(HttpStatusCode.TooManyRequests)]
    [InlineData(HttpStatusCode.BadGateway)]
    [InlineData(HttpStatusCode.ServiceUnavailable)]
    public async Task Api_errors_return_a_safe_exception(HttpStatusCode status)
    {
        model.Respond = (_, _) => Task.FromResult(JsonResponse(status, """
            {"error":{"message":"private provider error details","type":"api_error","code":"api_error"}}
            """));

        var error = await Assert.ThrowsAsync<ComplaintAnalysisException>(
            () => CreateService().AnalyzeAsync(Complaint, CancellationToken.None));

        Assert.Equal("The complaint could not be classified.", error.Message);
        Assert.Null(error.InnerException);
    }

    [Theory]
    [InlineData("""{"error":{"code":502,"message":"private provider error details"}}""")]
    [InlineData("""{"choices":[{"finish_reason":"stop","error":{"code":502},"message":{"content":"partial output"}}]}""")]
    [InlineData("""{"choices":[]}""")]
    [InlineData("{")]
    public async Task Rejects_error_bodies_and_malformed_envelopes_on_http_200(string body)
    {
        model.Respond = (_, _) => Task.FromResult(JsonResponse(HttpStatusCode.OK, body));

        await Assert.ThrowsAsync<ComplaintAnalysisException>(
            () => CreateService().AnalyzeAsync(Complaint, CancellationToken.None));
    }

    [Fact]
    public async Task Connection_failure_returns_a_safe_exception()
    {
        model.Respond = (_, _) => throw new HttpRequestException("private connection details");

        var error = await Assert.ThrowsAsync<ComplaintAnalysisException>(
            () => CreateService().AnalyzeAsync(Complaint, CancellationToken.None));

        Assert.Null(error.InnerException);
    }

    [Fact]
    public async Task Http_timeout_returns_a_safe_exception()
    {
        httpClient.Timeout = TimeSpan.FromMilliseconds(200);
        model.Respond = async (_, cancellationToken) =>
        {
            await Task.Delay(Timeout.InfiniteTimeSpan, cancellationToken);
            return Completion(ValidAnalysis);
        };

        await Assert.ThrowsAsync<ComplaintAnalysisException>(
            () => CreateService().AnalyzeAsync(Complaint, CancellationToken.None));
    }

    [Fact]
    public async Task Caller_cancellation_stops_the_model_request()
    {
        var requestStarted = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        model.Respond = async (_, cancellationToken) =>
        {
            requestStarted.SetResult();
            await Task.Delay(Timeout.InfiniteTimeSpan, cancellationToken);
            return Completion(ValidAnalysis);
        };

        using var cancellation = new CancellationTokenSource();
        var analysis = CreateService().AnalyzeAsync(Complaint, cancellation.Token);
        await requestStarted.Task.WaitAsync(TimeSpan.FromSeconds(5));
        cancellation.Cancel();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => analysis);
    }

    private OpenRouterComplaintAnalysisService CreateService() =>
        new(httpClient, Model, ResiliencePipeline<HttpResponseMessage>.Empty,
            NullLogger<OpenRouterComplaintAnalysisService>.Instance);

    private static HttpResponseMessage Completion(string? content, string finishReason = "stop", string? refusal = null)
    {
        var response = new
        {
            id = "chatcmpl-test",
            @object = "chat.completion",
            created = 0,
            model = Model,
            choices = new[]
            {
                new { index = 0, finish_reason = finishReason, message = new { role = "assistant", content, refusal } }
            }
        };
        return JsonResponse(HttpStatusCode.OK, JsonSerializer.Serialize(response));
    }

    private static HttpResponseMessage JsonResponse(HttpStatusCode status, string json)
    {
        return new HttpResponseMessage(status) { Content = new StringContent(json, Encoding.UTF8, "application/json") };
    }

    private static IEnumerable<string?> ReadStrings(JsonElement array)
    {
        return array.EnumerateArray().Select(item => item.GetString());
    }

    public void Dispose() => httpClient.Dispose();

    private sealed class FakeModelHandler : HttpMessageHandler
    {
        public Func<HttpRequestMessage, CancellationToken, Task<HttpResponseMessage>> Respond { get; set; } =
            (_, _) => throw new InvalidOperationException("Set a fake model response before sending a request.");

        protected override Task<HttpResponseMessage> SendAsync(
            HttpRequestMessage request, CancellationToken cancellationToken)
        {
            return Respond(request, cancellationToken);
        }
    }
}
