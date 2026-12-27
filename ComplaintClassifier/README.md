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

## Use OpenAI

Keep the key outside the project files. The HTTP launch profile starts the app in Development, where ASP.NET Core loads .NET user secrets.

```sh
dotnet user-secrets set "OpenAI:ApiKey" "<your OpenAI API key>"
OpenAI__UseMock=false dotnet run --launch-profile http
```

You can supply the key through `OPENAI_API_KEY` or `OpenAI__ApiKey` in the environment. If both configuration keys exist, `OpenAI:ApiKey` takes precedence over `OPENAI_API_KEY`. The model defaults to `gpt-5.4-mini` in `appsettings.json`. Override it with `OpenAI__Model` and choose a model that supports Structured Outputs in Chat Completions. Live mode sends the complaint text to OpenAI. Use a fictional complaint while learning. [Model documentation](https://developers.openai.com/api/docs/models/gpt-5.4-mini)

## How a request travels through the app

1. ASP.NET Core routes the POST to `ComplaintsController`. It reads the request body into `AnalyzeComplaintRequest`. The validation attributes on that class and the controller's `[ApiController]` attribute cause invalid requests to return HTTP 400 before the action runs.
2. The controller trims the complaint and passes it to `IComplaintAnalysisService.AnalyzeAsync`. This interface defines the method both classifiers provide. The method returns a `Task<ComplaintAnalysis>` so the controller can await a network call without blocking a request thread. It also passes a cancellation token so work can stop if the caller disconnects.
3. `Program.cs` registers the selected implementation with ASP.NET Core's dependency injection container. The container supplies that implementation to the controller's constructor. In mock mode it supplies `MockComplaintAnalysisService`, which classifies locally with keywords. In live mode it supplies `ComplaintAnalysisService`, which uses an injected OpenAI `ChatClient` to make the request. The service and SDK client are registered as singletons so the app can reuse them across requests.
4. The live service sends classification instructions and the complaint in separate messages. It sends a strict JSON schema via `ChatResponseFormat.CreateJsonSchemaFormat`. The schema requires all three fields, limits department to `billing`, `shipping`, `technical_support`, or `customer_service`, and limits urgency to `low`, `medium`, or `high`. On success, the service reads the JSON into the `ComplaintAnalysis` record, a C# type for carrying the result. The controller returns the record as JSON.
5. For an upstream error, refusal, incomplete or invalid result, or timeout, the live service logs a short diagnostic and throws `ComplaintAnalysisException`. This exception tells the controller to return a generic HTTP 502 problem response. The diagnostic keeps the complaint text and provider error body out of the application logs.

The official `OpenAI` NuGet package provides `ChatClient` and the schema response format. ASP.NET Core provides controllers, dependency injection, configuration, and validation. The existing OpenAPI package describes the endpoints at `/openapi/v1.json` in Development. [OpenAI .NET SDK](https://github.com/openai/openai-dotnet#how-to-use-chat-completions-with-structured-outputs)

## Run the tests

```sh
dotnet test tests/ComplaintClassifier.Tests/ComplaintClassifier.Tests.csproj
```

The tests run without credentials. `AnalyzeComplaintRequestTests` checks the validation attributes, `MockComplaintAnalysisServiceTests` checks the keyword rules, and `ComplaintsControllerTests` checks success and failure responses. The controller tests use a small `FailingAnalysisService` to simulate a service error. In xUnit, a `[Fact]` is a single test and a `[Theory]` runs the same test with each set of inputs. `Microsoft.NET.Test.Sdk` supplies the test host, `xunit` supplies the attributes and assertions, and `xunit.runner.visualstudio` lets `dotnet test` discover and run those tests.
