# Lesson 4 — LLM reliability and provider abstraction

## What changed

The OpenRouter client previously made one request with a 30-second `HttpClient` timeout. It already sent a strict schema, checked the model's response, passed the caller's cancellation token, and translated provider failures into the controller's generic HTTP 502.

The live service now executes the same HTTP request through a Polly v8 pipeline built in `OpenRouterResilience.cs`. `Program.cs` supplies that policy and the typed HTTP client through dependency injection. The endpoint, classification DTOs, mock service, and model and provider settings are the same.

## How the policy works

The pipeline runs from the outside in.

1. **Overall timeout.** A 35-second deadline covers every HTTP attempt and retry delay.
2. **Retry.** Polly allows two retries after the initial attempt and handles only responses with HTTP 429, 500, 502, 503, or 504. Without a valid `Retry-After`, delays use exponential backoff with jitter, starting from a one-second base. A valid delay or date header controls the wait. The overall deadline stops waits that would run beyond it.
3. **Attempt timeout.** Each attempt gets up to 10 seconds to send the request and receive the entire response body. The pipeline replaces the previous `HttpClient.Timeout` setting. [Polly pipelines](https://www.pollydocs.org/pipelines/index.html) · [Polly retries](https://www.pollydocs.org/strategies/retry.html) · [.NET HTTP completion options](https://learn.microsoft.com/en-us/dotnet/api/system.net.http.httpcompletionoption?view=net-10.0)

Only the listed HTTP statuses can trigger another attempt. Timeouts and connection exceptions end the call. Parsing and classification validation happen after the HTTP pipeline returns, so a refusal or malformed, incomplete, or invalid model reply cannot trigger another request. Caller cancellation propagates through the active HTTP request or pending delay. The live provider retains the existing safe logs and generic HTTP 502 for classification failures. Mock mode still requires explicit selection through configuration.

## Why keep the existing interface?

The controller depends on `IComplaintAnalysisService`, which describes the application operation it needs. The mock and OpenRouter implementation both satisfy that same small contract. The OpenRouter service handles the provider's request and response format, while Polly handles transport timing and retries. A second provider can implement the complaint-analysis contract and get its own registration without changing the controller. A shared model client interface would become useful when multiple integrations need the same model operation.

## Verified results

The .NET 10 build passed with zero warnings and errors. All 57 xUnit tests passed, including 23 new cases covering retries, timeouts, cancellation, and failures that must not be retried. The new tests run the production policy against fake HTTP responses and advance an artificial clock. They made no live calls to OpenRouter. See [test results](../TEST_RESULTS.md).
