using System.ComponentModel.DataAnnotations;

namespace Storezen.Models;

public enum PaymentGatewayType
{
    Cash,
    SSLCommerz,
    Stripe
}

public enum PaymentTransactionStatus
{
    Pending,
    Paid,
    Failed,
    Cancelled,
    Refunded
}

public class PaymentTransaction
{
    public int Id { get; set; }

    [Required]
    public int SaleId { get; set; }

    public PaymentGatewayType Gateway { get; set; } = PaymentGatewayType.Cash;

    [Required, StringLength(50)]
    public string PaymentChannel { get; set; } = "Cash"; // bKash, Rocket, Nagad, LocalCard, StripeCard, Cash

    [Required, StringLength(10)]
    public string Currency { get; set; } = "BDT";

    [Range(0, double.MaxValue)]
    public decimal Amount { get; set; }

    [Required, StringLength(100)]
    public string MerchantTranId { get; set; } = string.Empty;

    [StringLength(120)]
    public string? GatewaySessionId { get; set; }

    [StringLength(120)]
    public string? GatewayTranId { get; set; }

    [StringLength(120)]
    public string? ValidationId { get; set; }

    public PaymentTransactionStatus Status { get; set; } = PaymentTransactionStatus.Pending;

    public bool IsSandbox { get; set; } = true;

    public string? Notes { get; set; }

    public DateTime? PaidAt { get; set; }

    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;

    // Joined display fields
    public string? InvoiceNumber { get; set; }
    public string? CustomerName { get; set; }
}
