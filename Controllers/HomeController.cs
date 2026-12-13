using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Storezen.Data;
using Storezen.Models;
using Storezen.Services;

namespace Storezen.Controllers;

[Authorize]
public class HomeController(
    IDatabaseHealthService databaseHealthService,
    IStoreRepository storeRepository,
    IPaymentGatewayService paymentGatewayService) : Controller
{
    public async Task<IActionResult> Index(CancellationToken cancellationToken)
    {
        var dbStatus = await databaseHealthService.CheckConnectionAsync(cancellationToken);
        DashboardViewModel model;

        if (dbStatus.IsConnected)
        {
            model = await storeRepository.GetDashboardAsync();
        }
        else
        {
            model = new DashboardViewModel();
        }

        model.DatabaseStatus = dbStatus;
        model.SslCommerzLiveSandbox = paymentGatewayService.IsSslCommerzLiveConfigured;
        model.StripeLiveSandbox = paymentGatewayService.IsStripeLiveConfigured;
        return View(model);
    }

    public async Task<IActionResult> SystemHealth(CancellationToken cancellationToken)
    {
        var dbStatus = await databaseHealthService.CheckConnectionAsync(cancellationToken);
        ViewBag.SslCommerzLive = paymentGatewayService.IsSslCommerzLiveConfigured;
        ViewBag.StripeLive = paymentGatewayService.IsStripeLiveConfigured;
        ViewBag.UsdRate = paymentGatewayService.UsdExchangeRate;
        return View(dbStatus);
    }
}
