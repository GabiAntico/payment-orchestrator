using System.Net;
using System.Net.Http.Json;
using Microsoft.AspNetCore.TestHost;
using PaymentOrchestrator.Api.Payments;
using PaymentOrchestrator.Application.Payments;
using PaymentOrchestrator.Domain.Common;
using PaymentOrchestrator.Domain.Payments;
using PaymentOrchestrator.Infrastructure.Processors;
using Shouldly;

namespace PaymentOrchestrator.IntegrationTests;

// One payment in the panel: its detail, and refunds made from it (D-040).
public sealed class PanelPaymentTests : IAsyncDisposable
{
    private readonly ApiFactory api;
    private readonly PanelFactory panel;

    public PanelPaymentTests(ApiFactory api)
    {
        this.api = api;
        panel = new PanelFactory(api);
    }

    private static CancellationToken CancellationToken => TestContext.Current.CancellationToken;

    public ValueTask DisposeAsync() => panel.DisposeAsync();

    [Fact]
    public async Task The_detail_shows_the_attempts_refunds_and_events()
    {
        var (browser, merchant) = await panel.SignedUpAsync(api);
        var payment = await merchant.CapturedPaymentAsync();
        (await RefundThroughTheApiAsync(merchant, payment.Id, 300)).StatusCode.ShouldBe(HttpStatusCode.Created);

        // In the list, the amount opens the payment, and the id's end tells it apart (D-051).
        var list = WebUtility.HtmlDecode(await browser.ReadPageAsync("/payments"));
        list.ShouldContain($"<a href=\"payments/{payment.Id}\">10.50 USD</a>");
        list.ShouldContain($"<code title=\"{payment.Id}\">…{payment.Id.ToString()[^8..]}</code>");
        var html = await browser.ReadPageAsync($"/payments/{payment.Id}");

        html.ShouldContain("10.50 USD");
        html.ShouldContain(">Partially refunded</span>");  // The status as people read it.
        html.ShouldContain("3.00 USD");
        html.ShouldContain(payment.PaymentMethodToken);
        html.ShouldContain($"<td>{payment.Processor}</td>");
        var refund = (await merchant.GetPaymentAsync(payment.Id)).Refunds.ShouldHaveSingleItem();
        html.ShouldContain($"data-refund-id=\"{refund.Id}\"");
        html.ShouldContain("payment.captured");
        html.ShouldContain("payment.partially_refunded");
        html.ShouldContain("name=\"Input.Amount\"");
    }

    [Fact]
    public async Task The_list_shows_and_finds_a_reference_and_the_detail_links_to_its_payments()
    {
        var (browser, merchant) = await panel.SignedUpAsync(api);
        var first = await merchant.CreatePaymentAsync(SimulatedProcessor.DeclinedInsufficientFunds, reference: "order-77");
        var second = await merchant.CreatePaymentAsync(reference: "order-77");
        var unrelated = await merchant.CreatePaymentAsync(reference: "order-78");

        var all = WebUtility.HtmlDecode(await browser.ReadPageAsync("/payments"));
        all.ShouldContain("<code>order-77</code>");
        all.ShouldContain("<code>order-78</code>");

        // Spaces around a pasted reference are dropped; the search box keeps what was searched.
        var found = WebUtility.HtmlDecode(await browser.ReadPageAsync("/payments?reference=%20order-77%20"));
        found.ShouldContain($"data-payment-id=\"{first.Id}\"");
        found.ShouldContain($"data-payment-id=\"{second.Id}\"");
        found.ShouldNotContain($"data-payment-id=\"{unrelated.Id}\"");
        found.ShouldContain("name=\"reference\" value=\"order-77\"");

        (await browser.ReadPageAsync("/payments?reference=order%2077")).ShouldContain("Check the filters");
        (await browser.ReadPageAsync("/payments?reference=order-79")).ShouldContain("No payments match these filters.");

        var detail = WebUtility.HtmlDecode(await browser.ReadPageAsync($"/payments/{second.Id}"));
        detail.ShouldContain("<code>order-77</code>");
        detail.ShouldContain("<a href=\"payments?reference=order-77\">Every payment with it</a>");
    }

    [Fact]
    public async Task A_form_sent_twice_refunds_once()
    {
        var (browser, merchant) = await panel.SignedUpAsync(api);
        var payment = await merchant.CapturedPaymentAsync();
        var form = PanelPages.FormFields(await browser.ReadPageAsync($"/payments/{payment.Id}"));
        form["Input.Amount"] = "2.50";

        // A double click, or a retry after a lost answer: the same form, with the same idempotency key.
        var first = await PostAsync(browser, $"/payments/{payment.Id}", form);
        var second = await PostAsync(browser, $"/payments/{payment.Id}", form);

        var refund = (await merchant.GetPaymentAsync(payment.Id)).Refunds.ShouldHaveSingleItem();
        refund.Amount.ShouldBe(250);
        first.RedirectTarget().ShouldBe($"/payments/{payment.Id}?refunded={refund.Id}");
        second.RedirectTarget().ShouldBe(first.RedirectTarget());
        var paid = await merchant.GetPaymentAsync(payment.Id);
        (paid.Status, paid.RefundedAmount).ShouldBe((PaymentStatus.PartiallyRefunded, 250L));

        // After the redirect, a reload shows the result and sends nothing.
        (await browser.ReadPageAsync(first.RedirectTarget())).ShouldContain("Refunded 2.50 USD.");
    }

