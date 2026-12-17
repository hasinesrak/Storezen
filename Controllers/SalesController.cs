using System.Security.Claims;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Storezen.Models;
using Storezen.Services;

namespace Storezen.Controllers;

[Authorize]
public class SalesController(IStoreRepository repository, IPaymentGatewayService paymentGateway) : Controller
{
    public async Task<IActionResult> Index()
    {
        var sales = await repository.GetSalesAsync();
        return View(sales);
    }

    [HttpGet]
    public async Task<IActionResult> Create()
    {
        var vm = new CreateSaleViewModel
        {
            Customers = await repository.GetCustomersAsync(),
            Products = await repository.GetProductsAsync()
        };
        ViewBag.SslLive = paymentGateway.IsSslCommerzLiveConfigured;
        ViewBag.StripeLive = paymentGateway.IsStripeLiveConfigured;
        ViewBag.UsdRate = paymentGateway.UsdExchangeRate;
        return View(vm);
    }

    [HttpPost]
    public async Task<IActionResult> Create(CreateSaleViewModel model)
    {
        if (!ModelState.IsValid)
        {
            model.Customers = await repository.GetCustomersAsync();
            model.Products = await repository.GetProductsAsync();
            ViewBag.SslLive = paymentGateway.IsSslCommerzLiveConfigured;
            ViewBag.StripeLive = paymentGateway.IsStripeLiveConfigured;
            ViewBag.UsdRate = paymentGateway.UsdExchangeRate;
            return View(model);
        }

        int? userId = int.TryParse(User.FindFirstValue(ClaimTypes.NameIdentifier), out var uid) ? uid : null;
        var baseUrl = $"{Request.Scheme}://{Request.Host}";

        try
        {
            // Determine gateway & channel from user's POS choice
            var (method, channel, currency, isCash) = model.PaymentOption switch
            {
                "SSLCommerz_bKash" => (PaymentMethod.SSLCommerz, "bKash", "BDT", false),
                "SSLCommerz_Rocket" => (PaymentMethod.SSLCommerz, "Rocket", "BDT", false),
                "SSLCommerz_Nagad" => (PaymentMethod.SSLCommerz, "Nagad", "BDT", false),
                "SSLCommerz_Card" => (PaymentMethod.SSLCommerz, "LocalCard", "BDT", false),
                "Stripe_International" => (PaymentMethod.Stripe, "InternationalCard", "USD", false),
                _ => (PaymentMethod.Cash, "Cash", "BDT", true)
            };

            var (saleId, invoice, totalBdt) = await repository.CreatePendingSaleAsync(
                model, method, channel, currency, userId, markPaidImmediately: isCash);

            // 1. Cash Sale — record ledger entry & go straight to invoice
            if (isCash)
            {
                await repository.CreatePaymentTransactionAsync(new PaymentTransaction
                {
                    SaleId = saleId,
                    Gateway = PaymentGatewayType.Cash,
                    PaymentChannel = "Cash",
                    Currency = "BDT",
                    Amount = totalBdt,
                    MerchantTranId = $"CASH-{saleId}-{DateTime.UtcNow:yyyyMMddHHmmss}",
                    Status = PaymentTransactionStatus.Paid,
                    IsSandbox = false,
                    PaidAt = DateTime.UtcNow,
                    Notes = "Paid in cash at POS counter"
                });

                TempData["Success"] = $"Cash sale {invoice} completed!";
                return RedirectToAction("Invoice", new { id = saleId });
            }

            var customer = model.CustomerId.HasValue
                ? await repository.GetCustomerByIdAsync(model.CustomerId.Value)
                : null;

            // 2. Real SSLCommerz Sandbox API (Local Mobile Banking: bKash, Rocket, Nagad, Local Cards)
            if (method == PaymentMethod.SSLCommerz)
            {
                var init = await paymentGateway.InitiateSslCommerzSandboxAsync(
                    saleId, invoice, totalBdt, channel, customer, baseUrl);
                if (!init.Success)
                {
                    await repository.MarkSaleFailedAsync(saleId, SaleStatus.Cancelled);
                    TempData["Error"] = init.ErrorMessage ?? "Could not initialize SSLCommerz payment.";
                    return RedirectToAction("Create");
                }
                return Redirect(init.RedirectUrl);
            }

            // 3. Real Stripe Test Checkout API (International Card Payments in USD)
            var stripeInit = await paymentGateway.InitiateStripeSandboxAsync(
                saleId, invoice, totalBdt, customer, baseUrl);
            if (!stripeInit.Success)
            {
                await repository.MarkSaleFailedAsync(saleId, SaleStatus.Cancelled);
                TempData["Error"] = stripeInit.ErrorMessage ?? "Could not initialize Stripe Checkout.";
                return RedirectToAction("Create");
            }
            return Redirect(stripeInit.RedirectUrl);
        }
        catch (Exception ex)
        {
            TempData["Error"] = ex.Message;
            model.Customers = await repository.GetCustomersAsync();
            model.Products = await repository.GetProductsAsync();
            ViewBag.SslLive = paymentGateway.IsSslCommerzLiveConfigured;
            ViewBag.StripeLive = paymentGateway.IsStripeLiveConfigured;
            ViewBag.UsdRate = paymentGateway.UsdExchangeRate;
            return View(model);
        }
    }

    public async Task<IActionResult> Invoice(int id)
    {
        var sale = await repository.GetSaleDetailsAsync(id);
        if (sale is null) return NotFound();
        return View(sale);
    }
}
