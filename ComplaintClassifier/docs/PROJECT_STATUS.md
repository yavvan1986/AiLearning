# Project status

The complaint API is working in mock mode and in live mode through OpenRouter. The endpoint is still `POST /api/complaints/analyze`. It accepts a complaint and returns `intent`, `department`, and `urgency`.

## Configuration and architecture

| Setting | Current behavior |
| --- | --- |
| `LLM:UseMock` | The `http` and `https` profiles use the mock in Development. The `LiveMode` profile selects the live service. |
| `LLM:Provider` | `OpenRouter` selects the live implementation of `IComplaintAnalysisService`. |
| `LLM:BaseUrl` | `https://openrouter.ai/api/v1` is the base URL for the typed HTTP client. |
| `LLM:Model` | `openrouter/free` routes the request to an available free model. |
| `LLM:Agent:MaxToolExecutions` | Defaults to 3 tool executions per complaint. |
| `LLM:Agent:ExecutionBudget` | Defaults to 90 seconds for the full agent loop. |
| `OpenRouter:ApiKey` | The live profile reads the key from .NET user secrets or the `OpenRouter__ApiKey` environment variable. |

The controller depends on `IComplaintAnalysisService`. At startup, dependency injection chooses the mock or `OpenRouterComplaintAnalysisService`. In live mode, Microsoft Agent Framework's `ChatClientAgent` and `FunctionInvokingChatClient` manage the conversation and tool loop for one complaint. The app validates one `lookup_department_guidance` call per model turn before the framework executes it. The OpenRouter adapter sends `tool_choice: "none"` at the tool limit, and the service validates the final classification. A new provider can implement the same application interface and be registered in `Program.cs`.

Each OpenRouter completion uses the existing Polly pipeline. Up to three HTTP attempts share a 35-second deadline, and each attempt has a 10-second timeout. Only HTTP 429, 500, 502, 503, and 504 are retried, using exponential backoff with jitter or a valid `Retry-After` header. The agent budget spans all completion calls, retry waits, and tool executions. Caller cancellation propagates through the loop. Invalid output, provider or tool failure, and budget exhaustion produce a generic HTTP 502 through the existing controller.

OpenRouter's free router selects among available models. The request sets `strict: true` and `provider.require_parameters: true`. Native schema enforcement varies by upstream endpoint, so .NET validates every returned classification before the API returns it. Free model availability and rate limits can affect live requests. [Free Models Router](https://openrouter.ai/openrouter/free) · [Structured Outputs](https://openrouter.ai/docs/guides/features/structured-outputs) · [Provider routing](https://openrouter.ai/docs/guides/routing/provider-selection#requiring-providers-to-support-all-parameters)

See [Lesson 6](lessons/LESSON_06_AGENT_LOOPS.md) for the original hand-written loop, [Lesson 4](lessons/LESSON_04_LLM_RELIABILITY.md) for HTTP resilience, and [test results](TEST_RESULTS.md) for Lesson 7 verification.
