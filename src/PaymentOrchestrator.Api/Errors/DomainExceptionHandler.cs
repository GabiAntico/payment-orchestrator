using System.Globalization;
using Microsoft.AspNetCore.Diagnostics;
using Microsoft.AspNetCore.Mvc;
using PaymentOrchestrator.Application.Abstractions;
using PaymentOrchestrator.Domain.Common;

namespace PaymentOrchestrator.Api.Errors;

/// <summary>
/// Turns broken business rules, concurrency conflicts and stale revisions into problem details with a stable
/// <c>code</c>, so controllers stay thin and clients can react to each case (D-020).
/// </summary>
public sealed class DomainExceptionHandler(IProblemDetailsService problemDetailsService) : IExceptionHandler
{
    public const string ConcurrencyConflictCode = "concurrency_conflict";

    public const string StaleRevisionCode = "stale_revision";

    public async ValueTask<bool> TryHandleAsync(HttpContext httpContext, Exception exception, CancellationToken cancellationToken)
    {
        var problem = exception switch
        {
            DomainException domain => new ProblemDetails
            {
                Status = StatusCodeFor(domain.Code),
                Title = "The request breaks a business rule.",
                Detail = domain.Message,
                Extensions = { ["code"] = domain.Code },
            },
            ConcurrencyConflictException => new ProblemDetails
            {
                Status = StatusCodes.Status409Conflict,
                Title = "The resource was changed by another request at the same time.",
                Detail = "Read it again, and retry if the change still makes sense.",
                Extensions = { ["code"] = ConcurrencyConflictCode },
            },
            StaleRevisionException stale => new ProblemDetails
            {
                Status = StatusCodes.Status412PreconditionFailed,
                Title = "The resource changed since it was read.",
                Detail = string.Create(
                    CultureInfo.InvariantCulture,
                    $"It was edited from revision {stale.Expected}, and it is now at revision {stale.Current}. Nothing was saved: read it again."),
                Extensions = { ["code"] = StaleRevisionCode },
            },
            _ => null,
        };
        if (problem is null)
        {
            // Anything else is a bug: the default handler answers 500 without details.
            return false;
        }

        httpContext.Response.StatusCode = problem.Status!.Value;
        return await problemDetailsService.TryWriteAsync(
            new ProblemDetailsContext { HttpContext = httpContext, ProblemDetails = problem, Exception = exception });
    }

    /// <summary>
    /// A rule about the resource's current state (it was already captured, it expired) is a 409
    /// Conflict; any other broken rule is a 422 Unprocessable Entity.
    /// </summary>
    public static int StatusCodeFor(string code) => code switch
    {
        DomainErrorCodes.InvalidPaymentTransition
            or DomainErrorCodes.AuthorizationExpired
            or DomainErrorCodes.AuthorizationNotYetExpired
            or DomainErrorCodes.WebhookDeliveryPending
            or DomainErrorCodes.EmailTaken => StatusCodes.Status409Conflict,
        _ => StatusCodes.Status422UnprocessableEntity,
    };
}
