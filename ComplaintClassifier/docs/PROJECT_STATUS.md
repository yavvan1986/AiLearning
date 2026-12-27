# Project status

The complaint API is working in mock mode and in live mode through OpenRouter. The endpoint is still `POST /api/complaints/analyze`. It accepts a complaint and returns `intent`, `department`, and `urgency`.

## Configuration and architecture

| Setting | Current behavior |
| --- | --- |
| `LLM:UseMock` | The `http` and `https` profiles use the mock in Development. The `LiveMode` profile selects the live service. |
| `LLM:Provider` | `OpenRouter` selects the live implementation of `IComplaintAnalysisService`. |
| `LLM:BaseUrl` | `https://openrouter.ai/api/v1` is the base URL for the typed HTTP client. |
| `LLM:Model` | `openrouter/free` routes the request to an available free model. |
| `OpenRouter:ApiKey` | The live profile reads the key from .NET user secrets or the `OpenRouter__ApiKey` environment variable. |

The controller depends on `IComplaintAnalysisService`. At startup, dependency injection chooses the mock or `OpenRouterComplaintAnalysisService`. The live implementation owns the HTTP request, strict schema, response validation, and provider error handling. A new provider can implement the same interface and be registered in `Program.cs`.

The live OpenRouter call now uses a Polly pipeline. Up to three total HTTP attempts share a 35-second deadline. Each attempt has a 10-second timeout for the request and response body. Only HTTP 429, 500, 502, 503, and 504 are retried, using exponential backoff with jitter or a valid `Retry-After` header. Caller cancellation stops the active request or retry wait. Live failures still produce a generic HTTP 502 through the existing controller.

OpenRouter's free router selects among available models. The request sets `strict: true` and `provider.require_parameters: true`. Native schema enforcement varies by upstream endpoint, so .NET validates every returned classification before the API returns it. Free model availability and rate limits can affect live requests. [Free Models Router](https://openrouter.ai/openrouter/free) · [Structured Outputs](https://openrouter.ai/docs/guides/features/structured-outputs) · [Provider routing](https://openrouter.ai/docs/guides/routing/provider-selection#requiring-providers-to-support-all-parameters)

See [Lesson 4](lessons/LESSON_04_LLM_RELIABILITY.md) for the design and [test results](TEST_RESULTS.md) for verified checks.
