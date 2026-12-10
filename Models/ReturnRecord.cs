using System.ComponentModel.DataAnnotations;

namespace Storezen.Models;

public enum ReturnStatus
{
    Pending,
    Approved,
    Refunded,
    Rejected
}

public class ReturnRecord
{
    public int Id { get; set; }

    [Required]
    public int SaleId { get; set; }

    [Required]
    public int ProductId { get; set; }

    [Range(1, int.MaxValue)]
    public int Quantity { get; set; }

    [Required, StringLength(255)]
    public string Reason { get; set; } = string.Empty;

    [Range(0, double.MaxValue)]
    public decimal RefundAmount { get; set; }

    public bool RestockItem { get; set; } = true;

    public ReturnStatus Status { get; set; } = ReturnStatus.Refunded;

    public DateTime ReturnDate { get; set; } = DateTime.UtcNow;

    public Sale? Sale { get; set; }
    public Product? Product { get; set; }
}
