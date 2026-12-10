using System.ComponentModel.DataAnnotations;

namespace Storezen.Models;

public enum AiMessageSender
{
    User,
    Assistant
}

public class AiChatMessage
{
    public int Id { get; set; }

    [Required]
    public int SessionId { get; set; }

    public AiMessageSender Sender { get; set; }

    [Required]
    public string Message { get; set; } = string.Empty;

    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;

    public AiChatSession? Session { get; set; }
}
