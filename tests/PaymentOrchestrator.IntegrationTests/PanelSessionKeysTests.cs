extern alias web;

using System.Net;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Shouldly;
using PanelProgram = web::Program;

namespace PaymentOrchestrator.IntegrationTests;

// The session cookie is encrypted with the panel's Data Protection keys. Kept in a directory (a volume when
// deployed), they let a session outlive the panel's instance: a restart, a new deploy, a second instance (D-044).
public sealed class PanelSessionKeysTests(ApiFactory api) : IDisposable
{
    private readonly DirectoryInfo keys = Directory.CreateTempSubdirectory("panel-keys-");
    private readonly DirectoryInfo otherKeys = Directory.CreateTempSubdirectory("panel-keys-");

    private static CancellationToken CancellationToken => TestContext.Current.CancellationToken;

    [Fact]
    public async Task A_session_outlives_the_panel_instance_that_started_it_when_the_keys_are_kept()
    {
        var session = await SignUpOnAsync(keys);

        (await OpenPaymentsAsync(keys, session)).StatusCode.ShouldBe(HttpStatusCode.OK);
    }

    [Fact]
    public async Task With_other_keys_the_session_cannot_be_read_and_the_person_signs_in_again()
    {
        var session = await SignUpOnAsync(keys);

        var response = await OpenPaymentsAsync(otherKeys, session);

        response.StatusCode.ShouldBe(HttpStatusCode.Redirect);
        response.RedirectTarget().ShouldStartWith("/sign-in");
    }

    public void Dispose()
    {
        keys.Delete(recursive: true);
        otherKeys.Delete(recursive: true);
    }

    // Signs up on a panel instance that is then stopped, and returns its session cookie.
    private async Task<string> SignUpOnAsync(DirectoryInfo keysDirectory)
    {
        await using var panel = new PanelFactory(api);
        await using var instance = WithKeys(panel, keysDirectory);
        var page = await instance.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false })
            .SignUpAsync(PanelPages.NewEmail());
        page.StatusCode.ShouldBe(HttpStatusCode.OK);
        return string.Join("; ", page.Headers.GetValues("Set-Cookie")
            .Where(cookie => cookie.StartsWith(PanelPages.SessionCookie, StringComparison.Ordinal))
            .Select(cookie => cookie.Split(';')[0]));
    }

    // Opens the payments on a new panel instance, with the session cookie.
    private async Task<HttpResponseMessage> OpenPaymentsAsync(DirectoryInfo keysDirectory, string session)
    {
        await using var panel = new PanelFactory(api);
        await using var instance = WithKeys(panel, keysDirectory);
        using var request = new HttpRequestMessage(HttpMethod.Get, "/payments");
        request.Headers.Add("Cookie", session);
        return await instance.Server.CreateClient().SendAsync(request, CancellationToken);
    }

    // A panel instance that keeps its keys in the directory.
    private static WebApplicationFactory<PanelProgram> WithKeys(PanelFactory panel, DirectoryInfo keysDirectory) =>
        panel.WithWebHostBuilder(builder => builder.UseSetting(PanelProgram.KeysDirectoryKey, keysDirectory.FullName));
}
