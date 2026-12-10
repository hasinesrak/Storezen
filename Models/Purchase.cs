using System.ComponentModel.DataAnnotations;

namespace Storezen.Models;

public enum PurchaseStatus
{
    Pending,
    Received,
    Cancelled
}

public class Purchase
{
    public int Id { get; set; }

    [Required, StringLength(50)]
    public string PurchaseNumber { get; set; } = string.Empty;

    [Required]
    public int SupplierId { get; set; }

    public int? CreatedBy { get; set; }

    public DateTime PurchaseDate { get; set; } = DateTime.UtcNow;

    [Range(0, double.MaxValue)]
    public decimal TotalAmount { get; set; }

    public PurchaseStatus Status { get; set; } = PurchaseStatus.Received;

    [StringLength(255)]
    public string? Notes { get; set; }

    public Supplier? Supplier { get; set; }
    public ICollection<PurchaseItem> Items { get; set; } = [];
}
