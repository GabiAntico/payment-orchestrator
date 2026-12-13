using PaymentOrchestrator.Api.Middleware;
using Scalar.AspNetCore;

var builder = WebApplication.CreateBuilder(args);

builder.Services.AddControllers();
builder.Services.AddOpenApi();
builder.Services.AddHealthChecks();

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

// First, so every later middleware, log entry and error response can use the id.
app.UseMiddleware<CorrelationIdMiddleware>();

// Unhandled exceptions → 500 problem details, without leaking exception details.
app.UseExceptionHandler();

// Empty error responses (404, 405…) → problem details too.
app.UseStatusCodePages();

// API documentation is public in every environment: it is a demo API (D-011).
app.MapOpenApi();
app.MapScalarApiReference();

app.MapHealthChecks("/health");
app.MapControllers();

app.Run();
