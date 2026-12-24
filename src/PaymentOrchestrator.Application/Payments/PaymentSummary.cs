using PaymentOrchestrator.Domain.Common;
using PaymentOrchestrator.Domain.Payments;

namespace PaymentOrchestrator.Application.Payments;

/// <summary>
/// Which of the merchant's payments to list. Null filters nothing; <see cref="From"/> and <see cref="To"/> are
/// days of creation (UTC), both included. <see cref="Reference"/> matches exactly.
/// </summary>
public sealed record PaymentFilter(
    PaymentStatus? Status, string? Processor, DateOnly? From, DateOnly? To, string? Reference = null);

/// <summary>
/// A payment as a list shows it: read from the payment's own row, without its attempts, refunds or events
/// (D-038). The payment's detail has them.
/// </summary>
public sealed record PaymentSummary(
    Guid Id,
    string? Reference,
    Money Amount,
    PaymentStatus Status,
    string? StatusReason,
    string? Processor,
    Money RefundedAmount,
    DateTimeOffset CreatedAt,
    DateTimeOffset UpdatedAt);
