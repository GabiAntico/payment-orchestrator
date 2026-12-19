using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using PaymentOrchestrator.Api.Authentication;
using PaymentOrchestrator.Application.Merchants;

namespace PaymentOrchestrator.Api.Accounts;

/// <summary>The panel's accounts (D-037): people sign in with an email and a password; systems keep the API key.</summary>
[ApiController]
[Route("api/v1/auth")]
[Produces("application/json")]
public sealed class AuthController(AccountService accounts, PanelTokenIssuer tokens) : ControllerBase
{
    public const string InvalidCredentialsCode = "auth.invalid_credentials";

    /// <summary>Registers a merchant with its first panel user, and issues the merchant's API key.</summary>
    /// <remarks>The API key is returned only once: store it safely. An email already in use gets <c>409</c> (<c>account.email_taken</c>).</remarks>
    [HttpPost("sign-up")]
    [AllowAnonymous]
    [ProducesResponseType<SignedUpResponse>(StatusCodes.Status201Created)]
    [ProducesResponseType<ValidationProblemDetails>(StatusCodes.Status400BadRequest, "application/problem+json")]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status409Conflict, "application/problem+json")]
    public async Task<ActionResult<SignedUpResponse>> SignUp(SignUpRequest request, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        var signedUp = await accounts.SignUpAsync(request.MerchantName, request.Email, request.Password, cancellationToken);

        return Created("/api/v1/merchants/me", SignedUpResponse.From(signedUp));
    }

    /// <summary>Signs a panel user in: an access token for the rest of the API.</summary>
    /// <remarks>
    /// A wrong email and a wrong password get the same <c>401</c> (<c>auth.invalid_credentials</c>), so the
    /// answer never tells whether an email has an account. Calls are rate limited per IP address.
    /// </remarks>
    [HttpPost("token")]
    [AllowAnonymous]
    [ProducesResponseType<TokenResponse>(StatusCodes.Status200OK)]
    [ProducesResponseType<ValidationProblemDetails>(StatusCodes.Status400BadRequest, "application/problem+json")]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status401Unauthorized, "application/problem+json")]
    public async Task<ActionResult<TokenResponse>> Token(TokenRequest request, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        var user = await accounts.SignInAsync(request.Email, request.Password, cancellationToken);
        if (user is null)
        {
            var problem = ProblemDetailsFactory.CreateProblemDetails(HttpContext, StatusCodes.Status401Unauthorized, "The email or the password is wrong.");
            problem.Extensions["code"] = InvalidCredentialsCode;
            return new ObjectResult(problem) { StatusCode = StatusCodes.Status401Unauthorized, ContentTypes = { "application/problem+json" } };
        }

        return TokenResponse.From(tokens.Issue(user), user);
    }
}
