using System.ComponentModel.DataAnnotations;

namespace Storezen.Models;

public class AiChatSession
{
    public int Id { get; set; }

    public int? UserId { get; set; }

    [Required, StringLength(150)]
    public string Title { get; set; } = "New Store Chat";

    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;

    public DateTime UpdatedAt { get; set; } = DateTime.UtcNow;

    public User? User { get; set; }
    public ICollection<AiChatMessage> Messages { get; set; } = [];
}
