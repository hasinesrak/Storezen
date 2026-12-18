using System.Net.Http.Headers;
using System.Text.Json;
using Storezen.Models;

namespace Storezen.Services;

/// <summary>
/// Real Sandbox API integration for:
/// 1. SSLCommerz Sandbox (https://sandbox.sslcommerz.com) — Local BD Mobile Banking (bKash, Rocket, Nagad) & Local Cards in BDT
/// 2. Stripe Test Mode / Sandbox (https://api.stripe.com) — International Cards in USD
/// </summary>
public class PaymentGatewayService(IStoreRepository repository, IHttpClientFactory httpClientFactory)
    : IPaymentGatewayService
{
    private string SslStoreId => Environment.GetEnvironmentVariable("SSLCOMMERZ_STORE_ID") ?? string.Empty;
    private string SslStorePass => Environment.GetEnvironmentVariable("SSLCOMMERZ_STORE_PASSWD") ?? string.Empty;
    private string StripeSecretKey => Environment.GetEnvironmentVariable("STRIPE_SECRET_KEY") ?? string.Empty;

    public bool IsSslCommerzLiveConfigured =>
        !string.IsNullOrWhiteSpace(SslStoreId) && !string.IsNullOrWhiteSpace(SslStorePass);

    public bool IsStripeLiveConfigured =>
        !string.IsNullOrWhiteSpace(StripeSecretKey) && StripeSecretKey.StartsWith("sk_test_");

    public decimal UsdExchangeRate =>
        decimal.TryParse(Environment.GetEnvironmentVariable("USD_EXCHANGE_RATE"), out var rate) && rate > 0
            ? rate
            : 120m;

    // =========================================================================
    // 1. REAL SSLCOMMERZ SANDBOX API (BDT — bKash, Rocket, Nagad, Local Cards)
    // =========================================================================
    public async Task<PaymentInitResult> InitiateSslCommerzSandboxAsync(
        int saleId,
        string invoiceNumber,
        decimal amountBdt,
        string channel,
        Customer? customer,
        string baseUrl)
    {
        if (!IsSslCommerzLiveConfigured)
        {
            return new PaymentInitResult(
                Success: false,
                RedirectUrl: string.Empty,
                MerchantTranId: string.Empty,
                UsedLiveSandboxApi: false,
                ErrorMessage: "SSLCommerz Sandbox credentials are missing. Add SSLCOMMERZ_STORE_ID and SSLCOMMERZ_STORE_PASSWD to your .env file (register free at https://developer.sslcommerz.com/registration/).");
        }

        var merchantTranId = $"SSLZ-{saleId}-{DateTime.UtcNow:yyyyMMddHHmmss}";

        var payload = new Dictionary<string, string>
        {
            ["store_id"] = SslStoreId,
            ["store_passwd"] = SslStorePass,
            ["total_amount"] = amountBdt.ToString("0.00", System.Globalization.CultureInfo.InvariantCulture),
            ["currency"] = "BDT",
            ["tran_id"] = merchantTranId,
            ["success_url"] = $"{baseUrl}/Payments/SslCommerzSuccess?tranId={merchantTranId}",
            ["fail_url"] = $"{baseUrl}/Payments/SslCommerzFail?tranId={merchantTranId}",
            ["cancel_url"] = $"{baseUrl}/Payments/SslCommerzCancel?tranId={merchantTranId}",
            ["ipn_url"] = $"{baseUrl}/Payments/SslCommerzSuccess?tranId={merchantTranId}",
            ["cus_name"] = customer?.FullName ?? "Walk-in Customer",
            ["cus_email"] = customer?.Email ?? "customer@storezen.local",
            ["cus_add1"] = customer?.Address ?? "Dhaka, Bangladesh",
            ["cus_city"] = "Dhaka",
            ["cus_postcode"] = "1205",
            ["cus_country"] = "Bangladesh",
            ["cus_phone"] = customer?.Phone ?? "01700000000",
            ["shipping_method"] = "NO",
            ["num_of_item"] = "1",
            ["product_name"] = $"Storezen Invoice {invoiceNumber}",
            ["product_category"] = "Mobile Accessories",
            ["product_profile"] = "physical-goods"
        };

        try
        {
            var client = httpClientFactory.CreateClient();
            var response = await client.PostAsync(
                "https://sandbox.sslcommerz.com/gwprocess/v4/api.php",
                new FormUrlEncodedContent(payload));

            var json = await response.Content.ReadAsStringAsync();
            using var doc = JsonDocument.Parse(json);
            var root = doc.RootElement;

            var status = root.TryGetProperty("status", out var st) ? st.GetString() : null;
            if (status == "SUCCESS" && root.TryGetProperty("GatewayPageURL", out var urlEl) && !string.IsNullOrWhiteSpace(urlEl.GetString()))
            {
                var sessionKey = root.TryGetProperty("sessionkey", out var sk) ? sk.GetString() : null;

                await repository.CreatePaymentTransactionAsync(new PaymentTransaction
                {
                    SaleId = saleId,
                    Gateway = PaymentGatewayType.SSLCommerz,
                    PaymentChannel = channel,
                    Currency = "BDT",
                    Amount = amountBdt,
                    MerchantTranId = merchantTranId,
                    GatewaySessionId = sessionKey,
                    Status = PaymentTransactionStatus.Pending,
                    IsSandbox = true,
                    Notes = $"SSLCommerz Sandbox session initiated ({channel})"
                });

                return new PaymentInitResult(true, urlEl.GetString()!, merchantTranId, true);
            }

            var failReason = root.TryGetProperty("failedreason", out var fr) ? fr.GetString() : json;
            return new PaymentInitResult(false, string.Empty, merchantTranId, true, $"SSLCommerz Sandbox rejected request: {failReason}");
        }
        catch (Exception ex)
        {
            return new PaymentInitResult(false, string.Empty, merchantTranId, true, $"SSLCommerz Sandbox API error: {ex.Message}");
        }
    }

    public async Task<bool> VerifySslCommerzSandboxAsync(string merchantTranId, string? valId, string? bankTranId)
    {
        var tx = await repository.GetPaymentByMerchantTranIdAsync(merchantTranId);
        if (tx is null || !IsSslCommerzLiveConfigured || string.IsNullOrWhiteSpace(valId))
            return false;

        try
        {
            var client = httpClientFactory.CreateClient();
            var validateUrl =
                $"https://sandbox.sslcommerz.com/validator/api/validationserverAPI.php" +
                $"?val_id={Uri.EscapeDataString(valId)}" +
                $"&store_id={Uri.EscapeDataString(SslStoreId)}" +
                $"&store_passwd={Uri.EscapeDataString(SslStorePass)}&format=json";

            var json = await client.GetStringAsync(validateUrl);
            using var doc = JsonDocument.Parse(json);
            var root = doc.RootElement;

            var status = root.TryGetProperty("status", out var st) ? st.GetString() : null;
            var verifiedBankTranId = root.TryGetProperty("bank_tran_id", out var bt) ? bt.GetString() : bankTranId;
            var cardType = root.TryGetProperty("card_type", out var ct) ? ct.GetString() : tx.PaymentChannel;

            if (status is not ("VALID" or "VALIDATED"))
            {
                await repository.UpdatePaymentTransactionStatusAsync(
                    merchantTranId,
                    PaymentTransactionStatus.Failed,
                    notes: $"SSLCommerz validation failed: {status}");
                await repository.MarkSaleFailedAsync(tx.SaleId, SaleStatus.Cancelled);
                return false;
            }

            await repository.UpdatePaymentTransactionStatusAsync(
                merchantTranId,
                PaymentTransactionStatus.Paid,
                gatewayTranId: verifiedBankTranId,
                validationId: valId,
                notes: $"Verified via SSLCommerz Validation API ({cardType})");

            await repository.MarkSalePaidAndDeductStockAsync(tx.SaleId);
            return true;
        }
        catch
        {
            return false;
        }
    }

    // =========================================================================
    // 2. REAL STRIPE SANDBOX / TEST MODE API (USD — International Cards)
    // =========================================================================
    public async Task<PaymentInitResult> InitiateStripeSandboxAsync(
        int saleId,
        string invoiceNumber,
        decimal amountBdt,
        Customer? customer,
        string baseUrl)
    {
        if (!IsStripeLiveConfigured)
        {
            return new PaymentInitResult(
                Success: false,
                RedirectUrl: string.Empty,
                MerchantTranId: string.Empty,
                UsedLiveSandboxApi: false,
                ErrorMessage: "Stripe Test Mode key is missing. Add STRIPE_SECRET_KEY (starts with sk_test_) to your .env file from https://dashboard.stripe.com/test/apikeys.");
        }

        var merchantTranId = $"STRP-{saleId}-{DateTime.UtcNow:yyyyMMddHHmmss}";
        var amountUsd = Math.Max(0.50m, Math.Round(amountBdt / UsdExchangeRate, 2));
        var amountCents = (long)(amountUsd * 100m);

        try
        {
            var client = httpClientFactory.CreateClient();
            client.DefaultRequestHeaders.Authorization =
                new AuthenticationHeaderValue("Bearer", StripeSecretKey);

            var form = new Dictionary<string, string>
            {
                ["mode"] = "payment",
                ["success_url"] = $"{baseUrl}/Payments/StripeSuccess?tranId={merchantTranId}&session_id={{CHECKOUT_SESSION_ID}}",
                ["cancel_url"] = $"{baseUrl}/Payments/StripeCancel?tranId={merchantTranId}",
                ["client_reference_id"] = merchantTranId,
                ["line_items[0][price_data][currency]"] = "usd",
                ["line_items[0][price_data][unit_amount]"] = amountCents.ToString(),
                ["line_items[0][price_data][product_data][name]"] = $"Storezen Invoice {invoiceNumber}",
                ["line_items[0][quantity]"] = "1"
            };

            if (!string.IsNullOrWhiteSpace(customer?.Email))
                form["customer_email"] = customer.Email;

            var response = await client.PostAsync(
                "https://api.stripe.com/v1/checkout/sessions",
                new FormUrlEncodedContent(form));

            var json = await response.Content.ReadAsStringAsync();
            using var doc = JsonDocument.Parse(json);
            var root = doc.RootElement;

            if (response.IsSuccessStatusCode && root.TryGetProperty("url", out var urlEl))
            {
                var sessionId = root.GetProperty("id").GetString();

                await repository.CreatePaymentTransactionAsync(new PaymentTransaction
                {
                    SaleId = saleId,
                    Gateway = PaymentGatewayType.Stripe,
                    PaymentChannel = "InternationalCard",
                    Currency = "USD",
                    Amount = amountUsd,
                    MerchantTranId = merchantTranId,
                    GatewaySessionId = sessionId,
                    Status = PaymentTransactionStatus.Pending,
                    IsSandbox = true,
                    Notes = $"Stripe Test Checkout created (1 USD = {UsdExchangeRate} BDT)"
                });

                return new PaymentInitResult(true, urlEl.GetString()!, merchantTranId, true);
            }

            var errMsg = root.TryGetProperty("error", out var err) && err.TryGetProperty("message", out var msg)
                ? msg.GetString()
                : json;
            return new PaymentInitResult(false, string.Empty, merchantTranId, true, $"Stripe Test API error: {errMsg}");
        }
        catch (Exception ex)
        {
            return new PaymentInitResult(false, string.Empty, merchantTranId, true, $"Stripe Test API error: {ex.Message}");
        }
    }

    public async Task<bool> VerifyStripeSandboxAsync(string merchantTranId, string? sessionId)
    {
        var tx = await repository.GetPaymentByMerchantTranIdAsync(merchantTranId);
        if (tx is null || !IsStripeLiveConfigured) return false;

        var targetSessionId = !string.IsNullOrWhiteSpace(sessionId) ? sessionId : tx.GatewaySessionId;
        if (string.IsNullOrWhiteSpace(targetSessionId)) return false;

        try
        {
            var client = httpClientFactory.CreateClient();
            client.DefaultRequestHeaders.Authorization =
                new AuthenticationHeaderValue("Bearer", StripeSecretKey);

            var json = await client.GetStringAsync($"https://api.stripe.com/v1/checkout/sessions/{targetSessionId}");
            using var doc = JsonDocument.Parse(json);
            var root = doc.RootElement;

            var paymentStatus = root.TryGetProperty("payment_status", out var ps) ? ps.GetString() : null;
            var paymentIntentId = root.TryGetProperty("payment_intent", out var pi) ? pi.GetString() : null;

            if (paymentStatus != "paid")
            {
                await repository.UpdatePaymentTransactionStatusAsync(
                    merchantTranId,
                    PaymentTransactionStatus.Failed,
                    notes: $"Stripe Checkout status: {paymentStatus}");
                await repository.MarkSaleFailedAsync(tx.SaleId, SaleStatus.Cancelled);
                return false;
            }

            await repository.UpdatePaymentTransactionStatusAsync(
                merchantTranId,
                PaymentTransactionStatus.Paid,
                gatewayTranId: paymentIntentId,
                notes: "Verified via Stripe Checkout Session API");

            await repository.MarkSalePaidAndDeductStockAsync(tx.SaleId);
            return true;
        }
        catch
        {
            return false;
        }
    }
}
