using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Storezen.Services;

namespace Storezen.Controllers;

[Authorize]
public class ReportsController(IStoreRepository repository) : Controller
{
    public async Task<IActionResult> Index()
    {
        var report = await repository.GetRevenueReportAsync();
        return View(report);
    }
}
