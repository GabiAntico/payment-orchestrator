using PaymentOrchestrator.Application.Abstractions;
using PaymentOrchestrator.Domain.Common;
using PaymentOrchestrator.Domain.Merchants;

namespace PaymentOrchestrator.Application.Merchants;

/// <summary>The panel's accounts: sign-up and sign-in with an email and a password (D-037).</summary>
public sealed class AccountService(
    IMerchantRepository merchants,
    IPanelUserRepository users,
    IPasswordHasher hasher,
    IUnitOfWork unitOfWork,
    TimeProvider timeProvider)
{
    /// <summary>Registers a merchant together with its first panel user, in one transaction.</summary>
    /// <exception cref="DomainException"><see cref="DomainErrorCodes.EmailTaken"/>: another account has this email.</exception>
    public async Task<SignedUp> SignUpAsync(string merchantName, string email, string password, CancellationToken cancellationToken)
    {
        var now = timeProvider.GetUtcNow();
        var registered = Merchant.Register(merchantName, now);
        var user = PanelUser.Create(registered.Merchant.Id, email, hasher.Hash(password), now);
        if (await users.EmailExistsAsync(user.Email, cancellationToken))
        {
            throw EmailTaken();
        }

        merchants.Add(registered.Merchant);
        users.Add(user);
        try
        {
            await unitOfWork.SaveChangesAsync(cancellationToken);
        }
        catch (UniqueConstraintViolationException)
        {
            // The same email, signed up at the same moment by another request.
            throw EmailTaken();
        }

        return new SignedUp(registered, user);
    }

    /// <summary>The user with this email and password; null when either is wrong, without telling which.</summary>
    public async Task<PanelUser?> SignInAsync(string email, string password, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(email);
        var user = await users.FindByEmailAsync(PanelUser.NormalizeEmail(email), cancellationToken);
        var check = hasher.Verify(user?.PasswordHash, password);
        if (user is null || check == PasswordCheck.Failed)
        {
            return null;
        }

        if (check == PasswordCheck.SucceededRehashNeeded)
        {
            user.UpgradePasswordHash(hasher.Hash(password));
            await unitOfWork.SaveChangesAsync(cancellationToken);
        }

        return user;
    }

    private static DomainException EmailTaken() =>
        new(DomainErrorCodes.EmailTaken, "Another account already uses this email.");
}

/// <summary>A new merchant and its first panel user. The API key is in clear only here.</summary>
public sealed record SignedUp(RegisteredMerchant Merchant, PanelUser User);
