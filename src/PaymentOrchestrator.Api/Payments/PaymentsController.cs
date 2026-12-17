using Microsoft.AspNetCore.Mvc;
using PaymentOrchestrator.Api.Authentication;
using PaymentOrchestrator.Application.Payments;
using PaymentOrchestrator.Domain.Common;
using PaymentOrchestrator.Domain.Payments;

namespace PaymentOrchestrator.Api.Payments;

[ApiController]
[Route("api/v1/payments")]
[Produces("application/json")]
public sealed class PaymentsController(PaymentService payments) : ControllerBase
{
    public const string IdempotencyKeyHeader = "Idempotency-Key";

    /// <summary>Set to <c>true</c> on a response that repeats an earlier one for the same idempotency key.</summary>
    public const string IdempotentReplayedHeader = "Idempotent-Replayed";

    public const string KeyInUseCode = "idempotency.key_in_use";
    public const string KeyReusedCode = "idempotency.key_reused";

    /// <summary>Creates a payment and authorizes it with a processor.</summary>
    /// <remarks>
    /// Send a unique <c>Idempotency-Key</c> per payment and reuse it on retries: a retry returns the same
    /// payment and never charges twice (D-019). A declined payment is created too, with status Declined.
    /// </remarks>
    [HttpPost]
    [ProducesResponseType<PaymentResponse>(StatusCodes.Status201Created)]
    [ProducesResponseType<ValidationProblemDetails>(StatusCodes.Status400BadRequest, "application/problem+json")]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status401Unauthorized, "application/problem+json")]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status409Conflict, "application/problem+json")]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status422UnprocessableEntity, "application/problem+json")]
    public async Task<ActionResult<PaymentResponse>> Create(
        [FromHeader(Name = IdempotencyKeyHeader)] string? idempotencyKey,
        CreatePaymentRequest request,
        CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(idempotencyKey) || idempotencyKey.Length > IdempotencyRecord.MaxKeyLength)
        {
            ModelState.AddModelError(
                IdempotencyKeyHeader,
                $"The {IdempotencyKeyHeader} header is required, with at most {IdempotencyRecord.MaxKeyLength} characters.");
            return ValidationProblem(ModelState);
        }

        var command = new CreatePaymentCommand(new Money(request.Amount, request.Currency), request.PaymentMethodToken);
        var result = await payments.CreateAsync(User.GetMerchantId(), idempotencyKey, command, cancellationToken);

        switch (result.Status)
        {
            case CreatePaymentStatus.Created:
                return CreatedAtAction(nameof(Get), new { id = result.Payment!.Id }, PaymentResponse.From(result.Payment));
            case CreatePaymentStatus.Replayed:
                Response.Headers[IdempotentReplayedHeader] = "true";
                return CreatedAtAction(nameof(Get), new { id = result.Payment!.Id }, PaymentResponse.From(result.Payment));
            case CreatePaymentStatus.KeyInUse:
                Response.Headers.RetryAfter = "1";
                return Problem(
                    StatusCodes.Status409Conflict,
                    KeyInUseCode,
                    "A request with this idempotency key is still being processed. Retry it later.");
            case CreatePaymentStatus.KeyReusedWithDifferentRequest:
                return Problem(
                    StatusCodes.Status422UnprocessableEntity,
                    KeyReusedCode,
                    "This idempotency key was already used for a different request. Use a new key for a new payment.");
            default:
                throw new InvalidOperationException($"Unexpected result '{result.Status}'.");
        }
    }

    /// <summary>One of the merchant's payments.</summary>
    [HttpGet("{id:guid}")]
    [ProducesResponseType<PaymentResponse>(StatusCodes.Status200OK)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status401Unauthorized, "application/problem+json")]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status404NotFound, "application/problem+json")]
    public async Task<ActionResult<PaymentResponse>> Get(Guid id, CancellationToken cancellationToken)
    {
        var payment = await payments.FindAsync(User.GetMerchantId(), id, cancellationToken);

        return payment is null ? NotFound() : PaymentResponse.From(payment);
    }

    // Problem details with a stable "code", like the domain errors (D-018).
    private ObjectResult Problem(int statusCode, string code, string title)
    {
        var problem = ProblemDetailsFactory.CreateProblemDetails(HttpContext, statusCode, title);
        problem.Extensions["code"] = code;

        return new ObjectResult(problem) { StatusCode = statusCode, ContentTypes = { "application/problem+json" } };
    }
}
