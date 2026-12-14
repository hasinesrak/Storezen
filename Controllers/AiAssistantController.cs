using System.Security.Claims;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Storezen.Services;

namespace Storezen.Controllers;

[Authorize]
public class AiAssistantController(IAiAssistantService aiService) : Controller
{
    public async Task<IActionResult> Index(int? sessionId = null)
    {
        var vm = await aiService.GetAssistantViewModelAsync(sessionId);
        ViewBag.GroqConfigured = aiService.IsGroqConfigured;
        ViewBag.GroqModel = aiService.GroqModel;
        return View(vm);
    }

    [HttpPost]
    public async Task<IActionResult> NewSession()
    {
        int? userId = int.TryParse(User.FindFirstValue(ClaimTypes.NameIdentifier), out var uid) ? uid : null;
        var id = await aiService.CreateSessionAsync(userId, $"New Chat {DateTime.Now:MMM dd HH:mm}");
        return RedirectToAction("Index", new { sessionId = id });
    }

    [HttpPost]
    public async Task<IActionResult> Ask(int sessionId, string question)
    {
        if (!string.IsNullOrWhiteSpace(question))
        {
            await aiService.AskQuestionAsync(sessionId, question.Trim());
        }
        return RedirectToAction("Index", new { sessionId });
    }

    [HttpPost]
    public async Task<IActionResult> AcknowledgeInsight(int id)
    {
        await aiService.AcknowledgeInsightAsync(id);
        TempData["Success"] = "AI insight acknowledged.";
        return RedirectToAction("Index");
    }

    [HttpPost]
    public async Task<IActionResult> GenerateInsight()
    {
        await aiService.GenerateFreshInsightsAsync();
        TempData["Success"] = "Generated fresh AI restock insight from live database.";
        return RedirectToAction("Index");
    }

    // =========================================================================
    // JSON API Endpoints for Full Chat Workspace & Floating Chat Bubble
    // =========================================================================
    [HttpGet]
    public async Task<IActionResult> WidgetState(int? sessionId = null)
    {
        var vm = await aiService.GetAssistantViewModelAsync(sessionId);
        return Json(new
        {
            groqConfigured = aiService.IsGroqConfigured,
            model = aiService.GroqModel,
            activeSessionId = vm.ActiveSession?.Id,
            activeSessionTitle = vm.ActiveSession?.Title ?? "Store Analytics Chat",
            sessions = vm.Sessions.Select(s => new
            {
                id = s.Id,
                title = s.Title,
                updatedAt = s.UpdatedAt.ToString("MMM dd, HH:mm")
            }),
            messages = vm.Messages.Select(m => new
            {
                id = m.Id,
                sender = m.Sender.ToString(),
                message = m.Message,
                createdAt = m.CreatedAt.ToString("HH:mm")
            })
        });
    }

    [HttpPost]
    public async Task<IActionResult> WidgetNewSession()
    {
        int? userId = int.TryParse(User.FindFirstValue(ClaimTypes.NameIdentifier), out var uid) ? uid : null;
        var id = await aiService.CreateSessionAsync(userId, $"New Chat {DateTime.Now:MMM dd HH:mm}");
        return await WidgetState(id);
    }

    [HttpPost]
    public async Task<IActionResult> WidgetDeleteSession(int sessionId)
    {
        await aiService.DeleteSessionAsync(sessionId);
        return await WidgetState(null);
    }

    public record WidgetAskRequest(int SessionId, string Question);

    [HttpPost]
    public async Task<IActionResult> WidgetAsk([FromBody] WidgetAskRequest req)
    {
        if (req is null || string.IsNullOrWhiteSpace(req.Question))
            return BadRequest(new { error = "Question is required." });

        await aiService.AskQuestionAsync(req.SessionId, req.Question.Trim());
        return await WidgetState(req.SessionId);
    }
}
