using System.Security.Claims;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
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

        int? userId = int.TryParse(User.FindFirstValue(ClaimTypes.NameIdentifier), out var uid) ? uid : null;
        await repository.CreatePurchaseAsync(model, userId);

        TempData["Success"] = "Purchase order recorded! Stock quantity and expiry batch updated.";
        return RedirectToAction("Index");
    }
}
