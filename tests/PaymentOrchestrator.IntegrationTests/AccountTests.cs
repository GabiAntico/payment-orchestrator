using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using Microsoft.Extensions.Time.Testing;
using PaymentOrchestrator.Api.Accounts;
using PaymentOrchestrator.Api.Authentication;
using PaymentOrchestrator.Api.Merchants;
using PaymentOrchestrator.Application.Merchants;
using PaymentOrchestrator.Domain.Common;
using PaymentOrchestrator.Domain.Merchants;
using PaymentOrchestrator.Infrastructure.Merchants;
using PaymentOrchestrator.Infrastructure.Persistence;
using Shouldly;

namespace PaymentOrchestrator.IntegrationTests;

public class AccountTests(ApiFactory factory)
{
    private const string Password = "correct horse battery";

    private static CancellationToken CancellationToken => TestContext.Current.CancellationToken;

    [Fact]
    public async Task Signing_up_registers_the_merchant_with_its_user_and_returns_the_api_key_once()
    {
        var email = NewEmail();

        var response = await SignUpAsync(factory, "  Acme Panel  ", "  " + email.ToUpperInvariant());

        response.StatusCode.ShouldBe(HttpStatusCode.Created);
        response.Headers.Location!.ToString().ShouldEndWith("/api/v1/merchants/me");
        var signedUp = await response.ReadAsync<SignedUpResponse>();
        (signedUp.MerchantName, signedUp.Email).ShouldBe(("Acme Panel", email));
        signedUp.ApiKey.ShouldStartWith("po_test_");

        // The API key is the merchant's, for its systems.
        using var system = factory.CreateClient();
        system.DefaultRequestHeaders.Add(ApiKeyAuthentication.HeaderName, signedUp.ApiKey);
        (await (await system.GetAsync("/api/v1/merchants/me", CancellationToken)).ReadAsync<MerchantResponse>()).Id.ShouldBe(signedUp.MerchantId);
    }

    [Fact]
    public async Task A_panel_user_s_token_authenticates_as_its_merchant_like_the_api_key()
    {
        var email = NewEmail();
        var signedUp = await (await SignUpAsync(factory, "Acme", email)).ReadAsync<SignedUpResponse>();
        using var system = factory.CreateClient();
        system.DefaultRequestHeaders.Add(ApiKeyAuthentication.HeaderName, signedUp.ApiKey);
        var payment = await system.CreatePaymentAsync();

        var token = await (await TokenAsync(factory, email.ToUpperInvariant(), Password)).ReadAsync<TokenResponse>();

        token.TokenType.ShouldBe("Bearer");
        (token.MerchantId, token.Email).ShouldBe((signedUp.MerchantId, email));
        using var panel = Bearer(factory, token.AccessToken);
        (await (await panel.GetAsync("/api/v1/merchants/me", CancellationToken)).ReadAsync<MerchantResponse>()).Id.ShouldBe(signedUp.MerchantId);
        (await panel.GetPaymentAsync(payment.Id)).ShouldBeSamePaymentAs(payment);
    }

    [Fact]
    public async Task A_wrong_password_and_an_unknown_email_get_the_same_answer()
    {
        var email = NewEmail();
        (await SignUpAsync(factory, "Acme", email)).EnsureSuccessStatusCode();

        var wrongPassword = await TokenAsync(factory, email, Password + "!");
        var unknownEmail = await TokenAsync(factory, NewEmail(), Password);

        await wrongPassword.ShouldBeProblemAsync(HttpStatusCode.Unauthorized, AuthController.InvalidCredentialsCode);
        await unknownEmail.ShouldBeProblemAsync(HttpStatusCode.Unauthorized, AuthController.InvalidCredentialsCode);
    }

    [Fact]
    public async Task An_email_already_in_use_is_refused_however_it_is_typed()
    {
        var email = NewEmail();
        (await SignUpAsync(factory, "Acme", email)).EnsureSuccessStatusCode();

        var again = await SignUpAsync(factory, "Other", email.ToUpperInvariant());

        await again.ShouldBeProblemAsync(HttpStatusCode.Conflict, DomainErrorCodes.EmailTaken);
    }

    [Theory]
    [InlineData("", "ana@example.com", Password)]
    [InlineData("Acme", "not-an-email", Password)]
    [InlineData("Acme", "ana@example.com", "short pass1")]
    [InlineData("Acme", "ana@example.com", "")]
    public async Task An_invalid_sign_up_is_refused(string merchantName, string email, string password)
    {
        (await SignUpAsync(factory, merchantName, email, password)).StatusCode.ShouldBe(HttpStatusCode.BadRequest);
    }

    [Fact]
    public async Task A_password_longer_than_the_limit_is_refused()
    {
        (await SignUpAsync(factory, "Acme", NewEmail(), new string('p', 129))).StatusCode.ShouldBe(HttpStatusCode.BadRequest);
    }

