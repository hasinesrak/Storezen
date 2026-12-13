using System.Security.Claims;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Storezen.Models;
using Storezen.Services;

namespace Storezen.Controllers;

public class AccountController(IStoreRepository repository, IPaymentGatewayService paymentGateway) : Controller
{
    [AllowAnonymous]
    [HttpGet]
    public IActionResult Login(string? returnUrl = null)
    {
        if (User.Identity?.IsAuthenticated == true)
            return RedirectToAction("Index", "Home");

        ViewBag.ReturnUrl = returnUrl;
        return View(new LoginViewModel());
    }

    [AllowAnonymous]
    [HttpPost]
    public async Task<IActionResult> Login(LoginViewModel model, string? returnUrl = null)
    {
        ViewBag.ReturnUrl = returnUrl;
        if (!ModelState.IsValid)
            return View(model);

        var user = await repository.AuthenticateUserAsync(model.Email, model.Password);
        if (user is null)
        {
            ModelState.AddModelError(string.Empty, "Invalid email or password.");
            return View(model);
        }

        await SignInUserAsync(user);
        TempData["Success"] = $"Welcome back, {user.FullName} ({user.Role}).";

        if (!string.IsNullOrWhiteSpace(returnUrl) && Url.IsLocalUrl(returnUrl))
            return Redirect(returnUrl);

        return RedirectToAction("Index", "Home");
    }

    [Authorize]
    [HttpPost]
    public async Task<IActionResult> Logout()
    {
        await HttpContext.SignOutAsync(CookieAuthenticationDefaults.AuthenticationScheme);
        TempData["Success"] = "You have been signed out.";
        return RedirectToAction("Login");
    }

    [Authorize]
    [HttpGet]
    public IActionResult AccessDenied()
    {
        return View();
    }

    [Authorize]
    [HttpGet]
    public async Task<IActionResult> Settings()
    {
        var user = await GetActiveUserAsync();
        if (user is null) return RedirectToAction("Login");

        var vm = new UserSettingsViewModel
        {
            UserId = user.Id,
            FullName = user.FullName,
            Email = user.Email,
            Role = user.Role.ToString(),
            UsdExchangeRate = paymentGateway.UsdExchangeRate,
            SslCommerzConfigured = paymentGateway.IsSslCommerzLiveConfigured,
            StripeConfigured = paymentGateway.IsStripeLiveConfigured
        };
        return View(vm);
    }

    [Authorize]
    [HttpPost]
    public async Task<IActionResult> UpdateProfile(UserSettingsViewModel model)
    {
        var currentUserId = GetCurrentUserId();
        if (currentUserId is null) return RedirectToAction("Login");

        if (string.IsNullOrWhiteSpace(model.FullName) || string.IsNullOrWhiteSpace(model.Email))
        {
            TempData["Error"] = "Full name and email are required.";
            return RedirectToAction("Settings");
        }

        await repository.UpdateUserProfileAsync(currentUserId.Value, model.FullName, model.Email);

        var updated = await repository.GetUserByIdAsync(currentUserId.Value);
        if (updated is not null)
            await SignInUserAsync(updated);

        TempData["Success"] = "Profile settings updated successfully.";
        return RedirectToAction("Settings");
    }

    [Authorize]
    [HttpPost]
    public async Task<IActionResult> ChangePassword(UserSettingsViewModel model)
    {
        var currentUserId = GetCurrentUserId();
        if (currentUserId is null) return RedirectToAction("Login");

        if (string.IsNullOrWhiteSpace(model.CurrentPassword) || string.IsNullOrWhiteSpace(model.NewPassword))
        {
            TempData["Error"] = "Please enter both your current and new password.";
            return RedirectToAction("Settings");
        }

        if (model.NewPassword != model.ConfirmPassword)
        {
            TempData["Error"] = "New password and confirmation do not match.";
            return RedirectToAction("Settings");
        }

        var changed = await repository.ChangeUserPasswordAsync(currentUserId.Value, model.CurrentPassword, model.NewPassword);
        if (!changed)
        {
            TempData["Error"] = "Current password is incorrect.";
            return RedirectToAction("Settings");
        }

        TempData["Success"] = "Password updated successfully.";
        return RedirectToAction("Settings");
    }

    [Authorize(Roles = "Admin")]
    public async Task<IActionResult> Users()
    {
        var users = await repository.GetUsersAsync();
        return View(users);
    }

    [Authorize(Roles = "Admin")]
    [HttpPost]
    public async Task<IActionResult> CreateUser(User user)
    {
        if (string.IsNullOrWhiteSpace(user.FullName) || string.IsNullOrWhiteSpace(user.Email) || string.IsNullOrWhiteSpace(user.PasswordHash))
        {
            TempData["Error"] = "Name, email, and password are required.";
            return RedirectToAction("Users");
        }

        await repository.CreateUserAsync(user);
        TempData["Success"] = $"User {user.FullName} created.";
        return RedirectToAction("Users");
    }

    private int? GetCurrentUserId() =>
        int.TryParse(User.FindFirstValue(ClaimTypes.NameIdentifier), out var uid) ? uid : null;

    private async Task<User?> GetActiveUserAsync()
    {
        var uid = GetCurrentUserId();
        return uid.HasValue ? await repository.GetUserByIdAsync(uid.Value) : null;
    }

    private async Task SignInUserAsync(User user)
    {
        var claims = new List<Claim>
        {
            new(ClaimTypes.NameIdentifier, user.Id.ToString()),
            new(ClaimTypes.Name, user.FullName),
            new(ClaimTypes.Email, user.Email),
            new(ClaimTypes.Role, user.Role.ToString())
        };

        var identity = new ClaimsIdentity(claims, CookieAuthenticationDefaults.AuthenticationScheme);
        await HttpContext.SignInAsync(
            CookieAuthenticationDefaults.AuthenticationScheme,
            new ClaimsPrincipal(identity));
    }
}
