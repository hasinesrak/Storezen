using System.ComponentModel.DataAnnotations;

namespace Storezen.Models;

public enum AiInsightType
{
    RestockAdvice,
    ExpiryAction,
    RevenueSummary,
    ReturnInsight
}

public class AiInsight
{
    public int Id { get; set; }

    public AiInsightType InsightType { get; set; }

    public int? ProductId { get; set; }

    [Required]
    public string Summary { get; set; } = string.Empty;

    public bool IsAcknowledged { get; set; }

    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;

    public Product? Product { get; set; }
}