    [Fact]
    public async Task A_password_hashed_with_older_settings_is_hashed_again_at_sign_in()
    {
        var email = NewEmail();
        (await SignUpAsync(factory, "Acme", email)).EnsureSuccessStatusCode();
        var olderHash = new PasswordHasher<object>(Options.Create(new PasswordHasherOptions { IterationCount = 10_000 }))
            .HashPassword(new object(), Password);
        await using (var scope = factory.Services.CreateAsyncScope())
        {
            await scope.ServiceProvider.GetRequiredService<PaymentOrchestratorDbContext>().Set<PanelUser>()
                .Where(user => user.Email == email)
                .ExecuteUpdateAsync(setters => setters.SetProperty(user => user.PasswordHash, olderHash), CancellationToken);
        }

        (await TokenAsync(factory, email, Password)).StatusCode.ShouldBe(HttpStatusCode.OK);

        var storedHash = await PasswordHashAsync(email);
        storedHash.ShouldNotBe(olderHash);
        new PanelPasswordHasher().Verify(storedHash, Password).ShouldBe(PasswordCheck.Succeeded);
        (await TokenAsync(factory, email, Password)).StatusCode.ShouldBe(HttpStatusCode.OK);
    }

    [Fact]
    public async Task A_token_ends_after_an_hour()
    {
        var time = new FakeTimeProvider(new DateTimeOffset(2026, 12, 19, 12, 0, 0, TimeSpan.Zero));
        await using var api = factory.WithWebHostBuilder(builder => builder.ConfigureTestServices(services => services.AddSingleton<TimeProvider>(time)));
        var email = NewEmail();
        (await SignUpAsync(api, "Acme", email)).EnsureSuccessStatusCode();
        var token = await (await TokenAsync(api, email, Password)).ReadAsync<TokenResponse>();
        token.ExpiresAt.ShouldBe(time.GetUtcNow().AddHours(1));
        using var panel = Bearer(api, token.AccessToken);

        time.Advance(TimeSpan.FromMinutes(59));
        (await panel.GetAsync("/api/v1/merchants/me", CancellationToken)).StatusCode.ShouldBe(HttpStatusCode.OK);

        time.Advance(TimeSpan.FromMinutes(1));
        (await panel.GetAsync("/api/v1/merchants/me", CancellationToken)).StatusCode.ShouldBe(HttpStatusCode.Unauthorized);
    }

    [Fact]
    public async Task A_token_that_was_changed_or_signed_with_another_key_is_refused()
    {
        var email = NewEmail();
        (await SignUpAsync(factory, "Acme", email)).EnsureSuccessStatusCode();
        var token = (await (await TokenAsync(factory, email, Password)).ReadAsync<TokenResponse>()).AccessToken;

        // Another API instance, with a signing key of its own (made at startup in Development).
        await using var other = factory.WithWebHostBuilder(_ => { });
        var foreign = (await (await TokenAsync(other, email, Password)).ReadAsync<TokenResponse>()).AccessToken;
        var parts = token.Split('.');
        var changed = $"{parts[0]}.{parts[1]}.{(parts[2][0] == 'A' ? 'B' : 'A')}{parts[2][1..]}";

        foreach (var refused in new[] { foreign, changed, "not-a-token" })
        {
            using var panel = Bearer(factory, refused);
            var response = await panel.GetAsync("/api/v1/merchants/me", CancellationToken);
            response.StatusCode.ShouldBe(HttpStatusCode.Unauthorized);
            response.Headers.WwwAuthenticate.ShouldContain(header => header.Scheme == "Bearer");
        }
    }

    private static string NewEmail() => $"user-{Guid.NewGuid():N}@example.com";

    private async Task<string> PasswordHashAsync(string email)
    {
        await using var scope = factory.Services.CreateAsyncScope();
        return await scope.ServiceProvider.GetRequiredService<PaymentOrchestratorDbContext>().Set<PanelUser>()
            .Where(user => user.Email == email)
            .Select(user => user.PasswordHash)
            .SingleAsync(CancellationToken);
    }

    private static Task<HttpResponseMessage> SignUpAsync(
        WebApplicationFactory<Program> api, string merchantName, string email, string password = Password) =>
        api.CreateClient().PostAsJsonAsync("/api/v1/auth/sign-up", new SignUpRequest(merchantName, email, password), CancellationToken);

    private static Task<HttpResponseMessage> TokenAsync(WebApplicationFactory<Program> api, string email, string password) =>
        api.CreateClient().PostAsJsonAsync("/api/v1/auth/token", new TokenRequest(email, password), CancellationToken);

    private static HttpClient Bearer(WebApplicationFactory<Program> api, string token)
    {
        var client = api.CreateClient();
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", token);
        return client;
    }
}
