using System.Net;
using System.Net.Http.Json;
using Microsoft.AspNetCore.Mvc;
using PaymentOrchestrator.Api.Errors;
using PaymentOrchestrator.Api.Routing;
using PaymentOrchestrator.Domain.Common;
using Shouldly;

namespace PaymentOrchestrator.IntegrationTests;

public class RoutingRulesTests(ApiFactory factory)
{
    private const string Path = "/api/v1/routing-rules";

    private static CancellationToken CancellationToken => TestContext.Current.CancellationToken;

    // Large USD payments to the reliable processors; ARS to bravo.
    private static readonly RoutingRuleDto BigUsd = new(Currency.USD, 50_000, null, ["bravo", "charlie"]);
    private static readonly RoutingRuleDto Ars = new(Currency.ARS, null, null, ["bravo"]);

    [Fact]
    public async Task A_merchant_without_rules_gets_an_empty_list()
    {
        var client = await factory.MerchantClientAsync();

        var rules = await (await client.GetAsync(Path, CancellationToken)).ReadAsync<RoutingRulesResponse>();

        rules.Rules.ShouldBeEmpty();
        rules.UpdatedAt.ShouldBeNull();
    }

    [Fact]
    public async Task Rules_are_saved_in_order_and_route_new_payments()
    {
        var client = await factory.MerchantClientAsync();

        var saved = await PutAsync(client, BigUsd, Ars);

        saved.StatusCode.ShouldBe(HttpStatusCode.OK);
        var rules = await (await client.GetAsync(Path, CancellationToken)).ReadAsync<RoutingRulesResponse>();
        rules.Rules.Select(Describe).ShouldBe([Describe(BigUsd), Describe(Ars)]);
        rules.UpdatedAt.ShouldNotBeNull();

        (await CreateAsync(client, 100_000, Currency.USD)).ShouldBe("bravo");
        (await CreateAsync(client, 50_000, Currency.USD)).ShouldBe("bravo");
        (await CreateAsync(client, 49_999, Currency.USD)).ShouldBe("alpha"); // No rule matches: the default.
        (await CreateAsync(client, 1050, Currency.ARS)).ShouldBe("bravo");
    }

    [Fact]
    public async Task An_empty_list_goes_back_to_the_default_route()
    {
        var client = await factory.MerchantClientAsync();
        (await PutAsync(client, Ars)).EnsureSuccessStatusCode();

        (await PutAsync(client)).EnsureSuccessStatusCode();

        (await (await client.GetAsync(Path, CancellationToken)).ReadAsync<RoutingRulesResponse>()).Rules.ShouldBeEmpty();
        (await CreateAsync(client, 1050, Currency.ARS)).ShouldBe("alpha");
    }

    [Fact]
    public async Task Rules_belong_to_their_merchant()
    {
        var owner = await factory.MerchantClientAsync();
        (await PutAsync(owner, Ars)).EnsureSuccessStatusCode();
        var other = await factory.MerchantClientAsync();

        (await CreateAsync(other, 1050, Currency.ARS)).ShouldBe("alpha");
        (await (await other.GetAsync(Path, CancellationToken)).ReadAsync<RoutingRulesResponse>()).Rules.ShouldBeEmpty();
    }

    [Theory]
    [MemberData(nameof(BrokenRules))]
    public async Task A_broken_rule_is_rejected_and_the_saved_rules_stay(RoutingRuleDto rule, string code)
    {
        var client = await factory.MerchantClientAsync();
        (await PutAsync(client, Ars)).EnsureSuccessStatusCode();

        var response = await PutAsync(client, BigUsd, rule);

        await response.ShouldBeProblemAsync(HttpStatusCode.UnprocessableEntity, code);
        (await (await client.GetAsync(Path, CancellationToken)).ReadAsync<RoutingRulesResponse>())
            .Rules.Select(Describe).ShouldBe([Describe(Ars)]);
    }

    public static TheoryData<RoutingRuleDto, string> BrokenRules => new()
    {
        { new(Currency.USD, null, null, ["delta"]), DomainErrorCodes.UnknownProcessor },
        { new(Currency.ARS, null, null, ["charlie"]), DomainErrorCodes.ProcessorDoesNotAcceptCurrency },
        { new(null, 1000, null, ["alpha"]), DomainErrorCodes.AmountRangeNeedsCurrency },
        { new(Currency.USD, 2000, 1000, ["alpha"]), DomainErrorCodes.InvalidAmountRange },
        { new(Currency.USD, null, null, ["alpha", "alpha"]), DomainErrorCodes.InvalidRoutingProcessors },
    };

    [Fact]
    public async Task Malformed_requests_are_rejected()
    {
        var client = await factory.MerchantClientAsync();
        var tooMany = Enumerable.Repeat(Ars, 21).ToArray();

        (await PutAsync(client, tooMany)).StatusCode.ShouldBe(HttpStatusCode.BadRequest);
        (await PutAsync(client, new RoutingRuleDto(Currency.USD, null, null, []))).StatusCode.ShouldBe(HttpStatusCode.BadRequest);
        (await factory.CreateClient().GetAsync(Path, CancellationToken)).StatusCode.ShouldBe(HttpStatusCode.Unauthorized);
    }

