using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Storezen.Models;
using Storezen.Services;

namespace Storezen.Controllers;

[Authorize]
public class SuppliersController(IStoreRepository repository) : Controller
{
    public async Task<IActionResult> Index()
    {
        var suppliers = await repository.GetSuppliersAsync();
        return View(suppliers);
    }

    [HttpPost]
    public async Task<IActionResult> Create(Supplier supplier)
    {
        if (string.IsNullOrWhiteSpace(supplier.Name) || string.IsNullOrWhiteSpace(supplier.Phone))
        {
            TempData["Error"] = "Supplier name and phone are required.";
            return RedirectToAction("Index");
        }

        await repository.CreateSupplierAsync(supplier);
        TempData["Success"] = $"Supplier '{supplier.Name}' added.";
        return RedirectToAction("Index");
    }

    [HttpPost]
    public async Task<IActionResult> Delete(int id)
    {
        await repository.DeleteSupplierAsync(id);
        TempData["Success"] = "Supplier removed.";
        return RedirectToAction("Index");
    }
}
