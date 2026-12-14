using Storezen.Models;

namespace Storezen.Services;

public interface IAiAssistantService
{
    bool IsGroqConfigured { get; }
    string GroqModel { get; }

    Task<AiAssistantViewModel> GetAssistantViewModelAsync(int? sessionId = null);
    Task<int> CreateSessionAsync(int? userId, string title = "New Store Chat");
    Task DeleteSessionAsync(int sessionId);
    Task<string> AskQuestionAsync(int sessionId, string userQuestion);
    Task AcknowledgeInsightAsync(int insightId);
    Task GenerateFreshInsightsAsync();
}
