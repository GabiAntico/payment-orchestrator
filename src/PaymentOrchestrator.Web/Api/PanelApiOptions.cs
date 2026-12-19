namespace PaymentOrchestrator.Web.Api;

/// <summary>Where the panel finds the API, and how it pages through it.</summary>
public sealed class PanelApiOptions
{
    public const string SectionName = "PanelApi";

    /// <summary>The API's root URL, for example <c>http://api:8080/</c> in Docker Compose.</summary>
    public Uri? BaseUrl { get; set; }

    /// <summary>Payments per page of the list: 1 to 100, as the API allows.</summary>
    public int PageSize { get; set; } = 20;

    public bool IsValid => BaseUrl is { IsAbsoluteUri: true } && PageSize is >= 1 and <= 100;
}
