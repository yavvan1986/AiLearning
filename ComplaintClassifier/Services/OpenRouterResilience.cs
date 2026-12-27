using System.Net;
using System.Net.Http.Headers;
using Polly;
using Polly.Retry;

namespace ComplaintClassifier.Services;

public static class OpenRouterResilience
{
    private static readonly TimeSpan OverallTimeout = TimeSpan.FromSeconds(35);
    private static readonly TimeSpan AttemptTimeout = TimeSpan.FromSeconds(10);

    public static ResiliencePipeline<HttpResponseMessage> Create(TimeProvider timeProvider)
    {
        return new ResiliencePipelineBuilder<HttpResponseMessage> { TimeProvider = timeProvider }
            .AddTimeout(OverallTimeout)
            .AddRetry(new RetryStrategyOptions<HttpResponseMessage>
            {
                MaxRetryAttempts = 2,
                BackoffType = DelayBackoffType.Exponential,
                Delay = TimeSpan.FromSeconds(1),
                UseJitter = true,
                ShouldHandle = args => ValueTask.FromResult(args.Outcome.Result?.StatusCode is
                    HttpStatusCode.TooManyRequests or HttpStatusCode.InternalServerError or
                    HttpStatusCode.BadGateway or HttpStatusCode.ServiceUnavailable or HttpStatusCode.GatewayTimeout),
                DelayGenerator = args => ValueTask.FromResult(
                    GetRetryAfterDelay(args.Outcome.Result?.Headers.RetryAfter, timeProvider))
            })
            .AddTimeout(AttemptTimeout)
            .Build();
    }

    private static TimeSpan? GetRetryAfterDelay(RetryConditionHeaderValue? header, TimeProvider timeProvider)
    {
        var delay = header?.Delta ?? (header?.Date - timeProvider.GetUtcNow());
        if (delay is null)
        {
            return null; // Let Polly use exponential backoff with jitter.
        }

        // Schedule such waits past the outer timeout so the deadline always wins.
        if (delay >= OverallTimeout)
        {
            return OverallTimeout + AttemptTimeout;
        }

        return delay < TimeSpan.Zero ? TimeSpan.Zero : delay;
    }
}
