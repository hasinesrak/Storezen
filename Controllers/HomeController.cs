using Microsoft.AspNetCore.Mvc;
using Storezen.Data;

namespace Storezen.Controllers;

public class HomeController(IDatabaseHealthService databaseHealthService) : Controller
{
    public async Task<IActionResult> Index(CancellationToken cancellationToken)
    {
        var status = await databaseHealthService.CheckConnectionAsync(cancellationToken);
        return View(status);
    }
}
