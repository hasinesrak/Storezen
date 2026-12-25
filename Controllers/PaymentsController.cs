using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Storezen.Models;
using Storezen.Services;

namespace Storezen.Controllers;

public class PaymentsController(IStoreRepository repository, IPaymentGatewayService paymentGateway) : Controller
{
    [Authorize]
    public async Task<IActionResult> Index()
    {
        var transactions = await repository.GetPaymentTransactionsAsync();
        ViewBag.SslLive = paymentGateway.IsSslCommerzLiveConfigured;
        ViewBag.StripeLive = paymentGateway.IsStripeLiveConfigured;
        return View(transactions);
    }

    // =========================================================================
    // REAL SSLCOMMERZ SANDBOX CALLBACKS (Cross-site POST from sandbox.sslcommerz.com)
    // =========================================================================
    [AllowAnonymous]
    [IgnoreAntiforgeryToken]
    [AcceptVerbs("GET", "POST")]
    public async Task<IActionResult> SslCommerzSuccess(string? tranId)
    {
        var resolvedTranId = tranId ?? CallbackValue("tran_id");
        var valId = CallbackValue("val_id");
        var bankTranId = CallbackValue("bank_tran_id");

        if (string.IsNullOrWhiteSpace(resolvedTranId))
        {
            TempData["Error"] = "Missing SSLCommerz transaction reference.";
            return RedirectToAction("Index");
        }

        var tx = await repository.GetPaymentByMerchantTranIdAsync(resolvedTranId);
        if (tx is null)
        {
            TempData["Error"] = "Transaction not found.";
            return RedirectToAction("Index");
        }

        var verified = await paymentGateway.VerifySslCommerzSandboxAsync(resolvedTranId, valId, bankTranId);
        if (verified)
        {
            TempData["Success"] = $"SSLCommerz payment verified via Validation API! Invoice paid and stock updated.";
            return RedirectToAction("Invoice", "Sales", new { id = tx.SaleId });
        }

        TempData["Error"] = "SSLCommerz Validation API could not verify this payment.";
        return RedirectToAction("Index");
    }

    [AllowAnonymous]
    [IgnoreAntiforgeryToken]
    [AcceptVerbs("GET", "POST")]
    public async Task<IActionResult> SslCommerzFail(string? tranId)
    {
        await CancelPaymentAsync(tranId ?? CallbackValue("tran_id"), PaymentTransactionStatus.Failed, "Payment failed at SSLCommerz");
        TempData["Error"] = "SSLCommerz payment failed. Sale was not completed.";
        return RedirectToAction("Index");
    }

    [AllowAnonymous]
    [IgnoreAntiforgeryToken]
    [AcceptVerbs("GET", "POST")]
    public async Task<IActionResult> SslCommerzCancel(string? tranId)
    {
        await CancelPaymentAsync(tranId ?? CallbackValue("tran_id"), PaymentTransactionStatus.Cancelled, "Cancelled by customer at SSLCommerz");
        TempData["Error"] = "SSLCommerz payment was cancelled.";
        return RedirectToAction("Index");
    }

    // =========================================================================
    // REAL STRIPE TEST MODE CALLBACKS (from checkout.stripe.com)
    // =========================================================================
    [AllowAnonymous]
    [HttpGet]
    public async Task<IActionResult> StripeSuccess(string tranId, string? session_id)
    {
        var tx = await repository.GetPaymentByMerchantTranIdAsync(tranId);
        if (tx is null)
        {
            TempData["Error"] = "Stripe transaction not found.";
            return RedirectToAction("Index");
        }

        var verified = await paymentGateway.VerifyStripeSandboxAsync(tranId, session_id);
        if (verified)
        {
            TempData["Success"] = "Stripe international payment verified! Invoice paid and stock updated.";
            return RedirectToAction("Invoice", "Sales", new { id = tx.SaleId });
        }

        TempData["Error"] = "Stripe Checkout session verification failed.";
        return RedirectToAction("Index");
    }

    [AllowAnonymous]
    [HttpGet]
    public async Task<IActionResult> StripeCancel(string tranId)
    {
        await CancelPaymentAsync(tranId, PaymentTransactionStatus.Cancelled, "Cancelled at Stripe Checkout");
        TempData["Error"] = "Stripe payment was cancelled.";
        return RedirectToAction("Index");
    }

    // =========================================================================
    // HELPERS
    // =========================================================================

    /// <summary>Reads a gateway callback field from the POST form when present, otherwise from the query string.</summary>
    private string CallbackValue(string key) =>
        Request.HasFormContentType ? Request.Form[key].ToString() : Request.Query[key].ToString();

    /// <summary>Marks the payment with the given status and cancels its pending sale (no-op if the transaction is unknown).</summary>
    private async Task CancelPaymentAsync(string? merchantTranId, PaymentTransactionStatus status, string notes)
    {
        if (string.IsNullOrWhiteSpace(merchantTranId)) return;

        var tx = await repository.GetPaymentByMerchantTranIdAsync(merchantTranId);
        if (tx is null) return;

        await repository.UpdatePaymentTransactionStatusAsync(merchantTranId, status, notes: notes);
        await repository.MarkSaleFailedAsync(tx.SaleId, SaleStatus.Cancelled);
    }
}
