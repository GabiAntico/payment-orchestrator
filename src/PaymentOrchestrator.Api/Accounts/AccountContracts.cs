using FluentValidation;
using PaymentOrchestrator.Api.Authentication;
using PaymentOrchestrator.Application.Merchants;
using PaymentOrchestrator.Domain.Merchants;

namespace PaymentOrchestrator.Api.Accounts;

/// <param name="MerchantName">The business, as with <c>POST /api/v1/merchants</c>.</param>
/// <param name="Email">The panel user's email, to sign in with. One account per email.</param>
/// <param name="Password">12 to 128 characters.</param>
public sealed record SignUpRequest(string MerchantName, string Email, string Password);

public sealed class SignUpRequestValidator : AbstractValidator<SignUpRequest>
{
    public SignUpRequestValidator()
    {
        RuleFor(request => request.MerchantName).NotEmpty().MaximumLength(Merchant.MaxNameLength);
        RuleFor(request => request.Email).NotEmpty().MaximumLength(PanelUser.MaxEmailLength).EmailAddress();
        RuleFor(request => request.Password).NotEmpty().Length(PanelUser.MinPasswordLength, PanelUser.MaxPasswordLength);
    }
}

/// <param name="ApiKey">The merchant's API key, for its systems. Shown only in this response: store it safely.</param>
public sealed record SignedUpResponse(Guid MerchantId, string MerchantName, string Email, string ApiKey, DateTimeOffset CreatedAt)
{
    public static SignedUpResponse From(SignedUp signedUp)
    {
        ArgumentNullException.ThrowIfNull(signedUp);
        var merchant = signedUp.Merchant.Merchant;
        return new(merchant.Id, merchant.Name, signedUp.User.Email, signedUp.Merchant.ApiKey, merchant.CreatedAt);
    }
}

public sealed record TokenRequest(string Email, string Password);

public sealed class TokenRequestValidator : AbstractValidator<TokenRequest>
{
    public TokenRequestValidator()
    {
        RuleFor(request => request.Email).NotEmpty().MaximumLength(PanelUser.MaxEmailLength);
        RuleFor(request => request.Password).NotEmpty().MaximumLength(PanelUser.MaxPasswordLength);
    }
}

/// <param name="AccessToken">Send it as <c>Authorization: Bearer {accessToken}</c> on every other call.</param>
/// <param name="TokenType">Always <c>Bearer</c>.</param>
/// <param name="ExpiresAt">After it, sign in again: there are no refresh tokens.</param>
public sealed record TokenResponse(string AccessToken, string TokenType, DateTimeOffset ExpiresAt, Guid MerchantId, string Email)
{
    public static TokenResponse From(PanelToken token, PanelUser user)
    {
        ArgumentNullException.ThrowIfNull(token);
        ArgumentNullException.ThrowIfNull(user);
        return new(token.AccessToken, "Bearer", token.ExpiresAt, user.MerchantId, user.Email);
    }
}
