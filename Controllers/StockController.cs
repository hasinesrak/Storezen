using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Storezen.Services;

namespace Storezen.Controllers;

[Authorize]
public class StockController(IStoreRepository repository) : Controller
{
    public async Task<IActionResult> Batches()
    {
        var batches = await repository.GetStockBatchesAsync();
        return View(batches);
    }

    public async Task<IActionResult> Alerts()
    {
        var alerts = await repository.GetStockAlertsAsync();
        return View(alerts);
    }

    [HttpPost]
    public async Task<IActionResult> RefreshAlerts()
    {
        var created = await repository.RefreshStockAlertsAsync();
        TempData["Success"] = created > 0
            ? $"Alert scan completed: {created} new stock/expiry alert(s) created."
            : "Alert scan completed: no new alerts found.";
        return RedirectToAction("Alerts");
    }

    [HttpPost]
    public async Task<IActionResult> ResolveAlert(int id)
    {
        await repository.ResolveAlertAsync(id);
        TempData["Success"] = "Alert marked as resolved.";
        return RedirectToAction("Alerts");
    }

    public async Task<IActionResult> Restock()
    {
        var suggestions = await repository.GetRestockSuggestionsAsync();
        return View(suggestions);
    }
}
