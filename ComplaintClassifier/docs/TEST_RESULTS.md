# Test results

## Lesson 4

Verified on `feature/step-3-LLM-reliability-provider` with the .NET 10 SDK.

| Check | Result |
| --- | --- |
| `dotnet build ComplaintClassifier.csproj` | Passed with 0 warnings and 0 errors. |
| `dotnet test tests/ComplaintClassifier.Tests/ComplaintClassifier.Tests.csproj` | 59 passed, 0 failed, 0 skipped. The 34 Lesson 3 cases and all 25 resilience cases passed. |
| Retry allowlist | HTTP 429, 500, 502, 503, and 504 recovered on a successful retry. HTTP 400, 401, 403, 408, and 501 stopped after one attempt. Persistent 503 stopped after three total attempts. |
| Delay and time budgets | The production Polly policy was tested with a fake clock. Both forms of `Retry-After` were honored. An oversized wait ended at the 35-second deadline. A stalled response body stopped at 10 seconds, and the overall deadline also cancelled an active later attempt. |
| Retry response ownership | Polly 8.7.0 disposed both discarded responses exactly once. The first was disposed before the retry delay elapsed. The final response stayed readable for the caller in both the success and retry-exhaustion cases. |
| Cancellation and model validation | Caller cancellation stopped an active request and a pending retry. Transport failures, invalid JSON, invalid classifications, and refusals were attempted once. |

The automated resilience tests used a fake HTTP transport and made no OpenRouter calls.

## Lesson 3 baseline

On `feature/step-2-connect-real-LLM`, the build passed with 0 warnings and 0 errors and all 34 xUnit cases passed. The mock and a live `openrouter/free` request each returned HTTP 200 for a fictional refund complaint. Live startup rejected a missing API key and an unsupported provider. That live request verified one successful classification by the free router.
