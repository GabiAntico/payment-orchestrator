using PaymentOrchestrator.Api.Errors;
using PaymentOrchestrator.Domain.Common;
using Shouldly;

namespace PaymentOrchestrator.UnitTests.Api;

public class DomainExceptionHandlerTests
{
    [Theory]
    [InlineData(DomainErrorCodes.InvalidPaymentTransition, 409)]
    [InlineData(DomainErrorCodes.AuthorizationExpired, 409)]
    [InlineData(DomainErrorCodes.AuthorizationNotYetExpired, 409)]
    [InlineData(DomainErrorCodes.RefundExceedsCapturedAmount, 422)]
    [InlineData(DomainErrorCodes.CurrencyMismatch, 422)]
    [InlineData(DomainErrorCodes.InvalidPaymentAmount, 422)]
    [InlineData(DomainErrorCodes.NegativeAmount, 422)]
    public void State_conflicts_are_409_and_other_broken_rules_422(string code, int status) =>
        DomainExceptionHandler.StatusCodeFor(code).ShouldBe(status);
}
