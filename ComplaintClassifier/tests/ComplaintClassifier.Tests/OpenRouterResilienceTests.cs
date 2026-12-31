using System.Net;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using ComplaintClassifier.Services;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Time.Testing;
using Xunit;

namespace ComplaintClassifier.Tests;

public sealed class OpenRouterResilienceTests
{
    private static readonly TimeSpan TestGuard = TimeSpan.FromSeconds(5);
    private const string ValidClassification = """{"intent":"request refund","department":"billing","urgency":"medium"}""";

    private readonly FakeTimeProvider clock = new();

    [Theory]
    [InlineData(429)]
    [InlineData(500)]
    [InlineData(502)]
    [InlineData(503)]
    [InlineData(504)]
    public async Task Allowed_statuses_retry_successfully(int status)
    {
        string? firstBody = null;
        using var model = new FakeModel(async (attempt, request, token) =>
        {
            var body = await request.Content!.ReadAsStringAsync(token);
            if (attempt == 1)
            {
                firstBody = body;
                return RetryResponse((HttpStatusCode)status, TimeSpan.Zero);
            }

            Assert.Equal(HttpMethod.Post, request.Method);
            Assert.Equal(firstBody, body);
            return Completion(ValidClassification);
        });
        using var client = CreateClient(model);

        var result = await CreateService(client).AnalyzeAsync("Please refund the charge.", CancellationToken.None)
            .WaitAsync(TestGuard);

        Assert.Equal(2, model.Attempts);
        Assert.Equal("billing", result.Department);
    }

    [Theory]
    [InlineData(400)]
    [InlineData(401)]
    [InlineData(403)]
    [InlineData(408)]
    [InlineData(501)]
    public async Task Other_statuses_are_not_retried(int status)
    {
        using var model = new FakeModel((_, _, _) =>
            Task.FromResult(RetryResponse((HttpStatusCode)status, TimeSpan.Zero)));
        using var client = CreateClient(model);

        await Assert.ThrowsAsync<ComplaintAnalysisException>(
            () => CreateService(client).AnalyzeAsync("Please refund the charge.", CancellationToken.None)
                .WaitAsync(TestGuard));

        Assert.Equal(1, model.Attempts);
    }

    [Theory]
    [InlineData(HttpStatusCode.ServiceUnavailable)]
    [InlineData(HttpStatusCode.TooManyRequests)]
    public async Task Agent_surfaces_polly_exhaustion_after_three_http_attempts(HttpStatusCode status)
    {
        using var model = new FakeModel((_, _, _) =>
            Task.FromResult(RetryResponse(status, TimeSpan.Zero)));
        using var client = CreateClient(model);

        await Assert.ThrowsAsync<ComplaintAnalysisException>(
            () => CreateService(client).AnalyzeAsync("Please refund the charge.", CancellationToken.None)
                .WaitAsync(TestGuard));

        Assert.Equal(3, model.Attempts);
    }

