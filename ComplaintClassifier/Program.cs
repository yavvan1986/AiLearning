using ComplaintClassifier.Services;
using OpenAI.Chat;

var builder = WebApplication.CreateBuilder(args);

// Add services to the container.
// Learn more about configuring OpenAPI at https://aka.ms/aspnet/openapi
builder.Services.AddOpenApi();
builder.Services.AddControllers();

if (builder.Configuration.GetValue<bool>("OpenAI:UseMock"))
{
    builder.Services.AddSingleton<IComplaintAnalysisService, MockComplaintAnalysisService>();
}
else
{
    var apiKey = builder.Configuration["OpenAI:ApiKey"] ?? builder.Configuration["OPENAI_API_KEY"];
    if (string.IsNullOrWhiteSpace(apiKey))
    {
        throw new InvalidOperationException("Set OpenAI:ApiKey or OPENAI_API_KEY to use live classification.");
    }

    var model = builder.Configuration["OpenAI:Model"];
    if (string.IsNullOrWhiteSpace(model))
    {
        throw new InvalidOperationException("Set OpenAI:Model to a model that supports structured outputs.");
    }

    builder.Services.AddSingleton(_ => new ChatClient(model, apiKey));
    builder.Services.AddSingleton<IComplaintAnalysisService, ComplaintAnalysisService>();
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
