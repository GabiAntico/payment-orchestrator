using FluentValidation;
using PaymentOrchestrator.Domain.Webhooks;

namespace PaymentOrchestrator.Api.Webhooks;

/// <param name="Url">An https URL on a public host, where the payment events are delivered.</param>
public sealed record SetWebhookEndpointRequest(string Url);

public sealed class SetWebhookEndpointRequestValidator : AbstractValidator<SetWebhookEndpointRequest>
{
    public SetWebhookEndpointRequestValidator() =>
        RuleFor(request => request.Url).NotEmpty().MaximumLength(WebhookEndpoint.MaxUrlLength);
}

/// <param name="Secret">
/// Verifies the signature of every delivery (Standard Webhooks). Only in the answer that creates the
/// endpoint: store it then. To get a new one, delete the endpoint and create it again.
/// </param>
public sealed record WebhookEndpointResponse(string Url, string? Secret, DateTimeOffset CreatedAt, DateTimeOffset UpdatedAt)
{
    public static WebhookEndpointResponse From(WebhookEndpoint endpoint, bool withSecret = false) =>
        new(endpoint.Url, withSecret ? endpoint.Secret : null, endpoint.CreatedAt, endpoint.UpdatedAt);
}