    [Theory]
    [InlineData(HttpStatusCode.OK)]
    [InlineData(HttpStatusCode.ServiceUnavailable)]
    public async Task Polly_disposes_intermediate_responses_and_returns_the_final_response_open(
        HttpStatusCode finalStatus)
    {
        var first = new TrackedResponse(HttpStatusCode.TooManyRequests);
        first.Headers.RetryAfter = new RetryConditionHeaderValue(TimeSpan.FromSeconds(1));
        var second = new TrackedResponse(HttpStatusCode.BadGateway);
        second.Headers.RetryAfter = new RetryConditionHeaderValue(TimeSpan.Zero);
        var final = new TrackedResponse(finalStatus) { Content = new StringContent("final response") };
        var responses = new[] { first, second, final };
        var attempts = 0;

        var pending = OpenRouterResilience.Create(clock)
            .ExecuteAsync(_ => ValueTask.FromResult<HttpResponseMessage>(responses[attempts++]))
            .AsTask();

        Assert.Equal(1, attempts);
        Assert.Equal(1, first.DisposeCount);
        clock.Advance(TimeSpan.FromSeconds(1));

        using var result = await pending.WaitAsync(TestGuard);
        Assert.Equal(3, attempts);
        Assert.Equal(1, second.DisposeCount);
        Assert.Same(final, result);
        Assert.Equal(0, final.DisposeCount);
        Assert.Equal("final response", await result.Content.ReadAsStringAsync());
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Retry_after_waits_for_the_requested_delay(bool useDate)
    {
        var header = useDate
            ? new RetryConditionHeaderValue(clock.GetUtcNow().AddSeconds(5))
            : new RetryConditionHeaderValue(TimeSpan.FromSeconds(5));
        using var model = new FakeModel((attempt, _, _) => Task.FromResult(attempt == 1
            ? new HttpResponseMessage(HttpStatusCode.TooManyRequests) { Headers = { RetryAfter = header } }
            : Completion(ValidClassification)));
        using var client = CreateClient(model);

        var analysis = CreateService(client).AnalyzeAsync("Please refund the charge.", CancellationToken.None);
        clock.Advance(TimeSpan.FromSeconds(4));
        Assert.Equal(1, model.Attempts);

        clock.Advance(TimeSpan.FromSeconds(1));
        await analysis.WaitAsync(TestGuard);
        Assert.Equal(2, model.Attempts);
    }

    [Fact]
    public async Task Missing_retry_after_can_recover_with_backoff()
    {
        using var model = new FakeModel((attempt, _, _) => Task.FromResult(attempt == 1
            ? new HttpResponseMessage(HttpStatusCode.BadGateway)
            : Completion(ValidClassification)));
        using var client = CreateClient(model);

        var analysis = CreateService(client).AnalyzeAsync("Please refund the charge.", CancellationToken.None);
        clock.Advance(TimeSpan.FromSeconds(5));

        await analysis.WaitAsync(TestGuard);
        Assert.Equal(2, model.Attempts);
    }

    [Fact]
    public async Task Overall_deadline_cancels_a_retry_after_that_would_wait_too_long()
    {
        using var model = new FakeModel((_, _, _) =>
            Task.FromResult(RetryResponse(HttpStatusCode.TooManyRequests, TimeSpan.FromHours(1))));
        using var client = CreateClient(model);

        var analysis = CreateService(client).AnalyzeAsync("Please refund the charge.", CancellationToken.None);
        clock.Advance(TimeSpan.FromSeconds(34));
        Assert.False(analysis.IsCompleted);

        clock.Advance(TimeSpan.FromSeconds(1));
        await Assert.ThrowsAsync<ComplaintAnalysisException>(() => analysis.WaitAsync(TestGuard));
        Assert.Equal(1, model.Attempts);
    }

    [Fact]
    public async Task Attempt_timeout_includes_reading_the_response_body_and_does_not_retry()
    {
        using var content = new StalledContent();
        using var model = new FakeModel((_, _, _) =>
            Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) { Content = content }));
        using var client = CreateClient(model);

        var analysis = CreateService(client).AnalyzeAsync("Please refund the charge.", CancellationToken.None);
        var bodyToken = await content.ReadStarted.Task.WaitAsync(TestGuard);
        clock.Advance(TimeSpan.FromSeconds(9));
        Assert.False(bodyToken.IsCancellationRequested);

