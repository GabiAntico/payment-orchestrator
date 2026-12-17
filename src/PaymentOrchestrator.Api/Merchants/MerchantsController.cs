using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using PaymentOrchestrator.Api.Authentication;
using PaymentOrchestrator.Application.Merchants;

namespace PaymentOrchestrator.Api.Merchants;

[ApiController]
[Route("api/v1/merchants")]
[Produces("application/json")]
public sealed class MerchantsController(MerchantService merchants) : ControllerBase
{
    /// <summary>Registers a merchant and issues its API key.</summary>
    /// <remarks>The API key is returned only once: store it safely. Open sign-up exists for the demo (D-016).</remarks>
    [HttpPost]
    [AllowAnonymous]
    [ProducesResponseType<RegisteredMerchantResponse>(StatusCodes.Status201Created)]
    [ProducesResponseType<ValidationProblemDetails>(StatusCodes.Status400BadRequest, "application/problem+json")]
    public async Task<ActionResult<RegisteredMerchantResponse>> Register(
        RegisterMerchantRequest request, CancellationToken cancellationToken)
    {
        var registered = await merchants.RegisterAsync(request.Name, cancellationToken);

        return CreatedAtAction(nameof(GetCurrent), null, RegisteredMerchantResponse.From(registered));
    }

    /// <summary>The merchant that owns the API key.</summary>
    [HttpGet("me")]
    [ProducesResponseType<MerchantResponse>(StatusCodes.Status200OK)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status401Unauthorized, "application/problem+json")]
    public async Task<ActionResult<MerchantResponse>> GetCurrent(CancellationToken cancellationToken)
    {
        var merchant = await merchants.FindAsync(User.GetMerchantId(), cancellationToken);

        return merchant is null ? NotFound() : MerchantResponse.From(merchant);
    }
}
