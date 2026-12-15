using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Storezen.Models;
using Storezen.Services;

namespace Storezen.Controllers;

[Authorize]
public class ProductsController(IStoreRepository repository, IWebHostEnvironment env) : Controller
{
    private static readonly string[] AllowedExtensions = [".jpg", ".jpeg", ".png", ".webp", ".svg"];

    public async Task<IActionResult> Index(string? search, int? categoryId, bool lowStockOnly = false)
    {
        ViewBag.Search = search;
        ViewBag.CategoryId = categoryId;
        ViewBag.LowStockOnly = lowStockOnly;
        ViewBag.Categories = await repository.GetCategoriesAsync();

        var products = await repository.GetProductsAsync(search, categoryId, lowStockOnly);
        return View(products);
    }

    [HttpGet]
    public async Task<IActionResult> Create()
    {
        ViewBag.Categories = await repository.GetCategoriesAsync();
        return View(new Product { ReorderLevel = 10 });
    }

    [HttpPost]
    public async Task<IActionResult> Create(Product product, IFormFile? imageFile)
    {
        if (!ModelState.IsValid)
        {
            ViewBag.Categories = await repository.GetCategoriesAsync();
            return View(product);
        }

        var uploadedPath = await SaveUploadedImageAsync(imageFile);
        if (!string.IsNullOrWhiteSpace(uploadedPath))
            product.ImageUrl = uploadedPath;

        await repository.CreateProductAsync(product);
        TempData["Success"] = $"Product '{product.Name}' created.";
        return RedirectToAction("Index");
    }

    [HttpGet]
    public async Task<IActionResult> Edit(int id)
    {
        var product = await repository.GetProductByIdAsync(id);
        if (product is null) return NotFound();

        ViewBag.Categories = await repository.GetCategoriesAsync();
        return View(product);
    }

    [HttpPost]
    public async Task<IActionResult> Edit(Product product, IFormFile? imageFile)
    {
        if (!ModelState.IsValid)
        {
            ViewBag.Categories = await repository.GetCategoriesAsync();
            return View(product);
        }

        var uploadedPath = await SaveUploadedImageAsync(imageFile);
        if (!string.IsNullOrWhiteSpace(uploadedPath))
            product.ImageUrl = uploadedPath;

        await repository.UpdateProductAsync(product);
        TempData["Success"] = $"Product '{product.Name}' updated.";
        return RedirectToAction("Index");
    }

    [HttpPost]
    public async Task<IActionResult> Delete(int id)
    {
        await repository.DeleteProductAsync(id);
        TempData["Success"] = "Product deactivated.";
        return RedirectToAction("Index");
    }

    private async Task<string?> SaveUploadedImageAsync(IFormFile? imageFile)
    {
        if (imageFile is null || imageFile.Length == 0) return null;

        var ext = Path.GetExtension(imageFile.FileName).ToLowerInvariant();
        if (!AllowedExtensions.Contains(ext)) return null;

        var uploadsDir = Path.Combine(env.WebRootPath, "uploads", "products");
        Directory.CreateDirectory(uploadsDir);

        var fileName = $"{Guid.NewGuid():N}{ext}";
        var fullPath = Path.Combine(uploadsDir, fileName);

        await using var stream = System.IO.File.Create(fullPath);
        await imageFile.CopyToAsync(stream);

        return $"/uploads/products/{fileName}";
    }
}
