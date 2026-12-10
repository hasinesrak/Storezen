using System.ComponentModel.DataAnnotations;

namespace Storezen.Models;

public enum PaymentMethod
{
    Cash,
    Card,
    MobileBanking
}

public enum SaleStatus
{
    Completed,
    PartiallyReturned,
    Refunded
}

public class Sale
{
    public int Id { get; set; }

    [Required, StringLength(50)]
    public string InvoiceNumber { get; set; } = string.Empty;

    public int? CustomerId { get; set; }

    public int? CreatedBy { get; set; }

    public DateTime SaleDate { get; set; } = DateTime.UtcNow;

    [Range(0, double.MaxValue)]
    public decimal Subtotal { get; set; }

    [Range(0, double.MaxValue)]
    public decimal DiscountAmount { get; set; }

    [Range(0, double.MaxValue)]
    public decimal TotalAmount { get; set; }

    public PaymentMethod PaymentMethod { get; set; } = PaymentMethod.Cash;

    public SaleStatus Status { get; set; } = SaleStatus.Completed;

    public Customer? Customer { get; set; }
    public ICollection<SaleItem> Items { get; set; } = [];
    public ICollection<ReturnRecord> Returns { get; set; } = [];
}
