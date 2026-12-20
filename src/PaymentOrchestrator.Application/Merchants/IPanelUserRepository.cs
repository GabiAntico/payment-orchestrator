using PaymentOrchestrator.Domain.Merchants;

namespace PaymentOrchestrator.Application.Merchants;

public interface IPanelUserRepository
{
    void Add(PanelUser user);

    /// <summary>The user with this email (already normalized), tracked so a stronger hash can be saved.</summary>
    Task<PanelUser?> FindByEmailAsync(string email, CancellationToken cancellationToken);

    Task<bool> EmailExistsAsync(string email, CancellationToken cancellationToken);
}