    [Fact]
    public async Task A_refused_refund_changes_nothing_and_the_amount_can_be_corrected()
    {
        var (browser, merchant) = await panel.SignedUpAsync(api);
        var payment = await merchant.CapturedPaymentAsync();

        var refused = await browser.SubmitAsync($"/payments/{payment.Id}", new Dictionary<string, string> { ["Input.Amount"] = "20.00" });

        refused.StatusCode.ShouldBe(HttpStatusCode.OK);
        var html = await refused.Content.ReadAsStringAsync(CancellationToken);
        html.ShouldContain("That is more than what is left to refund.");
        (await merchant.GetPaymentAsync(payment.Id)).RefundedAmount.ShouldBe(0);

        // The API saved nothing with the refused try: the same form, with a smaller amount, makes the refund.
        var form = PanelPages.FormFields(html);
        form["Input.Amount"] = "1";
        (await PostAsync(browser, $"/payments/{payment.Id}", form)).StatusCode.ShouldBe(HttpStatusCode.Redirect);
        (await merchant.GetPaymentAsync(payment.Id)).RefundedAmount.ShouldBe(100);
    }

    [Fact]
    public async Task A_form_sent_again_with_another_amount_after_its_refund_says_so_and_gets_a_new_key()
    {
        var (browser, merchant) = await panel.SignedUpAsync(api);
        var payment = await merchant.CapturedPaymentAsync();
        var form = PanelPages.FormFields(await browser.ReadPageAsync($"/payments/{payment.Id}"));
        form["Input.Amount"] = "2.50";
        (await PostAsync(browser, $"/payments/{payment.Id}", form)).StatusCode.ShouldBe(HttpStatusCode.Redirect);

        // The answer was lost, say, and the person sends the same form again with another amount.
        form["Input.Amount"] = "3.00";
        var reused = await PostAsync(browser, $"/payments/{payment.Id}", form);

        reused.StatusCode.ShouldBe(HttpStatusCode.OK);
        var html = await reused.Content.ReadAsStringAsync(CancellationToken);
        html.ShouldContain("This form already made a refund, listed below.");
        (await merchant.GetPaymentAsync(payment.Id)).RefundedAmount.ShouldBe(250);
        var again = PanelPages.FormFields(html);
        again["Input.IdempotencyKey"].ShouldNotBe(form["Input.IdempotencyKey"]);

        // Sent again, it is a new refund.
        again["Input.Amount"] = "3.00";
        (await PostAsync(browser, $"/payments/{payment.Id}", again)).StatusCode.ShouldBe(HttpStatusCode.Redirect);
        (await merchant.GetPaymentAsync(payment.Id)).Refunds.Select(refund => refund.Amount).ShouldBe([250L, 300L]);
    }

    [Fact]
    public async Task A_refund_the_processor_did_not_confirm_is_tried_again_as_the_same_request()
    {
        var processor = new ForgetfulRefundProcessor();
        await using var forgetfulApi = api.WithWebHostBuilder(builder =>
            builder.ConfigureTestServices(services => services.UseOnlyProcessors(processor)));
        await using var forgetfulPanel = new PanelFactory(forgetfulApi);
        var (browser, merchant) = await forgetfulPanel.SignedUpAsync(forgetfulApi);
        var payment = await merchant.CapturedPaymentAsync();

        var unconfirmed = await browser.SubmitAsync($"/payments/{payment.Id}", new Dictionary<string, string> { ["Input.Amount"] = "2.50" });

        unconfirmed.StatusCode.ShouldBe(HttpStatusCode.OK);
        var html = await unconfirmed.Content.ReadAsStringAsync(CancellationToken);
        html.ShouldContain("The processor did not confirm the refund. Try again: the same refund will not happen twice.");
        html.ShouldContain("trying again is the same refund");
        html.ShouldMatch("name=\"Input.Amount\"[^>]*readonly|readonly[^>]*name=\"Input.Amount\"");
        (await merchant.GetPaymentAsync(payment.Id)).RefundedAmount.ShouldBe(0);

        // The person tries again with the page that answered, whose amount field still reads 2.50: the same key and
        // the same amount reach the processor.
        html.ShouldContain("value=\"2.50\"");
        var form = PanelPages.FormFields(html);
        form["Input.Amount"] = "2.50";
        var retried = await PostAsync(browser, $"/payments/{payment.Id}", form);

        retried.StatusCode.ShouldBe(HttpStatusCode.Redirect);
        processor.Refunds.Count.ShouldBe(2);
        processor.Refunds.Distinct().ShouldHaveSingleItem().ShouldBe((processor.Refunds[0].Key, 250L));
        (await merchant.GetPaymentAsync(payment.Id)).RefundedAmount.ShouldBe(250);
    }

