using System.Net.Http.Headers;
using ComplaintClassifier.Services;
using Microsoft.Extensions.Options;
using Polly;

var builder = WebApplication.CreateBuilder(args);

if (builder.Environment.IsEnvironment("LiveMode"))
{
    // Load local secrets and keep environment variables and command-line arguments higher priority.
    builder.Configuration
        .AddUserSecrets<Program>(optional: true)
        .AddEnvironmentVariables()
        .AddCommandLine(args);
}

// Add services to the container.
// Learn more about configuring OpenAPI at https://aka.ms/aspnet/openapi
builder.Services.AddOpenApi();
builder.Services.AddControllers();

if (builder.Configuration.GetValue<bool>("LLM:UseMock"))
{
    builder.Services.AddSingleton<IComplaintAnalysisService, MockComplaintAnalysisService>();
}
else
{
    var provider = builder.Configuration["LLM:Provider"];
    if (!string.Equals(provider, "OpenRouter", StringComparison.OrdinalIgnoreCase))
    {
        throw new InvalidOperationException("Set LLM:Provider to OpenRouter to use live classification.");
    }

    var apiKey = builder.Configuration["OpenRouter:ApiKey"];
    if (string.IsNullOrWhiteSpace(apiKey))
    {
        throw new InvalidOperationException("Set OpenRouter:ApiKey to use live classification.");
    }

    var model = builder.Configuration["LLM:Model"];
    if (string.IsNullOrWhiteSpace(model))
    {
        throw new InvalidOperationException("Set LLM:Model to an OpenRouter model that supports structured outputs.");
    }

    var baseUrl = builder.Configuration["LLM:BaseUrl"]?.TrimEnd('/');
    if (!Uri.TryCreate(baseUrl + "/", UriKind.Absolute, out var baseAddress) ||
        baseAddress != new Uri("https://openrouter.ai/api/v1/"))
    {
        throw new InvalidOperationException("Set LLM:BaseUrl to https://openrouter.ai/api/v1 for OpenRouter.");
    }

    builder.Services.AddOptions<ComplaintAgentOptions>()
        .BindConfiguration(ComplaintAgentOptions.SectionName)
        .Validate(options => options.MaxToolExecutions >= 0, "LLM:Agent:MaxToolExecutions must be zero or greater.")
        .Validate(options => options.ExecutionBudget >= TimeSpan.FromMilliseconds(1) &&
            options.ExecutionBudget <= TimeSpan.FromMilliseconds(uint.MaxValue - 1),
            "LLM:Agent:ExecutionBudget must be a positive timer duration of at least one millisecond.")
        .ValidateOnStart();
    builder.Services.AddSingleton(TimeProvider.System);
    builder.Services.AddSingleton(services => OpenRouterResilience.Create(services.GetRequiredService<TimeProvider>()));
    builder.Services.AddHttpClient("OpenRouter", client =>
        {
            client.BaseAddress = baseAddress;
            client.Timeout = Timeout.InfiniteTimeSpan;
            client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", apiKey.Trim());
        })
        .ConfigurePrimaryHttpMessageHandler(() => new HttpClientHandler { AllowAutoRedirect = false })
        .RemoveAllLoggers()
        .AddTypedClient<IComplaintAnalysisService>((client, services) =>
        {
            var options = services.GetRequiredService<IOptions<ComplaintAgentOptions>>().Value;
            var logger = services.GetRequiredService<ILogger<OpenRouterComplaintAnalysisService>>();
            var chatClient = new OpenRouterChatClient(client, model,
                services.GetRequiredService<ResiliencePipeline<HttpResponseMessage>>(), options, logger);
            return new OpenRouterComplaintAnalysisService(chatClient, options,
                services.GetRequiredService<TimeProvider>(), DepartmentGuidanceTool.Lookup, logger);
        });
}

var app = builder.Build();

// Configure the HTTP request pipeline.
if (app.Environment.IsDevelopment())
{
    app.MapOpenApi();
}

app.UseHttpsRedirection();
app.MapControllers();

var summaries = new[]
{
    "Freezing", "Bracing", "Chilly", "Cool", "Mild", "Warm", "Balmy", "Hot", "Sweltering", "Scorching"
};

app.MapGet("/weatherforecast", () =>
{
    var forecast =  Enumerable.Range(1, 5).Select(index =>
        new WeatherForecast
        (
            DateOnly.FromDateTime(DateTime.Now.AddDays(index)),
            Random.Shared.Next(-20, 55),
            summaries[Random.Shared.Next(summaries.Length)]
        ))
        .ToArray();
    return forecast;
})
.WithName("GetWeatherForecast");

app.Run();

record WeatherForecast(DateOnly Date, int TemperatureC, string? Summary)
{
    public int TemperatureF => 32 + (int)(TemperatureC / 0.5556);
}
