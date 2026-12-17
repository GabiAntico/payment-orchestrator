using FluentValidation;
using PaymentOrchestrator.Domain.Merchants;

namespace PaymentOrchestrator.Api.Merchants;

public sealed record RegisterMerchantRequest(string Name);

public sealed class RegisterMerchantRequestValidator : AbstractValidator<RegisterMerchantRequest>
{
    public RegisterMerchantRequestValidator() =>
        RuleFor(request => request.Name).NotEmpty().MaximumLength(Merchant.MaxNameLength);
}

/// <param name="ApiKey">Shown only in this response: store it safely. Only its hash is kept.</param>
public sealed record RegisteredMerchantResponse(Guid Id, string Name, string ApiKey, DateTimeOffset CreatedAt)
{
    public static RegisteredMerchantResponse From(RegisteredMerchant registered) =>
        new(registered.Merchant.Id, registered.Merchant.Name, registered.ApiKey, registered.Merchant.CreatedAt);
}

/// <param name="ApiKeyHint">The first characters of the merchant's API key, to tell keys apart.</param>
public sealed record MerchantResponse(Guid Id, string Name, string ApiKeyHint, DateTimeOffset CreatedAt)
{
    public static MerchantResponse From(Merchant merchant) =>
        new(merchant.Id, merchant.Name, merchant.ApiKeyHint, merchant.CreatedAt);
}
