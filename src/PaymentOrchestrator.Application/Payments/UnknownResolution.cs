namespace PaymentOrchestrator.Application.Payments;

/// <summary>What a status query did to an Unknown payment (D-027).</summary>
public enum UnknownResolution
{
    /// <summary>It is no longer Unknown: resolved meanwhile, by another run or another instance.</summary>
    NotNeeded = 1,

    /// <summary>The processor could not tell yet: asked again at the next run.</summary>
    StillUnknown,

    Authorized,

    Declined,

    /// <summary>The processor never processed it: nothing was charged.</summary>
    Failed,
}
