namespace PaymentOrchestrator.Infrastructure.Persistence;

/// <summary>The database engines the application can run on, chosen with <c>Database:Provider</c> (D-002).</summary>
public enum DatabaseProvider
{
    /// <summary>Development, tests and CI.</summary>
    SqlServer,

    /// <summary>The public demo (Neon).</summary>
    Postgres,
}
