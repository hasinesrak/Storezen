using System.ComponentModel.DataAnnotations;

namespace Storezen.Models;

public enum StockAlertType
{
    LowStock,
    OutOfStock,
    ExpiringSoon,
    Expired
}

public class StockAlert
{
    public int Id { get; set; }

    [Required]
    public int ProductId { get; set; }

    public StockAlertType AlertType { get; set; }

    [Required, StringLength(255)]
    public string Message { get; set; } = string.Empty;

    public bool IsResolved { get; set; }

    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;

    public DateTime? ResolvedAt { get; set; }

    public Product? Product { get; set; }
}
