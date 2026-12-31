# Test results

## Lesson 7

Verified on `feature/step-6-microsoft-agent-framework` with the .NET 10 SDK.

| Command | Result |
| --- | --- |
| `dotnet build` | Succeeded with 0 warnings and 0 errors. |
| `dotnet test tests/ComplaintClassifier.Tests/ComplaintClassifier.Tests.csproj` | 99 passed, 0 failed, 0 skipped. |
| Local mock HTTP smoke test | The app started without an OpenRouter API key. `POST /api/complaints/analyze` returned HTTP 200 with the expected `intent`, `department`, and `urgency`. |

The service tests run the real `ChatClientAgent` and `FunctionInvokingChatClient` through a fake HTTP handler. They verify direct classification, one and two tool calls, fresh per-complaint history, malformed tool arguments, tool and provider failures, final-output validation, cancellation, and both execution limits. Persistent HTTP 429 and 503 each stopped after three transport calls. Other tests cover the retry allowlist and Polly's timeouts, response disposal, and cancellation.

The project uses `Microsoft.Agents.AI` 1.29.0 and `Microsoft.Extensions.AI` 11.0.1. The agent uses the explicitly configured function-invoking client and sends each turn through the app's OpenAI-compatible `IChatClient`. This retains OpenRouter's strict schema, routing fields, and assistant tool-call metadata. Function error recovery is set to zero, so a failed tool ends the run. No OpenAI SDK transport or SDK retry policy is installed for this path. Polly is the only application HTTP retry policy. .NET's standard HTTP handler still manages its internal connection recovery and protocol fallback. The fake transport checks application attempts and does not exercise that connection-level behavior.

The automated suite used no OpenRouter credentials and made no live calls. [Microsoft Agent Framework](https://www.nuget.org/packages/Microsoft.Agents.AI/1.29.0) · [Microsoft.Extensions.AI](https://www.nuget.org/packages/Microsoft.Extensions.AI/11.0.1) · [.NET HTTP transport source](https://raw.githubusercontent.com/dotnet/runtime/v10.0.0/src/libraries/System.Net.Http/src/System/Net/Http/SocketsHttpHandler/ConnectionPool/HttpConnectionPool.cs)

## Lesson 6

Final verification on `feature/step-5-agent-loop` with the .NET 10 SDK. The application and test code were at commit `3e1e577`.

| Command | Result |
| --- | --- |
| `dotnet build ComplaintClassifier.csproj` | Succeeded with 0 warnings and 0 errors. |
| `dotnet test tests/ComplaintClassifier.Tests/ComplaintClassifier.Tests.csproj` | 96 passed, 0 failed, 0 skipped. |

The offline xUnit suite exercised direct classification, one tool round trip, and two tool steps in order with both results preserved. It covered invalid tool names and arguments, duplicate call IDs, safe tool and provider failures, caller cancellation, and the final-answer turn at the execution limit. A fake clock verified that model calls and tool execution share the same overall deadline. The existing controller, mock, schema, and Polly tests also ran.

Earlier Lesson 6 live traces were separate from this verification. The default `tool_choice: "auto"` run answered directly. A temporary demonstration required the first two tool turns and configured a two-tool budget. OpenRouter requested billing and shipping guidance in order, then returned a final classification. All three demonstration requests returned HTTP 200. The final verification made no live OpenRouter calls.

## Lesson 5

Verified on `feature/step-4-function-calling-custom-tool` with the .NET 10 SDK.

| Check | Result |
| --- | --- |
| `dotnet build ComplaintClassifier.csproj` | Passed with 0 warnings and 0 errors. |
| `dotnet test tests/ComplaintClassifier.Tests/ComplaintClassifier.Tests.csproj` | 89 passed, 0 failed, 0 skipped. The 59 Lesson 4 cases and 30 new cases passed. |
| Live direct classification | With `tool_choice: "auto"`, OpenRouter returned HTTP 200 and `finish_reason: "stop"` in one request for the duplicate subscription charge example. The classification was `billing` with `medium` urgency. |
| Live tool round trip | A temporary trace set the first request to `tool_choice: "required"`. OpenRouter returned HTTP 200 and requested `lookup_department_guidance` for `billing`. The service ran the local lookup and sent a follow-up with the matching `tool_call_id` and `tool_choice: "none"`. OpenRouter returned HTTP 200 and `finish_reason: "stop"` with the final classification. Both turns used `nvidia/nemotron-3.5-super-vl:free` through `openrouter/free`. |

The automated tests used a fake HTTP handler and required no OpenRouter credentials. They covered the tool definition, conversation history and tool-call ID, rejection of invalid arguments and repeated calls, and retry and cancellation behavior on the follow-up. The live traces were separate from the automated suite.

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
