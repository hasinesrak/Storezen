using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Storezen.Models;
using Storezen.Services;

namespace Storezen.Controllers;

[Authorize]
public class CustomersController(IStoreRepository repository) : Controller
{
    public async Task<IActionResult> Index()
    {
        var customers = await repository.GetCustomersAsync();
        return View(customers);
    }

    [HttpPost]
    public async Task<IActionResult> Create(Customer customer)
    {
        if (string.IsNullOrWhiteSpace(customer.FullName) || string.IsNullOrWhiteSpace(customer.Phone))
        {
            TempData["Error"] = "Customer name and phone are required.";
            return RedirectToAction("Index");
        }

        await repository.CreateCustomerAsync(customer);
        TempData["Success"] = $"Customer '{customer.FullName}' added.";
        return RedirectToAction("Index");
    }
}
