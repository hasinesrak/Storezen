using System.ComponentModel.DataAnnotations;

namespace Storezen.Models;

public enum PaymentMethod
{
    Cash,
    Card,
    MobileBanking,
    SSLCommerz,
    Stripe
}

public enum PaymentStatus
{
    Pending,
    Paid,
    Failed,
    Refunded
}

public enum SaleStatus
{
    PendingPayment,
    Completed,
    PartiallyReturned,
    Refunded,
    Cancelled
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

    [StringLength(10)]
    public string Currency { get; set; } = "BDT";

    public PaymentMethod PaymentMethod { get; set; } = PaymentMethod.Cash;

    [StringLength(50)]
    public string PaymentChannel { get; set; } = "Cash";

    public PaymentStatus PaymentStatus { get; set; } = PaymentStatus.Paid;

    public SaleStatus Status { get; set; } = SaleStatus.Completed;

    public Customer? Customer { get; set; }
    public ICollection<SaleItem> Items { get; set; } = [];
    public ICollection<ReturnRecord> Returns { get; set; } = [];
    public PaymentTransaction? LatestPayment { get; set; }
}