    [Theory]
    [InlineData("abc", "Enter an amount such as 2.50")]
    [InlineData("1.234", "Enter an amount such as 2.50")]
    [InlineData("0", "Enter an amount such as 2.50")]
    [InlineData("-1", "Enter an amount such as 2.50")]
    [InlineData("1,50", "Enter an amount such as 2.50")]
    [InlineData("", "Enter the amount to refund.")]
    public async Task A_wrong_amount_is_refused_by_the_panel(string amount, string message)
    {
        var (browser, merchant) = await panel.SignedUpAsync(api);
        var payment = await merchant.CapturedPaymentAsync();

        var response = await browser.SubmitAsync($"/payments/{payment.Id}", new Dictionary<string, string> { ["Input.Amount"] = amount });

        response.StatusCode.ShouldBe(HttpStatusCode.OK);
        (await response.Content.ReadAsStringAsync(CancellationToken)).ShouldContain(message);
        (await merchant.GetPaymentAsync(payment.Id)).RefundedAmount.ShouldBe(0);
    }

    [Fact]
    public async Task A_payment_not_captured_has_no_refund_form()
    {
        var (browser, merchant) = await panel.SignedUpAsync(api);
        var payment = await merchant.CreatePaymentAsync();

        var html = await browser.ReadPageAsync($"/payments/{payment.Id}");

        html.ShouldContain("Authorization expires");
        html.ShouldNotContain("name=\"Input.Amount\"");
        html.ShouldContain("Only a captured payment");
    }

    [Fact]
    public async Task Another_merchants_payment_is_not_found()
    {
        var (browser, _) = await panel.SignedUpAsync(api);
        var other = await api.MerchantClientAsync();
        var othersPayment = await other.CapturedPaymentAsync();

        var response = await browser.GetAsync($"/payments/{othersPayment.Id}", CancellationToken);

        response.StatusCode.ShouldBe(HttpStatusCode.NotFound);
        var html = await response.Content.ReadAsStringAsync(CancellationToken);
        html.ShouldContain("There is nothing at this address.");
        html.ShouldNotContain(othersPayment.Id.ToString());
        (await browser.GetAsync($"/payments/{Guid.CreateVersion7()}", CancellationToken)).StatusCode.ShouldBe(HttpStatusCode.NotFound);
    }

    // Approves and captures; the first refund is made but its confirmation is lost, as with a timeout.
    private sealed class ForgetfulRefundProcessor : IPaymentProcessor
    {
        private readonly List<(string Key, long Amount)> refunds = [];

        public ProcessorProfile Profile { get; } = TestProcessors.Profile(TestProcessors.DefaultProcessor);

        /// <summary>Every refund request received: its idempotency key and amount.</summary>
        public IReadOnlyList<(string Key, long Amount)> Refunds
        {
            get
            {
                lock (refunds)
                {
                    return [.. refunds];
                }
            }
        }

        public Task<AuthorizationResult> AuthorizeAsync(AuthorizationRequest request, CancellationToken cancellationToken) =>
            Task.FromResult(new AuthorizationResult(AuthorizationOutcome.Approved));

        public Task<bool> CaptureAsync(PaymentOperationRequest request, CancellationToken cancellationToken) => Task.FromResult(true);

        public Task<bool> VoidAsync(PaymentOperationRequest request, CancellationToken cancellationToken) => Task.FromResult(true);

        public Task<bool> RefundAsync(RefundRequest request, CancellationToken cancellationToken)
        {
            lock (refunds)
            {
                refunds.Add((request.IdempotencyKey, request.Amount.Amount));
                return Task.FromResult(refunds.Count > 1);
            }
        }

        public Task<AuthorizationStatusResult> GetAuthorizationAsync(AuthorizationQuery query, CancellationToken cancellationToken) =>
            Task.FromResult(new AuthorizationStatusResult(AuthorizationStatus.Approved));
    }

    private static async Task<HttpResponseMessage> PostAsync(HttpClient browser, string path, Dictionary<string, string> form)
    {
        using var content = new FormUrlEncodedContent(form);
        return await browser.PostAsync(path, content, CancellationToken);
    }

    private static Task<HttpResponseMessage> RefundThroughTheApiAsync(HttpClient merchant, Guid paymentId, long amount)
    {
        var request = new HttpRequestMessage(HttpMethod.Post, $"/api/v1/payments/{paymentId}/refunds")
        {
            Content = JsonContent.Create(new RefundPaymentRequest(amount, Currency.USD), options: PaymentApi.Json),
        };
        request.Headers.Add(PaymentsController.IdempotencyKeyHeader, Guid.NewGuid().ToString());
        return merchant.SendAsync(request, CancellationToken);
    }
}
