using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Storezen.Models;
using Storezen.Services;

namespace Storezen.Controllers;

[Authorize]
public class ReturnsController(IStoreRepository repository) : Controller
{
    public async Task<IActionResult> Index()
    {
        var returns = await repository.GetReturnsAsync();
        return View(returns);
    }

    [HttpGet]
    public async Task<IActionResult> Create() => View(await WithLookupsAsync(new CreateReturnViewModel()));

    [HttpPost]
    public async Task<IActionResult> Create(CreateReturnViewModel model)
    {
        if (!ModelState.IsValid)
            return View(await WithLookupsAsync(model));

        await repository.CreateReturnAsync(model);
        TempData["Success"] = model.RestockItem
            ? "Return & refund processed and item restocked into inventory."
            : "Return & refund processed (item not restocked).";
        return RedirectToAction("Index");
    }

    private async Task<CreateReturnViewModel> WithLookupsAsync(CreateReturnViewModel model)
    {
        model.Sales = (await repository.GetSalesAsync()).Where(s => s.PaymentStatus == PaymentStatus.Paid).ToList();
        model.Products = await repository.GetProductsAsync();
        return model;
    }
}
