# ComplaintClassifier

Send a complaint to `POST /api/complaints/analyze` to get an intent, a department, and an urgency.

## Run locally

From the project directory, start the API with the .NET 10 SDK.

```sh
dotnet run --launch-profile http
```

Run the first POST request in `ComplaintClassifier.http` using Rider, or open another terminal and run this command.

```sh
curl -i http://localhost:5247/api/complaints/analyze \
  -H 'Content-Type: application/json' \
  -d '{"complaint":"I was charged twice and would like a refund."}'
```

With the default mock enabled, the response is HTTP 200 with this body.

```json
{
  "intent": "request refund",
  "department": "billing",
  "urgency": "medium"
}
```

Try the second POST in Rider to see HTTP 400 with a validation error. The complaint must contain text and be at most 4,000 characters. The mock uses a small set of keyword rules so its results are predictable.

## Use OpenRouter

Keep the key outside the project files. Save it in .NET user secrets and run the `LiveMode` profile.

```sh
dotnet user-secrets set "OpenRouter:ApiKey" "<your OpenRouter API key>"
dotnet run --launch-profile LiveMode
```

The `LiveMode` profile uses `http://localhost:5247` and loads `appsettings.LiveMode.json`. It sets `LLM:UseMock` to `false` and inherits `LLM:Provider`, `LLM:BaseUrl`, and `LLM:Model` from `appsettings.json`. Run `dotnet run --launch-profile http` to use the mock again.

You can also supply the key through the `OpenRouter__ApiKey` environment variable. Live mode sends the complaint text to OpenRouter. Use a fictional complaint while learning.

The default live model is `openrouter/free`. The free router chooses from available free models, which can change over time. The request asks for a strict JSON schema and sets `provider.require_parameters` to `true`. If no compatible free endpoint is available, the request fails. Schema enforcement varies by endpoint, so the service also validates the result in .NET. To use a specific compatible OpenRouter model, set `LLM__Model`. [Free Models Router](https://openrouter.ai/openrouter/free) · [Structured Outputs](https://openrouter.ai/docs/guides/features/structured-outputs)

## How a request travels through the app

1. ASP.NET Core routes the POST to `ComplaintsController`. It reads the request body into `AnalyzeComplaintRequest`. The validation attributes on that class and the controller's `[ApiController]` attribute cause invalid requests to return HTTP 400 before the action runs.
2. The controller trims the complaint and passes it to `IComplaintAnalysisService.AnalyzeAsync`. This interface defines the method both classifiers provide. The method returns a `Task<ComplaintAnalysis>` so the controller can await a network call without blocking a request thread. It also passes a cancellation token so work can stop if the caller disconnects.
3. `Program.cs` reads `LLM:UseMock` first. When it is `true`, dependency injection gives the controller a `MockComplaintAnalysisService`, which classifies locally with keywords and needs no key. In live mode, `LLM:Provider=OpenRouter` selects `OpenRouterComplaintAnalysisService` and a typed `HttpClient` configured with the OpenRouter base URL and key. An additional provider can implement the same interface and get its own registration.
4. Microsoft Agent Framework runs the conversation and dispatches the registered department lookup. `OpenRouterChatClient` translates each framework turn to `POST https://openrouter.ai/api/v1/chat/completions` and validates tool requests before dispatch. The final schema requires `intent`, `department`, and `urgency`. The service validates those fields in .NET and returns the result to the controller.
5. On a provider error, refusal, incomplete or invalid result, or timeout, the live service logs a short diagnostic and throws `ComplaintAnalysisException`. The controller returns a generic HTTP 502. Credentials, complaint text, and the provider error body stay out of those diagnostics.

ASP.NET Core provides controllers, dependency injection, configuration, and validation. The OpenAPI package describes the endpoints at `/openapi/v1.json` in Development.

The project pins `Microsoft.Agents.AI` to `1.29.0` and `Microsoft.Extensions.AI` to `11.0.1`. The framework handles the agent loop. The existing typed HTTP client and Polly pipeline handle transport for each model turn. The app still uses its configured tool limit and overall time budget. [ChatClientAgent](https://learn.microsoft.com/en-us/dotnet/api/microsoft.agents.ai.chatclientagent) · [Microsoft.Agents.AI on NuGet](https://www.nuget.org/packages/Microsoft.Agents.AI/1.29.0)

## Run the tests

```sh
dotnet test tests/ComplaintClassifier.Tests/ComplaintClassifier.Tests.csproj
```

The tests run without credentials or calls to OpenRouter. `OpenRouterComplaintAnalysisServiceTests` uses a fake HTTP handler to inspect the outgoing schema and return sample model responses. The other tests cover request validation, keyword classification, and controller responses. See [test results](docs/TEST_RESULTS.md) for the last verified run.
