using System.Text.Json;
using System.Text.Json.Serialization;
using Microsoft.EntityFrameworkCore;
using Scalar.AspNetCore;
using SmartQueue.Api.Data;
using SmartQueue.Api.Middleware;
using SmartQueue.Api.Services;

var builder = WebApplication.CreateBuilder(args);

builder.Services.AddControllers()
    .AddJsonOptions(options =>
    {
        options.JsonSerializerOptions.PropertyNamingPolicy = JsonNamingPolicy.CamelCase;
        options.JsonSerializerOptions.Converters.Add(new JsonStringEnumConverter());
    });

builder.Services.AddOpenApi(options =>
{
    options.AddDocumentTransformer((document, _, _) =>
    {
        document.Info.Title = "Smart Queue API";
        document.Info.Version = "v1";
        document.Info.Description =
            "Concurrency-safe customer queue management REST API backed by PostgreSQL.";
        return Task.CompletedTask;
    });
});

var connectionString = builder.Configuration.GetConnectionString("DefaultConnection")
    ?? throw new InvalidOperationException("Connection string 'DefaultConnection' is not configured.");

builder.Services.AddDbContext<AppDbContext>(options =>
    options.UseNpgsql(connectionString));

builder.Services.AddScoped<IQueueService, QueueService>();

var app = builder.Build();

var autoMigrate = string.Equals(
    builder.Configuration["AUTO_MIGRATE"] ?? builder.Configuration["AutoMigrate"],
    "true",
    StringComparison.OrdinalIgnoreCase);

if (autoMigrate)
{
    using var scope = app.Services.CreateScope();
    var dbContext = scope.ServiceProvider.GetRequiredService<AppDbContext>();
    if (dbContext.Database.IsRelational())
    {
        await dbContext.Database.MigrateAsync();
    }
}

app.UseMiddleware<GlobalExceptionMiddleware>();

app.MapOpenApi();

app.UseSwaggerUI(options =>
{
    options.SwaggerEndpoint("/openapi/v1.json", "Smart Queue API v1");
    options.RoutePrefix = "swagger";
});

app.MapScalarApiReference(options =>
{
    options.Title = "Smart Queue API";
});

app.MapGet("/health", async (AppDbContext dbContext, CancellationToken cancellationToken) =>
{
    bool canConnect;
    try
    {
        canConnect = await dbContext.Database.CanConnectAsync(cancellationToken);
    }
    catch
    {
        canConnect = false;
    }

    if (!canConnect)
    {
        return Results.Json(
            new { status = "Unhealthy", database = "Disconnected", timestamp = DateTime.UtcNow },
            statusCode: StatusCodes.Status503ServiceUnavailable);
    }

    return Results.Ok(new { status = "Healthy", database = "Connected", timestamp = DateTime.UtcNow });
})
.WithName("HealthCheck")
.WithTags("Health")
.Produces(StatusCodes.Status200OK)
.Produces(StatusCodes.Status503ServiceUnavailable);

app.MapControllers();

await app.RunAsync();

public partial class Program { }
