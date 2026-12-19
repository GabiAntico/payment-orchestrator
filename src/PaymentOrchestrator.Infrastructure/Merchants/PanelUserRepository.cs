using Microsoft.EntityFrameworkCore;
using PaymentOrchestrator.Application.Merchants;
using PaymentOrchestrator.Domain.Merchants;
using PaymentOrchestrator.Infrastructure.Persistence;

namespace PaymentOrchestrator.Infrastructure.Merchants;

internal sealed class PanelUserRepository(PaymentOrchestratorDbContext context) : IPanelUserRepository
{
    public void Add(PanelUser user) => context.Set<PanelUser>().Add(user);

    public Task<PanelUser?> FindByEmailAsync(string email, CancellationToken cancellationToken) =>
        context.Set<PanelUser>().FirstOrDefaultAsync(user => user.Email == email, cancellationToken);

    public Task<bool> EmailExistsAsync(string email, CancellationToken cancellationToken) =>
        context.Set<PanelUser>().AnyAsync(user => user.Email == email, cancellationToken);
}
