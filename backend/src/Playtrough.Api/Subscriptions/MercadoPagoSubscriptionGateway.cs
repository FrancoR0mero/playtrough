using System.Globalization;
using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Serialization;
using Microsoft.AspNetCore.WebUtilities;
using Microsoft.Extensions.Options;

namespace Playtrough.Api.Subscriptions;

internal sealed class MercadoPagoSubscriptionGateway(HttpClient http, IOptions<SubscriptionCheckoutOptions> options)
    : ISubscriptionPaymentGateway, ISubscriptionConfirmationGateway, ISubscriptionCancellationGateway
{
    internal const string Provider = "mercadopago";
    private const string Endpoint = "https://api.mercadopago.com/preapproval";
    private const string Invoices = "https://api.mercadopago.com/authorized_payments";
    private const string Payments = "https://api.mercadopago.com/v1/payments";
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web)
    {
        PropertyNamingPolicy = JsonNamingPolicy.SnakeCaseLower,
        NumberHandling = JsonNumberHandling.AllowReadingFromString,
    };

    public async Task<ProviderSubscription> CreateAsync(SubscriptionCheckoutTerms terms, CancellationToken ct)
    {
        using var request = Request(HttpMethod.Post, Endpoint);
        request.Content = JsonContent.Create(new
        {
            reason = "Playtrough Premium mensual",
            external_reference = terms.Reference,
            payer_email = terms.PayerEmail,
            back_url = options.Value.ReturnUrl,
            auto_recurring = new { frequency = 1, frequency_type = "months", transaction_amount = terms.Price, currency_id = terms.Currency },
            status = "pending",
        });
        var item = await SendAsync<Preapproval>(request, ct);
        return Validate(item, terms);
    }

    public async Task<ProviderSubscription?> FindAsync(SubscriptionCheckoutTerms terms, CancellationToken ct)
    {
        const int pageSize = 20;
        for (var offset = 0; offset < 100; offset += pageSize)
        {
            var url = QueryHelpers.AddQueryString(Endpoint + "/search", new Dictionary<string, string?>
            {
                ["payer_email"] = terms.PayerEmail, ["offset"] = offset.ToString(CultureInfo.InvariantCulture),
                ["limit"] = pageSize.ToString(CultureInfo.InvariantCulture),
            });
            using var request = Request(HttpMethod.Get, url);
            var page = await SendAsync<SearchPage>(request, ct);
            if (page.Results is null || page.Paging is null || page.Paging.Offset != offset) throw new SubscriptionGatewayException();
            var matches = page.Results.Where(item => item?.ExternalReference == terms.Reference).Take(2).ToArray();
            if (matches.Length > 1) throw new SubscriptionGatewayException();
            if (matches.Length == 1) return Validate(matches[0]!, terms);
            if (offset + pageSize >= page.Paging.Total) break;
        }
        return null;
    }

    public async Task<ProviderAgreement> GetAgreementAsync(string id, CancellationToken ct)
    {
        if (!MercadoPagoWebhookSignature.IsIdentifier(id)) throw new SubscriptionGatewayException();
        using var request = Request(HttpMethod.Get, Endpoint + "/" + id);
        return Agreement(await SendAsync<Preapproval>(request, ct), id);
    }

    public async Task<ProviderAgreement> CancelAsync(string id, CancellationToken ct)
    {
        if (!MercadoPagoWebhookSignature.IsIdentifier(id)) throw new SubscriptionGatewayException();
        using var request = Request(HttpMethod.Put, Endpoint + "/" + id);
        request.Content = JsonContent.Create(new { status = "canceled" });
        return Agreement(await SendAsync<Preapproval>(request, ct), id);
    }

    private static ProviderAgreement Agreement(Preapproval item, string id)
    {
        if (item.Id != id || !MercadoPagoWebhookSignature.IsIdentifier(item.ExternalReference) || item.Version is not >= 0
            || item.Status is not ("pending" or "authorized" or "paused" or "cancelled" or "canceled")
            || item.AutoRecurring is not { Frequency: 1, FrequencyType: "months", TransactionAmount: > 0, CurrencyId.Length: 3 } terms)
            throw new SubscriptionGatewayException();
        return new(id, item.ExternalReference!, item.Status, item.Version.Value, item.PayerId,
            terms.TransactionAmount!.Value, terms.CurrencyId, item.NextPaymentDate);
    }

    public async Task<ProviderInvoice> GetInvoiceAsync(long id, CancellationToken ct)
    {
        using var request = Request(HttpMethod.Get, Invoices + "/" + id.ToString(CultureInfo.InvariantCulture));
        var item = await SendAsync<Invoice>(request, ct);
        if (item.Id != id) throw new SubscriptionGatewayException();
        return InvoiceData(item);
    }

    public async Task<IReadOnlyList<ProviderInvoice>> FindInvoicesAsync(string? agreementId, long? paymentId, CancellationToken ct)
    {
        const int pageSize = 20;
        var results = new List<ProviderInvoice>();
        for (var offset = 0; offset < 200; offset += pageSize)
        {
            var url = QueryHelpers.AddQueryString(Invoices + "/search", new Dictionary<string, string?>
            {
                ["preapproval_id"] = agreementId, ["payment_id"] = paymentId?.ToString(CultureInfo.InvariantCulture),
                ["offset"] = offset.ToString(CultureInfo.InvariantCulture), ["limit"] = pageSize.ToString(CultureInfo.InvariantCulture),
            });
            using var request = Request(HttpMethod.Get, url);
            var page = await SendAsync<InvoicePage>(request, ct);
            if (page.Results is null || page.Paging?.Offset != offset) throw new SubscriptionGatewayException();
            results.AddRange(page.Results.Where(item => (agreementId is null || item.PreapprovalId == agreementId)
                && (paymentId is null || item.Payment?.Id == paymentId)).Select(InvoiceData));
            if (offset + pageSize >= page.Paging.Total) break;
        }
        return results;
    }

    public async Task<ProviderPayment> GetPaymentAsync(long id, CancellationToken ct)
    {
        using var request = Request(HttpMethod.Get, Payments + "/" + id.ToString(CultureInfo.InvariantCulture));
        var item = await SendAsync<Payment>(request, ct);
        if (item.Id != id || item.Status is not { Length: > 0 and <= 24 } status
            || item.TransactionAmount is not > 0 || item.CurrencyId is not { Length: 3 } currency)
            throw new SubscriptionGatewayException();
        return new(id, item.Payer?.Id, status, item.TransactionAmount.Value, currency, item.DateApproved, item.LiveMode,
            item.DateLastUpdated, item.TransactionAmountRefunded);
    }

    private static ProviderInvoice InvoiceData(Invoice item)
    {
        if (item.Id <= 0 || !MercadoPagoWebhookSignature.IsIdentifier(item.PreapprovalId) || item.DebitDate is null
            || item.CurrencyId is not { Length: 3 } currency || item.TransactionAmount is not > 0)
            throw new SubscriptionGatewayException();
        var reference = item.ExternalReference.ValueKind switch
        {
            JsonValueKind.String => item.ExternalReference.GetString(),
            JsonValueKind.Number => item.ExternalReference.GetRawText(),
            _ => null,
        };
        return new(item.Id, item.PreapprovalId!, reference, item.TransactionAmount.Value, currency, item.DebitDate.Value,
            item.Payment?.Id is > 0 ? item.Payment.Id : null);
    }

    private HttpRequestMessage Request(HttpMethod method, string url)
    {
        if (!options.Value.Enabled || !options.Value.HasTestToken()) throw new SubscriptionGatewayException();
        var request = new HttpRequestMessage(method, url);
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", options.Value.AccessToken);
        request.Headers.Add("X-scope", "stage");
        return request;
    }

    private async Task<T> SendAsync<T>(HttpRequestMessage request, CancellationToken ct)
    {
        try
        {
            using var response = await http.SendAsync(request, ct);
            if (!response.IsSuccessStatusCode)
                throw new SubscriptionGatewayException((request.Method == HttpMethod.Post || request.Method == HttpMethod.Put)
                    && response.StatusCode is HttpStatusCode.BadRequest or HttpStatusCode.UnprocessableEntity);
            return await response.Content.ReadFromJsonAsync<T>(Json, ct) ?? throw new SubscriptionGatewayException();
        }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested) { throw new SubscriptionGatewayException(); }
        catch (Exception error) when (error is HttpRequestException or JsonException or IOException or NotSupportedException)
        { throw new SubscriptionGatewayException(); }
    }

    private static ProviderSubscription Validate(Preapproval item, SubscriptionCheckoutTerms terms)
    {
        if (item.Id is not { Length: > 0 and <= 128 } id
            || !id.All(character => char.IsAsciiLetterOrDigit(character) || character is '-' or '_')
            || item.ExternalReference != terms.Reference
            || item.Status is not ("pending" or "authorized" or "paused" or "cancelled" or "canceled")
            || item.AutoRecurring is not { Frequency: 1, FrequencyType: "months" } recurrence
            || recurrence.CurrencyId != terms.Currency || recurrence.TransactionAmount != terms.Price)
            throw new SubscriptionGatewayException();

        return new(id, item.Status, item.Status == "pending" ? CheckoutUrl(item.InitPoint, id) : null);
    }

    private static string CheckoutUrl(string? value, string id)
    {
        if (value is not { Length: <= 2048 } || !Uri.TryCreate(value, UriKind.Absolute, out var url)
            || url.Scheme != Uri.UriSchemeHttps || !url.IsDefaultPort || url.UserInfo.Length != 0
            || url.Host is not ("www.mercadopago.com.ar" or "sandbox.mercadopago.com.ar" or "sandbox.mercadopago.com")
            || url.AbsolutePath != "/subscriptions/checkout" || url.Fragment.Length != 0
            || !QueryHelpers.ParseQuery(url.Query).TryGetValue("preapproval_id", out var ids) || ids.Count != 1 || ids[0] != id)
            throw new SubscriptionGatewayException();
        return url.AbsoluteUri;
    }

    private sealed record Preapproval(string? Id, string? ExternalReference, string? Status, string? InitPoint,
        Recurrence? AutoRecurring, long? Version, long? PayerId, DateTimeOffset? NextPaymentDate);
    private sealed record Recurrence(int Frequency, string? FrequencyType, decimal? TransactionAmount, string? CurrencyId);
    private sealed record SearchPage(Paging? Paging, Preapproval?[]? Results);
    private sealed record Paging(int Offset, int Total);
    private sealed record Invoice(long Id, string? PreapprovalId, JsonElement ExternalReference, decimal? TransactionAmount,
        string? CurrencyId, DateTimeOffset? DebitDate, Resource? Payment);
    private sealed record InvoicePage(Paging? Paging, Invoice[]? Results);
    private sealed record Resource(long Id);
    private sealed record Payment(long Id, Resource? Payer, string? Status, decimal? TransactionAmount, string? CurrencyId,
        DateTimeOffset? DateApproved, bool? LiveMode, DateTimeOffset? DateLastUpdated, decimal? TransactionAmountRefunded);
}
