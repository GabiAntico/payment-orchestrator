namespace PaymentOrchestrator.Web.Session;

public static class ReturnUrls
{
    /// <summary>
    /// The URL to go back to after signing in, if it is a path of the panel; the fallback otherwise. A link
    /// like <c>/sign-in?returnUrl=https://evil.example</c> must not send a person to another site.
    /// </summary>
    public static string LocalOr(string? url, string fallback) =>
        url is ['/', not '/' and not '\\', ..] or "/" ? url : fallback;
}
