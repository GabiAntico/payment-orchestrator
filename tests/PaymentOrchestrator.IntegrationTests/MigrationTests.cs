using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using PaymentOrchestrator.Domain.Payments;
using Shouldly;

namespace PaymentOrchestrator.IntegrationTests;

// The other tests start from an empty database, so they never see what a migration does to the rows of an older version.
public class MigrationTests(ApiFactory factory)
{
    private static readonly DateTimeOffset Authorized = new(2031, 3, 5, 12, 30, 0, TimeSpan.Zero);

    private static CancellationToken CancellationToken => TestContext.Current.CancellationToken;

    [Fact]
    public async Task An_authorization_made_before_the_expiry_was_stored_keeps_its_7_days()
    {
        await using var context = factory.NewDatabase();
        var migrator = context.GetService<IMigrator>();
        await migrator.MigrateAsync("AddPaymentReference", CancellationToken);
        var (merchant, authorized, declined) = (Guid.CreateVersion7(), Guid.CreateVersion7(), Guid.CreateVersion7());
        await context.Database.ExecuteSqlAsync(
            $"""
            INSERT INTO "Merchants" ("Id", "Name", "ApiKeyHash", "ApiKeyHint", "CreatedAt")
            VALUES ({merchant}, 'Shop', {new string('0', 64)}, 'hint', {Authorized})
            """,
            CancellationToken);
        await InsertAsync(context, authorized, merchant, "Authorized", Authorized);
        await InsertAsync(context, declined, merchant, "Declined", null);

        await migrator.MigrateAsync(cancellationToken: CancellationToken);

        var payments = await context.Set<Payment>().AsNoTracking().ToDictionaryAsync(payment => payment.Id, CancellationToken);
        payments[authorized].AuthorizationExpiresAt.ShouldBe(Authorized.AddDays(7));
        payments[declined].AuthorizationExpiresAt.ShouldBeNull();
        await context.Database.EnsureDeletedAsync(CancellationToken);
    }

    private static Task InsertAsync(DbContext context, Guid id, Guid merchant, string status, DateTimeOffset? authorizedAt) =>
        context.Database.ExecuteSqlAsync(
            $"""
            INSERT INTO "Payments"
                ("Id", "MerchantId", "Amount", "Currency", "RefundedAmount", "RefundedCurrency", "PaymentMethodToken", "Status",
                 "LastEventNumber", "Version", "CreatedAt", "UpdatedAt", "AuthorizedAt")
            VALUES ({id}, {merchant}, 1050, 840, 0, 840, 'tok_approved', {status}, 1, 1, {Authorized}, {Authorized}, {authorizedAt})
            """,
            CancellationToken);
}