    [Fact]
    public async Task Concurrent_replacements_never_mix_two_rule_sets()
    {
        var client = await factory.MerchantClientAsync();

        var responses = await Task.WhenAll(PutAsync(client, BigUsd, Ars), PutAsync(client, Ars));

        responses.ShouldContain(response => response.StatusCode == HttpStatusCode.OK);
        foreach (var conflict in responses.Where(response => response.StatusCode != HttpStatusCode.OK))
        {
            await conflict.ShouldBeProblemAsync(HttpStatusCode.Conflict, DomainExceptionHandler.ConcurrencyConflictCode);
        }

        var saved = string.Join(" / ", (await (await client.GetAsync(Path, CancellationToken)).ReadAsync<RoutingRulesResponse>()).Rules.Select(Describe));
        saved.ShouldBeOneOf($"{Describe(BigUsd)} / {Describe(Ars)}", Describe(Ars));
    }

    [Fact]
    public async Task The_rules_revision_is_their_etag_and_grows_with_every_save()
    {
        var client = await factory.MerchantClientAsync();

        (await ETagAsync(client)).ShouldBe("\"0\"");
        var first = await PutAsync(client, "\"0\"", Ars);
        first.StatusCode.ShouldBe(HttpStatusCode.OK);
        first.Headers.ETag?.Tag.ShouldBe("\"1\"");
        (await ETagAsync(client)).ShouldBe("\"1\"");

        var second = await PutAsync(client, "\"1\"", BigUsd);
        second.StatusCode.ShouldBe(HttpStatusCode.OK);
        second.Headers.ETag?.Tag.ShouldBe("\"2\"");
        (await PutAsync(client, "\"2\"")).Headers.ETag?.Tag.ShouldBe("\"3\""); // Back to the default is a save too.
    }

    [Fact]
    public async Task Rules_edited_from_an_old_revision_are_refused_and_the_newer_ones_stay()
    {
        var client = await factory.MerchantClientAsync();
        var read = await ETagAsync(client);
        (await PutAsync(client, read, Ars)).EnsureSuccessStatusCode(); // Someone else saves first.

        var stale = await PutAsync(client, read, BigUsd);

        await stale.ShouldBeProblemAsync(HttpStatusCode.PreconditionFailed, DomainExceptionHandler.StaleRevisionCode);
        var saved = await (await client.GetAsync(Path, CancellationToken)).ReadAsync<RoutingRulesResponse>();
        saved.Rules.Select(Describe).ShouldBe([Describe(Ars)]);
        (await ETagAsync(client)).ShouldBe("\"1\"");
    }

    [Fact]
    public async Task Without_if_match_or_with_a_star_the_rules_are_replaced_whatever_they_are()
    {
        var client = await factory.MerchantClientAsync();
        (await PutAsync(client, Ars)).EnsureSuccessStatusCode();

        (await PutAsync(client, "*", BigUsd)).StatusCode.ShouldBe(HttpStatusCode.OK);
        (await PutAsync(client, ifMatch: null, Ars)).StatusCode.ShouldBe(HttpStatusCode.OK);

        (await ETagAsync(client)).ShouldBe("\"3\"");
    }

    [Theory]
    [InlineData("1")]
    [InlineData("W/\"1\"")]
    [InlineData("\"1\", \"2\"")]
    [InlineData("\"-1\"")]
    [InlineData("\"abc\"")]
    [InlineData("\"\"")]
    public async Task An_if_match_that_is_not_one_of_our_etags_is_a_bad_request(string ifMatch)
    {
        var client = await factory.MerchantClientAsync();

        var response = await PutAsync(client, ifMatch, Ars);

        response.StatusCode.ShouldBe(HttpStatusCode.BadRequest);
        (await ETagAsync(client)).ShouldBe("\"0\"");
    }

    private static async Task<string?> ETagAsync(HttpClient client)
    {
        var response = await client.GetAsync(Path, CancellationToken);
        response.EnsureSuccessStatusCode();
        return response.Headers.ETag?.Tag;
    }

    private static Task<HttpResponseMessage> PutAsync(HttpClient client, params RoutingRuleDto[] rules) =>
        client.PutAsJsonAsync(Path, new ReplaceRoutingRulesRequest(rules), PaymentApi.Json, CancellationToken);

    private static Task<HttpResponseMessage> PutAsync(HttpClient client, string? ifMatch, params RoutingRuleDto[] rules)
    {
        var request = new HttpRequestMessage(HttpMethod.Put, Path)
        {
            Content = JsonContent.Create(new ReplaceRoutingRulesRequest(rules), options: PaymentApi.Json),
        };
        if (ifMatch is not null)
        {
            request.Headers.TryAddWithoutValidation("If-Match", ifMatch);
        }

        return client.SendAsync(request, CancellationToken);
    }

    private static async Task<string?> CreateAsync(HttpClient client, long amount, Currency currency)
    {
        var request = new HttpRequestMessage(HttpMethod.Post, "/api/v1/payments")
        {
            Content = JsonContent.Create(new Api.Payments.CreatePaymentRequest(amount, currency, "tok_approved"), options: PaymentApi.Json),
        };
        request.Headers.Add(Api.Payments.PaymentsController.IdempotencyKeyHeader, Guid.NewGuid().ToString());
        var response = await client.SendAsync(request, CancellationToken);
        response.StatusCode.ShouldBe(HttpStatusCode.Created);

        return (await response.ReadAsync<Api.Payments.PaymentResponse>()).Processor;
    }

    // Records compare their lists by reference: compare a description instead.
    private static string Describe(RoutingRuleDto rule) =>
        $"{rule.Currency}|{rule.MinAmount}|{rule.MaxAmount}|{string.Join(",", rule.Processors)}";
}