        clock.Advance(TimeSpan.FromSeconds(1));
        await Assert.ThrowsAsync<ComplaintAnalysisException>(() => analysis.WaitAsync(TestGuard));
        Assert.True(bodyToken.IsCancellationRequested);
        Assert.Equal(1, model.Attempts);
    }

    [Fact]
    public async Task Overall_deadline_cancels_an_active_later_attempt()
    {
        var laterAttemptStarted = new TaskCompletionSource<CancellationToken>(
            TaskCreationOptions.RunContinuationsAsynchronously);
        using var model = new FakeModel(async (attempt, _, token) =>
        {
            if (attempt == 1)
            {
                return RetryResponse(HttpStatusCode.ServiceUnavailable, TimeSpan.FromSeconds(30));
            }

            laterAttemptStarted.SetResult(token);
            await Task.Delay(Timeout.InfiniteTimeSpan, token);
            return Completion(ValidClassification);
        });
        using var client = CreateClient(model);

        var analysis = CreateService(client).AnalyzeAsync("Please refund the charge.", CancellationToken.None);
        clock.Advance(TimeSpan.FromSeconds(30));
        var attemptToken = await laterAttemptStarted.Task.WaitAsync(TestGuard);
        clock.Advance(TimeSpan.FromSeconds(4));
        Assert.False(attemptToken.IsCancellationRequested);

        clock.Advance(TimeSpan.FromSeconds(1));
        await Assert.ThrowsAsync<ComplaintAnalysisException>(() => analysis.WaitAsync(TestGuard));
        Assert.True(attemptToken.IsCancellationRequested);
        Assert.Equal(2, model.Attempts);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Caller_cancellation_stops_active_requests_and_retry_waits(bool waitingToRetry)
    {
        var requestStarted = new TaskCompletionSource<CancellationToken>(
            TaskCreationOptions.RunContinuationsAsynchronously);
        using var model = new FakeModel(async (_, _, token) =>
        {
            requestStarted.TrySetResult(token);
            if (waitingToRetry)
            {
                return RetryResponse(HttpStatusCode.TooManyRequests, TimeSpan.FromSeconds(5));
            }

            await Task.Delay(Timeout.InfiniteTimeSpan, token);
            return Completion(ValidClassification);
        });
        using var client = CreateClient(model);
        using var caller = new CancellationTokenSource();

        var analysis = CreateService(client).AnalyzeAsync("Please refund the charge.", caller.Token);
        var attemptToken = await requestStarted.Task.WaitAsync(TestGuard);
        caller.Cancel();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => analysis.WaitAsync(TestGuard));
        Assert.True(waitingToRetry || attemptToken.IsCancellationRequested);
        clock.Advance(TimeSpan.FromSeconds(35));
        Assert.Equal(1, model.Attempts);
    }

    [Theory]
    [InlineData("{", null)]
    [InlineData("""{"intent":"refund","department":"sales","urgency":"medium"}""", null)]
    [InlineData(null, "I cannot classify this.")]
    public async Task Invalid_model_results_are_not_retried(string? content, string? refusal)
    {
        using var model = new FakeModel((_, _, _) => Task.FromResult(Completion(content, refusal)));
        using var client = CreateClient(model);

        await Assert.ThrowsAsync<ComplaintAnalysisException>(
            () => CreateService(client).AnalyzeAsync("Please refund the charge.", CancellationToken.None)
                .WaitAsync(TestGuard));

        Assert.Equal(1, model.Attempts);
    }

    [Fact]
    public async Task Transport_exceptions_are_not_retried()
    {
        using var model = new FakeModel((_, _, _) => throw new HttpRequestException("Simulated connection failure."));
        using var client = CreateClient(model);

        await Assert.ThrowsAsync<ComplaintAnalysisException>(
            () => CreateService(client).AnalyzeAsync("Please refund the charge.", CancellationToken.None)
                .WaitAsync(TestGuard));

        Assert.Equal(1, model.Attempts);
    }

    private OpenRouterComplaintAnalysisService CreateService(HttpClient client)
    {
        var options = new ComplaintAgentOptions();
        var logger = NullLogger<OpenRouterComplaintAnalysisService>.Instance;
        var chatClient = new OpenRouterChatClient(client, "openrouter/free", OpenRouterResilience.Create(clock),
            options, logger);
        return new OpenRouterComplaintAnalysisService(chatClient, options, clock, DepartmentGuidanceTool.Lookup, logger);
    }

    private static HttpClient CreateClient(HttpMessageHandler handler) => new(handler, disposeHandler: false)
    {
        BaseAddress = new Uri("https://openrouter.ai/api/v1/"),
        Timeout = Timeout.InfiniteTimeSpan
    };

    private static HttpResponseMessage RetryResponse(HttpStatusCode status, TimeSpan delay) =>
        new(status) { Headers = { RetryAfter = new RetryConditionHeaderValue(delay) } };

    private static HttpResponseMessage Completion(string? content, string? refusal = null)
    {
        var response = new { choices = new[] { new { finish_reason = "stop", message = new { content, refusal } } } };
        return new HttpResponseMessage(HttpStatusCode.OK)
        {
            Content = new StringContent(JsonSerializer.Serialize(response), Encoding.UTF8, "application/json")
        };
    }

    private sealed class FakeModel(Func<int, HttpRequestMessage, CancellationToken, Task<HttpResponseMessage>> respond)
        : HttpMessageHandler
    {
        private int attempts;
        public int Attempts => Volatile.Read(ref attempts);

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken token) =>
            respond(Interlocked.Increment(ref attempts), request, token);
    }

    private sealed class TrackedResponse(HttpStatusCode status) : HttpResponseMessage(status)
    {
        public int DisposeCount { get; private set; }

        protected override void Dispose(bool disposing)
        {
            if (disposing)
            {
                DisposeCount++;
            }

            base.Dispose(disposing);
        }
    }

    private sealed class StalledContent : HttpContent
    {
        public TaskCompletionSource<CancellationToken> ReadStarted { get; } =
            new(TaskCreationOptions.RunContinuationsAsynchronously);

        protected override Task SerializeToStreamAsync(Stream stream, TransportContext? context) =>
            SerializeToStreamAsync(stream, context, CancellationToken.None);

        protected override Task SerializeToStreamAsync(
            Stream stream, TransportContext? context, CancellationToken cancellationToken)
        {
            ReadStarted.SetResult(cancellationToken);
            return Task.Delay(Timeout.InfiniteTimeSpan, cancellationToken);
        }

        protected override bool TryComputeLength(out long length)
        {
            length = 0;
            return false;
        }
    }
}
