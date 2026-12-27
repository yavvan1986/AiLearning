# Test results

Verified on `feature/step-2-connect-real-LLM` with the .NET 10 SDK.

| Check | Result |
| --- | --- |
| `dotnet build ComplaintClassifier.csproj` | Passed with 0 warnings and 0 errors. |
| `dotnet test tests/ComplaintClassifier.Tests/ComplaintClassifier.Tests.csproj` | 34 passed, 0 failed, 0 skipped. |
| Mock HTTP smoke test using the `http` profile | A refund complaint returned HTTP 200 with billing and medium urgency with no API key configured for the test process. |
| Live HTTP smoke test using `LiveMode` and `openrouter/free` | The same fictional complaint returned HTTP 200 with intent `Duplicate billing charge refund request`, department `billing`, and urgency `medium`. |
| Live startup validation | The app rejected a missing or blank `OpenRouter:ApiKey` and an unsupported `LLM:Provider` in separate startup checks. |

The automated tests use a fake HTTP handler to verify the OpenRouter endpoint, request model, strict schema, and required routing parameters. They also verify classification validation, HTTP authentication and rate limit errors, HTTP 200 responses containing model errors, malformed JSON, incomplete responses, refusals, connection failures, timeouts, and caller cancellation. Existing tests cover request validation, mock rules, and the controller's success and error responses.

The live result verifies one request to the free router. It does not establish schema enforcement or availability across every eligible free endpoint.
