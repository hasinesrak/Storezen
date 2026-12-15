using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Storezen.Models;
using Storezen.Services;

namespace Storezen.Controllers;

[Authorize]
public class CategoriesController(IStoreRepository repository) : Controller
{
    public async Task<IActionResult> Index()
    {
        var categories = await repository.GetCategoriesAsync();
        return View(categories);
    }

    [HttpPost]
    public async Task<IActionResult> Create(Category category)
    {
        if (string.IsNullOrWhiteSpace(category.Name))
        {
            TempData["Error"] = "Category name is required.";
            return RedirectToAction("Index");
        }

        await repository.CreateCategoryAsync(category);
        TempData["Success"] = $"Category '{category.Name}' added.";
        return RedirectToAction("Index");
    }

    [HttpPost]
    public async Task<IActionResult> Delete(int id)
    {
        try
        {
            await repository.DeleteCategoryAsync(id);
            TempData["Success"] = "Category deleted.";
        }
        catch
        {
            TempData["Error"] = "Cannot delete category because products are linked to it.";
        }
        return RedirectToAction("Index");
    }
}
