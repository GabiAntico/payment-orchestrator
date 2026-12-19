using PaymentOrchestrator.Application.Merchants;
using PaymentOrchestrator.Infrastructure.Merchants;
using Shouldly;

namespace PaymentOrchestrator.UnitTests.Infrastructure;

public class PanelPasswordHasherTests
{
    private const string Password = "correct horse battery";

    private readonly PanelPasswordHasher hasher = new();

    [Fact]
    public void A_hash_verifies_its_password_and_no_other()
    {
        var hash = hasher.Hash(Password);

        hash.ShouldNotContain(Password);
        hasher.Verify(hash, Password).ShouldBe(PasswordCheck.Succeeded);
        hasher.Verify(hash, Password + "!").ShouldBe(PasswordCheck.Failed);
        hasher.Verify(hash, Password.ToUpperInvariant()).ShouldBe(PasswordCheck.Failed);
    }

    [Fact]
    public void The_same_password_hashes_differently_each_time()
    {
        // A random salt per hash: equal passwords cannot be spotted in the table.
        hasher.Hash(Password).ShouldNotBe(hasher.Hash(Password));
    }

    [Fact]
    public void Without_a_hash_every_password_fails()
    {
        hasher.Verify(null, Password).ShouldBe(PasswordCheck.Failed);
        hasher.Verify(null, string.Empty).ShouldBe(PasswordCheck.Failed);
    }

    [Fact]
    public void A_hash_that_is_not_one_fails_instead_of_throwing()
    {
        hasher.Verify("not a hash", Password).ShouldBe(PasswordCheck.Failed);
    }
}
