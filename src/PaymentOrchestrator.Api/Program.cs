using Microsoft.AspNetCore.Diagnostics.HealthChecks;
using PaymentOrchestrator.Api.Middleware;
using PaymentOrchestrator.Infrastructure;
using PaymentOrchestrator.Infrastructure.Persistence;
using Scalar.AspNetCore;

const string ReadinessTag = "ready";

var builder = WebApplication.CreateBuilder(args);

builder.Services.AddControllers();
builder.Services.AddOpenApi();
builder.Services.AddInfrastructure(builder.Configuration);

// Readiness checks the dependencies needed to serve requests; liveness checks nothing (D-014).
builder.Services.AddHealthChecks()
    .AddDbContextCheck<PaymentOrchestratorDbContext>("database", tags: [ReadinessTag]);

// Every error response uses the RFC 9457 "problem details" format, with the correlation id
// so the caller can quote it when reporting the problem.
builder.Services.AddProblemDetails(options =>
    options.CustomizeProblemDetails = context =>
    {
        if (context.HttpContext.GetCorrelationId() is { } correlationId)
        {
            context.ProblemDetails.Extensions["correlationId"] = correlationId;
        }
    });

var app = builder.Build();

// Off by default. Docker Compose, the tests and the demo turn it on (D-015).
if (app.Configuration.GetValue<bool>(DependencyInjection.MigrateOnStartupKey))
{
    await app.Services.MigrateDatabaseAsync();
}

// First, so every later middleware, log entry and error response can use the id.
app.UseMiddleware<CorrelationIdMiddleware>();

// Unhandled exceptions → 500 problem details, without leaking exception details.
app.UseExceptionHandler();

// Empty error responses (404, 405…) → problem details too.
app.UseStatusCodePages();

// API documentation is public in every environment: it is a demo API (D-011).
app.MapOpenApi();
app.MapScalarApiReference();

// Liveness: the process answers. A database outage must not make the platform restart the API.
app.MapHealthChecks("/health", new HealthCheckOptions { Predicate = _ => false });
// Readiness: the API can serve requests (the database answers).
app.MapHealthChecks("/health/ready", new HealthCheckOptions { Predicate = check => check.Tags.Contains(ReadinessTag) });
app.MapControllers();

await app.RunAsync();
