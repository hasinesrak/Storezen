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
        var resolvedTranId = tranId
            ?? (Request.HasFormContentType ? Request.Form["tran_id"].ToString() : null)
            ?? Request.Query["tran_id"].ToString();
        var valId = (Request.HasFormContentType ? Request.Form["val_id"].ToString() : null)
            ?? Request.Query["val_id"].ToString();
        var bankTranId = (Request.HasFormContentType ? Request.Form["bank_tran_id"].ToString() : null)
            ?? Request.Query["bank_tran_id"].ToString();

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
        var resolvedTranId = tranId
            ?? (Request.HasFormContentType ? Request.Form["tran_id"].ToString() : null)
            ?? Request.Query["tran_id"].ToString();

        if (!string.IsNullOrWhiteSpace(resolvedTranId))
        {
            var tx = await repository.GetPaymentByMerchantTranIdAsync(resolvedTranId);
            if (tx is not null)
            {
                await repository.UpdatePaymentTransactionStatusAsync(resolvedTranId, PaymentTransactionStatus.Failed, notes: "Payment failed at SSLCommerz");
                await repository.MarkSaleFailedAsync(tx.SaleId, SaleStatus.Cancelled);
            }
        }

        TempData["Error"] = "SSLCommerz payment failed. Sale was not completed.";
        return RedirectToAction("Index");
    }

    [AllowAnonymous]
    [IgnoreAntiforgeryToken]
    [AcceptVerbs("GET", "POST")]
    public async Task<IActionResult> SslCommerzCancel(string? tranId)
    {
        var resolvedTranId = tranId
            ?? (Request.HasFormContentType ? Request.Form["tran_id"].ToString() : null)
            ?? Request.Query["tran_id"].ToString();

        if (!string.IsNullOrWhiteSpace(resolvedTranId))
        {
            var tx = await repository.GetPaymentByMerchantTranIdAsync(resolvedTranId);
            if (tx is not null)
            {
                await repository.UpdatePaymentTransactionStatusAsync(resolvedTranId, PaymentTransactionStatus.Cancelled, notes: "Cancelled by customer at SSLCommerz");
                await repository.MarkSaleFailedAsync(tx.SaleId, SaleStatus.Cancelled);
            }
        }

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
        var tx = await repository.GetPaymentByMerchantTranIdAsync(tranId);
        if (tx is not null)
        {
            await repository.UpdatePaymentTransactionStatusAsync(tranId, PaymentTransactionStatus.Cancelled, notes: "Cancelled at Stripe Checkout");
            await repository.MarkSaleFailedAsync(tx.SaleId, SaleStatus.Cancelled);
        }

        TempData["Error"] = "Stripe payment was cancelled.";
        return RedirectToAction("Index");
    }
}
