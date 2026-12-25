using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Storezen.Infrastructure;
using Storezen.Models;
using Storezen.Services;

namespace Storezen.Controllers;

[Authorize]
public class PurchasesController(IStoreRepository repository) : Controller
{
    public async Task<IActionResult> Index()
    {
        var purchases = await repository.GetPurchasesAsync();
        return View(purchases);
    }

    [HttpGet]
    public async Task<IActionResult> Create(int? productId = null)
    {
        var vm = new CreatePurchaseViewModel
        {
            ProductId = productId ?? 0,
            Suppliers = await repository.GetSuppliersAsync(),
            Products = await repository.GetProductsAsync(),
            ExpiryDate = DateOnly.FromDateTime(DateTime.Today.AddMonths(12))
        };

        if (productId.HasValue)
        {
            var prod = vm.Products.FirstOrDefault(p => p.Id == productId.Value);
            if (prod is not null) vm.UnitCost = prod.CostPrice;
        }

        return View(vm);
    }

    [HttpPost]
    public async Task<IActionResult> Create(CreatePurchaseViewModel model)
    {
        if (!ModelState.IsValid)
        {
            model.Suppliers = await repository.GetSuppliersAsync();
            model.Products = await repository.GetProductsAsync();
            return View(model);
        }

        await repository.CreatePurchaseAsync(model, User.GetUserId());

        TempData["Success"] = "Purchase order recorded! Stock quantity and expiry batch updated.";
        return RedirectToAction("Index");
    }
}
