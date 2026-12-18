using Storezen.Models;

namespace Storezen.Services;

public record PaymentInitResult(
    bool Success,
    string RedirectUrl,
    string MerchantTranId,
    bool UsedLiveSandboxApi,
    string? ErrorMessage = null);

public interface IPaymentGatewayService
{
    bool IsSslCommerzLiveConfigured { get; }
    bool IsStripeLiveConfigured { get; }
    decimal UsdExchangeRate { get; }

    Task<PaymentInitResult> InitiateSslCommerzSandboxAsync(
        int saleId,
        string invoiceNumber,
        decimal amountBdt,
        string channel,
        Customer? customer,
        string baseUrl);

    Task<bool> VerifySslCommerzSandboxAsync(string merchantTranId, string? valId, string? bankTranId);

    Task<PaymentInitResult> InitiateStripeSandboxAsync(
        int saleId,
        string invoiceNumber,
        decimal amountBdt,
        Customer? customer,
        string baseUrl);

    Task<bool> VerifyStripeSandboxAsync(string merchantTranId, string? sessionId);
}
