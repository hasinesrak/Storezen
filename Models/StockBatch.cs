using System.ComponentModel.DataAnnotations;

namespace Storezen.Models;

public class StockBatch
{
    public int Id { get; set; }

    [Required]
    public int ProductId { get; set; }

    public int? PurchaseId { get; set; }

    [Required, StringLength(60)]
    public string BatchNumber { get; set; } = string.Empty;

    [Range(1, int.MaxValue)]
    public int QuantityReceived { get; set; }

    [Range(0, int.MaxValue)]
    public int QuantityRemaining { get; set; }

    public DateOnly? ExpiryDate { get; set; }

    public DateTime ReceivedAt { get; set; } = DateTime.UtcNow;

    public Product? Product { get; set; }
    public Purchase? Purchase { get; set; }

    public bool IsExpired =>
        ExpiryDate.HasValue && ExpiryDate.Value < DateOnly.FromDateTime(DateTime.Today);
}
