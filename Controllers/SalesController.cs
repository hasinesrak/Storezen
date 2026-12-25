using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Storezen.Infrastructure;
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
    public async Task<IActionResult> Create() => await PosView(new CreateSaleViewModel());

    /// <summary>Fills the POS dropdowns and gateway status, then renders the Create view.</summary>
    private async Task<IActionResult> PosView(CreateSaleViewModel model)
    {
        model.Customers = await repository.GetCustomersAsync();
        model.Products = await repository.GetProductsAsync();
        ViewBag.SslLive = paymentGateway.IsSslCommerzLiveConfigured;
        ViewBag.StripeLive = paymentGateway.IsStripeLiveConfigured;
        ViewBag.UsdRate = paymentGateway.UsdExchangeRate;
        return View("Create", model);
    }

    [HttpPost]
    public async Task<IActionResult> Create(CreateSaleViewModel model)
    {
        if (!ModelState.IsValid)
            return await PosView(model);

        var userId = User.GetUserId();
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
            var (init, fallbackError) = method == PaymentMethod.SSLCommerz
                ? (await paymentGateway.InitiateSslCommerzSandboxAsync(saleId, invoice, totalBdt, channel, customer, baseUrl),
                   "Could not initialize SSLCommerz payment.")
                // 3. Real Stripe Test Checkout API (International Card Payments in USD)
                : (await paymentGateway.InitiateStripeSandboxAsync(saleId, invoice, totalBdt, customer, baseUrl),
                   "Could not initialize Stripe Checkout.");

            if (!init.Success)
            {
                await repository.MarkSaleFailedAsync(saleId, SaleStatus.Cancelled);
                TempData["Error"] = init.ErrorMessage ?? fallbackError;
                return RedirectToAction("Create");
            }
            return Redirect(init.RedirectUrl);
        }
        catch (Exception ex)
        {
            TempData["Error"] = ex.Message;
            return await PosView(model);
        }
    }

    public async Task<IActionResult> Invoice(int id)
    {
        var sale = await repository.GetSaleDetailsAsync(id);
        if (sale is null) return NotFound();
        return View(sale);
    }
}
