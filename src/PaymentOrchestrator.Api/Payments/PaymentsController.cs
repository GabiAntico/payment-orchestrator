using System.ComponentModel.DataAnnotations;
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
    public const string ProcessorUnavailableCode = "processor_unavailable";
    public const int MaxPageSize = 100;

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
        if (!IdempotencyRecord.IsValidKey(idempotencyKey))
        {
            return InvalidIdempotencyKey();
        }

        var command = new CreatePaymentCommand(
            new Money(request.Amount, request.Currency), request.PaymentMethodToken, request.Reference);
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

    /// <summary>The merchant's payments, newest first.</summary>
    /// <remarks>
    /// Each item is the payment without its attempts; read one payment for those. Filter by <c>status</c>,
    /// <c>processor</c>, your <c>reference</c> (exact), and days of creation <c>from</c> and <c>to</c> (UTC,
    /// inclusive, <c>yyyy-MM-dd</c>). Page
    /// with <c>after</c>: the <c>nextAfter</c> of the previous page.
    /// </remarks>
    [HttpGet]
    [ProducesResponseType<PaymentPage>(StatusCodes.Status200OK)]
    [ProducesResponseType<ValidationProblemDetails>(StatusCodes.Status400BadRequest, "application/problem+json")]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status401Unauthorized, "application/problem+json")]
    public async Task<ActionResult<PaymentPage>> List(
        [FromQuery] PaymentStatus? status,
        [FromQuery, StringLength(Payment.MaxProcessorLength)] string? processor,
        [FromQuery, StringLength(Payment.MaxReferenceLength)] string? reference,
        [FromQuery] DateOnly? from,
        [FromQuery] DateOnly? to,
        [FromQuery] Guid? after,
        [FromQuery, Range(1, MaxPageSize)] int limit = 20,
        CancellationToken cancellationToken = default)
    {
        if (from > to)
        {
            ModelState.AddModelError(nameof(to), "The last day cannot be before the first one.");
            return ValidationProblem(ModelState);
        }

        // One more than asked: if it comes, there is a next page.
        var found = await payments.ListAsync(
            User.GetMerchantId(), new PaymentFilter(status, processor, from, to, reference), after, limit + 1, cancellationToken);
        var items = found.Take(limit).Select(PaymentSummaryResponse.From).ToList();

        return new PaymentPage(items, found.Count > limit ? items[^1].Id : null);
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

    /// <summary>The payment's status changes, oldest first.</summary>
    /// <remarks>
    /// Each change is saved with its event in one transaction, so the list is complete from the first change
    /// on (D-028). Payments changed before events existed only list their later changes.
    /// </remarks>
    [HttpGet("{id:guid}/events")]
    [ProducesResponseType<IReadOnlyList<PaymentEventPayload>>(StatusCodes.Status200OK)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status401Unauthorized, "application/problem+json")]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status404NotFound, "application/problem+json")]
    public async Task<ActionResult<IReadOnlyList<PaymentEventPayload>>> Events(Guid id, CancellationToken cancellationToken)
    {
        var events = await payments.FindEventsAsync(User.GetMerchantId(), id, cancellationToken);

        return events is null ? NotFound() : events.Select(PaymentEventPayload.From).ToList();
    }

    /// <summary>Collects the whole authorized amount.</summary>
    /// <remarks>Only an Authorized payment whose authorization has not expired (7 days) can be captured.</remarks>
    [HttpPost("{id:guid}/capture")]
    [ProducesResponseType<PaymentResponse>(StatusCodes.Status200OK)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status401Unauthorized, "application/problem+json")]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status404NotFound, "application/problem+json")]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status409Conflict, "application/problem+json")]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status503ServiceUnavailable, "application/problem+json")]
    public async Task<ActionResult<PaymentResponse>> Capture(Guid id, CancellationToken cancellationToken) =>
        ToResponse(await payments.CaptureAsync(User.GetMerchantId(), id, cancellationToken));

    /// <summary>Releases the authorized amount without collecting it.</summary>
    /// <remarks>Only an Authorized payment can be voided.</remarks>
    [HttpPost("{id:guid}/void")]
    [ProducesResponseType<PaymentResponse>(StatusCodes.Status200OK)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status401Unauthorized, "application/problem+json")]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status404NotFound, "application/problem+json")]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status409Conflict, "application/problem+json")]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status503ServiceUnavailable, "application/problem+json")]
    public async Task<ActionResult<PaymentResponse>> Void(Guid id, CancellationToken cancellationToken) =>
        ToResponse(await payments.VoidAsync(User.GetMerchantId(), id, cancellationToken));

    /// <summary>Returns part or all of a captured payment to the customer.</summary>
    /// <remarks>
    /// Refunds can be partial; together they never exceed the captured amount. Send a unique
    /// <c>Idempotency-Key</c> per refund and reuse it on retries: a retry never refunds twice (D-021).
    /// </remarks>
    [HttpPost("{id:guid}/refunds")]
    [ProducesResponseType<RefundResponse>(StatusCodes.Status201Created)]
    [ProducesResponseType<ValidationProblemDetails>(StatusCodes.Status400BadRequest, "application/problem+json")]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status401Unauthorized, "application/problem+json")]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status404NotFound, "application/problem+json")]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status409Conflict, "application/problem+json")]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status422UnprocessableEntity, "application/problem+json")]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status503ServiceUnavailable, "application/problem+json")]
    public async Task<ActionResult<RefundResponse>> Refund(
        Guid id,
        [FromHeader(Name = IdempotencyKeyHeader)] string? idempotencyKey,
        RefundPaymentRequest request,
        CancellationToken cancellationToken)
    {
        if (!IdempotencyRecord.IsValidKey(idempotencyKey))
        {
            return InvalidIdempotencyKey();
        }

        var command = new RefundPaymentCommand(id, new Money(request.Amount, request.Currency));
        var result = await payments.RefundAsync(User.GetMerchantId(), idempotencyKey, command, cancellationToken);

        switch (result.Status)
        {
            case RefundPaymentStatus.Created:
                return CreatedAtAction(
                    nameof(GetRefund), new { id, refundId = result.Refund!.Id }, RefundResponse.From(result.Payment!, result.Refund));
            case RefundPaymentStatus.Replayed:
                Response.Headers[IdempotentReplayedHeader] = "true";
                return CreatedAtAction(
                    nameof(GetRefund), new { id, refundId = result.Refund!.Id }, RefundResponse.From(result.Payment!, result.Refund));
            case RefundPaymentStatus.NotFound:
                return NotFound();
            case RefundPaymentStatus.KeyInUse:
                Response.Headers.RetryAfter = "1";
                return Problem(
                    StatusCodes.Status409Conflict,
                    KeyInUseCode,
                    "A request with this idempotency key is being processed. Retry it later.");
            case RefundPaymentStatus.KeyReusedWithDifferentRequest:
                return Problem(
                    StatusCodes.Status422UnprocessableEntity,
                    KeyReusedCode,
                    "This idempotency key was already used for a different request. Use a new key for a new refund.");
            case RefundPaymentStatus.ProcessorUnavailable:
                Response.Headers.RetryAfter = "5";
                return Problem(
                    StatusCodes.Status503ServiceUnavailable,
                    ProcessorUnavailableCode,
                    "The processor did not confirm the refund. Nothing changed: retry it with the same idempotency key.");
            default:
                throw new InvalidOperationException($"Unexpected result '{result.Status}'.");
        }
    }

    /// <summary>One refund of one of the merchant's payments.</summary>
    [HttpGet("{id:guid}/refunds/{refundId:guid}")]
    [ProducesResponseType<RefundResponse>(StatusCodes.Status200OK)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status401Unauthorized, "application/problem+json")]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status404NotFound, "application/problem+json")]
    public async Task<ActionResult<RefundResponse>> GetRefund(Guid id, Guid refundId, CancellationToken cancellationToken)
    {
        var payment = await payments.FindAsync(User.GetMerchantId(), id, cancellationToken);
        var refund = payment?.Refunds.FirstOrDefault(refund => refund.Id == refundId);

        return refund is null ? NotFound() : RefundResponse.From(payment!, refund);
    }

    private ActionResult InvalidIdempotencyKey()
    {
        ModelState.AddModelError(
            IdempotencyKeyHeader,
            $"The {IdempotencyKeyHeader} header is required: 1 to {IdempotencyRecord.MaxKeyLength} visible ASCII characters, such as a UUID.");
        return ValidationProblem(ModelState);
    }

    // Broken rules (409/422) and concurrency conflicts (409) are answered by DomainExceptionHandler.
    private ActionResult<PaymentResponse> ToResponse(PaymentOperationResult result)
    {
        switch (result.Status)
        {
            case PaymentOperationStatus.Done:
                return PaymentResponse.From(result.Payment!);
            case PaymentOperationStatus.NotFound:
                return NotFound();
            case PaymentOperationStatus.ProcessorUnavailable:
                Response.Headers.RetryAfter = "5";
                return Problem(
                    StatusCodes.Status503ServiceUnavailable,
                    ProcessorUnavailableCode,
                    "The processor did not confirm the operation. Nothing changed: retry it.");
            default:
                throw new InvalidOperationException($"Unexpected result '{result.Status}'.");
        }
    }

    // Problem details with a stable "code", like the domain errors (D-018).
    private ObjectResult Problem(int statusCode, string code, string title)
    {
        var problem = ProblemDetailsFactory.CreateProblemDetails(HttpContext, statusCode, title);
        problem.Extensions["code"] = code;

        return new ObjectResult(problem) { StatusCode = statusCode, ContentTypes = { "application/problem+json" } };
    }
}
