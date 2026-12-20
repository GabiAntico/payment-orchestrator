using System.Text.Json.Serialization;
using FluentValidation;
using Microsoft.AspNetCore.Diagnostics.HealthChecks;
using Microsoft.AspNetCore.HttpOverrides;
using PaymentOrchestrator.Api.Authentication;
using PaymentOrchestrator.Api.Errors;
using PaymentOrchestrator.Api.Jobs;
using PaymentOrchestrator.Api.Middleware;
using PaymentOrchestrator.Api.OpenApi;
using PaymentOrchestrator.Api.RateLimiting;
using PaymentOrchestrator.Api.Simulator;
using PaymentOrchestrator.Api.Validation;
using PaymentOrchestrator.Application;
using PaymentOrchestrator.Application.Payments;
using PaymentOrchestrator.Application.Webhooks;
using PaymentOrchestrator.Infrastructure;
using PaymentOrchestrator.Infrastructure.Persistence;
using Scalar.AspNetCore;

const string ReadinessTag = "ready";

var builder = WebApplication.CreateBuilder(args);

// Enums travel by name ("USD", "Authorized"), never by number: 840 is not a currency a client should send.
var enumsByName = new JsonStringEnumConverter(allowIntegerValues: false);

builder.Services.AddControllers(options =>
{
    // FluentValidation is the single source of request validation rules (D-016).
    options.Filters.Add<ValidationFilter>();
    options.SuppressImplicitRequiredAttributeForNonNullableReferenceTypes = true;
})
    .AddJsonOptions(options => options.JsonSerializerOptions.Converters.Add(enumsByName));
// The OpenAPI document is generated from these options, not from the MVC ones above.
builder.Services.ConfigureHttpJsonOptions(options => options.SerializerOptions.Converters.Add(enumsByName));
builder.Services.AddValidatorsFromAssemblyContaining<Program>();

builder.Services.AddOpenApi(options =>
{
    options.AddDocumentTransformer<ApiKeySecurityTransformer>();
    options.AddOperationTransformer<ApiKeySecurityTransformer>();
    options.AddDocumentTransformer<NonNullableEnumsTransformer>();
});

builder.Services.AddApplication();
builder.Services.AddInfrastructure(builder.Configuration);

// Merchants authenticate with an API key (D-016), or as a panel user with its token (D-037).
builder.Services.AddMerchantAuthentication(builder.Configuration);
builder.Services.AddAuthorization();
builder.Services.AddApiRateLimiting(builder.Configuration);

// Skips a processor that keeps failing, for a while (D-026).
builder.Services.AddOptions<CircuitBreakerOptions>()
    .Bind(builder.Configuration.GetSection(CircuitBreakerOptions.SectionName))
    .Validate(options => options.IsValid, "CircuitBreaker needs a FailureThreshold from 1 to 100 and a positive OpenDuration.")
    .ValidateOnStart();

// Expires the authorizations not captured within 7 days (D-022).
builder.Services.AddAuthorizationExpiryJob(builder.Configuration);

// Which webhook URLs merchants may set (D-029).
builder.Services.AddOptions<WebhookOptions>().Bind(builder.Configuration.GetSection(WebhookOptions.SectionName));

// Asks the processors about the payments left Unknown (D-027).
builder.Services.AddUnknownPaymentResolutionJob(builder.Configuration);

// Sends the payment events to the merchants' webhook endpoints, with retries (D-030).
builder.Services.AddWebhookDeliveryJob(builder.Configuration);

// Compares the processors' settlement files with the orchestrator's records (D-034).
builder.Services.AddReconciliationJob(builder.Configuration);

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

// Broken business rules → 409 or 422 problem details with a stable code (D-020).
builder.Services.AddExceptionHandler<DomainExceptionHandler>();

// Behind a proxy (ASPNETCORE_FORWARDEDHEADERS_ENABLED), the client is the address the first trusted proxy saw.
// How many proxies append to X-Forwarded-For depends on the host: 1 unless set (D-044). A wrong value would
// change which address the rate limiter counts, so it stops the API, as the other settings do.
if (builder.Configuration.GetValue<int?>(ProxyHopsKey) is int proxyHops)
{
    if (proxyHops < 1)
    {
        throw new InvalidOperationException($"{ProxyHopsKey} must be 1 or more; it is {proxyHops}.");
    }

    builder.Services.Configure<ForwardedHeadersOptions>(options => options.ForwardLimit = proxyHops);
}

// A diagnostic of the proxy chain, off unless asked for (D-044). Its startup filter goes first of all, so it sees
// the headers before the forwarded headers middleware (whose startup filter the host adds) rewrites them.
if (builder.Configuration.GetValue<bool>(LogProxyChainKey))
{
    builder.Services.Insert(0, ServiceDescriptor.Transient<IStartupFilter, ProxyChainLoggingStartupFilter>());
}

var app = builder.Build();

// Off by default. Docker Compose, the tests and the demo turn it on (D-015).
if (app.Configuration.GetValue<bool>(DependencyInjection.MigrateOnStartupKey))
{
    await app.Services.MigrateDatabaseAsync();
}

// First, so every later middleware, log entry and error response can use the id.
app.UseMiddleware<CorrelationIdMiddleware>();

// Domain errors → 409/422 (DomainExceptionHandler); any other exception → 500 problem details,
// without leaking exception details.
app.UseExceptionHandler();

// Empty error responses (401, 404, 405, 429…) → problem details too.
app.UseStatusCodePages();

app.UseAuthentication();
// After authentication, so calls are counted per merchant (D-017).
app.UseRateLimiter();
app.UseAuthorization();

// API documentation is public in every environment: it is a demo API (D-011).
app.MapOpenApi();
app.MapScalarApiReference();

// Liveness: the process answers. A database outage must not make the platform restart the API.
app.MapHealthChecks("/health", new HealthCheckOptions { Predicate = _ => false });
// Readiness: the API can serve requests (the database answers).
app.MapHealthChecks("/health/ready", new HealthCheckOptions { Predicate = check => check.Tags.Contains(ReadinessTag) });

// Secure by default: every API endpoint needs a merchant unless it is marked [AllowAnonymous],
// and is rate limited. Health checks and API docs are neither.
app.MapControllers().RequireAuthorization().RequireRateLimiting(ApiRateLimiting.PolicyName);

// What the simulated processors publish, for demos only: it shows every merchant's operations (D-033).
if (app.Environment.IsDevelopment())
{
    app.MapSimulatorEndpoints();
}

await app.RunAsync();

/// <summary>The API's entry point.</summary>
public partial class Program
{
    /// <summary>The setting with how many proxies append to X-Forwarded-For (D-044).</summary>
    public const string ProxyHopsKey = "ForwardedHeaders:ForwardLimit";

    /// <summary>The setting that turns on the proxy chain diagnostic (D-044).</summary>
    public const string LogProxyChainKey = "ForwardedHeaders:LogChain";
}
