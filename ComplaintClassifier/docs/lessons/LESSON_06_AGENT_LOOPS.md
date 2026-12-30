# Lesson 6 — Agent loops, decisions, and state

## Execution loop

In Lesson 5 the app handled one tool request and then asked for a final answer. In Lesson 6, `OpenRouterComplaintAnalysisService` sends each tool result back and lets the model decide whether another lookup would help.

1. Start the conversation with the system instructions and complaint. Send it to OpenRouter with the tool definition and strict classification schema.
2. When the model returns a final answer, check that the turn ended with `finish_reason: "stop"`. Deserialize and validate `intent`, `department`, and `urgency` before returning the existing API response.
3. When the model returns `finish_reason: "tool_calls"`, check that it supplied exactly one function call. Validate its ID, exact tool name, and arguments. The only supported tool is the local, read-only `lookup_department_guidance`.
4. Execute the lookup in C#. Append the assistant's tool call and the app's tool result with the matching `tool_call_id`. Send the updated conversation to the model and repeat.

## Conversation state

Each analysis owns an in-memory message list and a set of tool-call IDs. Every completion gets the full conversation so far, including previous tool results. The ID set prevents the app from executing a replayed call and tracks the tool allowance. The state lives for one API request.

## Tool limit and time budget

| Setting | Default | Effect |
| --- | --- | --- |
| `LLM:Agent:MaxToolExecutions` | `3` | While calls remain, the app uses `tool_choice: "auto"`. Once the allowance is used, it sends the latest tool result and asks for a final answer with `tool_choice: "none"`. Another tool request at that point is rejected. A setting of zero selects `"none"` from the first turn. |
| `LLM:Agent:ExecutionBudget` | `00:01:30` | One 90-second deadline covers the entire analysis, including model calls, retry waits, and tool execution. |

Each model call goes through the Lesson 4 Polly pipeline, which allows up to three HTTP attempts, 10 seconds per attempt, and 35 seconds per completion. The loop deadline applies across turns. The app validates the agent settings at startup in live mode.

## Cancellation and error handling

The service links the caller's cancellation token to the loop deadline and passes the linked token to OpenRouter and the tool. Caller cancellation propagates as cancellation and stops further iterations. Budget expiration becomes a controlled classification failure.

The service rejects unknown tools, invalid arguments, repeated IDs, and unsupported or incomplete model responses. Tool failures, model failures, timeouts, and limit exhaustion use `ComplaintAnalysisException`. The controller maps that exception to the existing generic HTTP 502. Logs report the failure category without printing complaint text, credentials, raw arguments, or provider response bodies.

## Testing strategy and results

The xUnit tests use a fake HTTP handler and an injected lookup delegate to verify message order, tool execution, and failure paths. The fake clock tests the overall deadline across two model requests and a tool execution. The controller, mock, and Polly tests still cover their existing contracts.

`dotnet build ComplaintClassifier.csproj` completed with zero warnings and zero errors. `dotnet test tests/ComplaintClassifier.Tests/ComplaintClassifier.Tests.csproj` reported **96 passed, 0 failed, and 0 skipped**. See [test results](../TEST_RESULTS.md) for the verified checks and the separately captured live demonstrations.
