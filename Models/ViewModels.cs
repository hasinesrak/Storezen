using System.ComponentModel.DataAnnotations;
using Storezen.Data;

namespace Storezen.Models;

public class DashboardViewModel
{
    public decimal TodayRevenue { get; set; }
    public decimal TotalNetRevenue { get; set; }
    public decimal TotalGrossProfit { get; set; }
    public decimal ProfitMarginPercent { get; set; }
    public int TotalPaidOrders { get; set; }
    public int TotalProducts { get; set; }
    public int LowStockCount { get; set; }
    public int ExpiringSoonCount { get; set; }
    public int OpenAlertsCount { get; set; }

    // Payment gateway breakdown
    public decimal SslCommerzTotalBdt { get; set; }
    public int SslCommerzCount { get; set; }
    public decimal StripeTotalBdt { get; set; }
    public int StripeCount { get; set; }
    public decimal CashTotalBdt { get; set; }
    public int CashCount { get; set; }

    public bool SslCommerzLiveSandbox { get; set; }
    public bool StripeLiveSandbox { get; set; }
    public DatabaseStatus DatabaseStatus { get; set; } = new(false, "", 0, "", null, 0, null);

    public List<StockAlert> UrgentAlerts { get; set; } = [];
    public List<Sale> RecentSales { get; set; } = [];
    public List<PaymentTransaction> RecentPayments { get; set; } = [];
    public List<AiInsight> ActiveInsights { get; set; } = [];
    public List<DailyChartPoint> Last7DaysTrend { get; set; } = [];
}

public class DailyChartPoint
{
    public string DateLabel { get; set; } = string.Empty;
    public decimal Revenue { get; set; }
    public decimal Profit { get; set; }
}

public class UserSettingsViewModel
{
    public int UserId { get; set; }

    [Required, StringLength(100)]
    public string FullName { get; set; } = string.Empty;

    [Required, EmailAddress, StringLength(120)]
    public string Email { get; set; } = string.Empty;

    public string Role { get; set; } = "Admin";

    public string? CurrentPassword { get; set; }
    public string? NewPassword { get; set; }
    public string? ConfirmPassword { get; set; }

    public decimal UsdExchangeRate { get; set; } = 120m;
    public bool SslCommerzConfigured { get; set; }
    public bool StripeConfigured { get; set; }
}

public class CreateSaleViewModel
{
    public int? CustomerId { get; set; }
    public int ProductId { get; set; }

    [Range(1, 1000)]
    public int Quantity { get; set; } = 1;

    [Range(0, double.MaxValue)]
    public decimal DiscountAmount { get; set; }

    [Required]
    public string PaymentOption { get; set; } = "SSLCommerz_bKash"; // Cash, SSLCommerz_bKash, SSLCommerz_Rocket, SSLCommerz_Nagad, Stripe_International

    public List<Customer> Customers { get; set; } = [];
    public List<Product> Products { get; set; } = [];
}

public class CreatePurchaseViewModel
{
    [Required]
    public int SupplierId { get; set; }

    [Required]
    public int ProductId { get; set; }

    [Range(1, 10000)]
    public int Quantity { get; set; } = 10;

    [Range(0.01, double.MaxValue)]
    public decimal UnitCost { get; set; }

    public DateOnly? ExpiryDate { get; set; }

    [StringLength(255)]
    public string? Notes { get; set; }

    public List<Supplier> Suppliers { get; set; } = [];
    public List<Product> Products { get; set; } = [];
}

public class CreateReturnViewModel
{
    [Required]
    public int SaleId { get; set; }

    [Required]
    public int ProductId { get; set; }

    [Range(1, 1000)]
    public int Quantity { get; set; } = 1;

    [Required, StringLength(255)]
    public string Reason { get; set; } = "Defective item / Customer return";

    [Range(0, double.MaxValue)]
    public decimal RefundAmount { get; set; }

    public bool RestockItem { get; set; } = true;

    public List<Sale> Sales { get; set; } = [];
    public List<Product> Products { get; set; } = [];
}

public class RestockSuggestionViewModel
{
    public int ProductId { get; set; }
    public string Sku { get; set; } = string.Empty;
    public string ProductName { get; set; } = string.Empty;
    public string CategoryName { get; set; } = string.Empty;
    public int CurrentStock { get; set; }
    public int ReorderLevel { get; set; }
    public int UnitsSoldLast30Days { get; set; }
    public int RecommendedOrderQty { get; set; }
    public decimal EstimatedRestockCost { get; set; }
}

public class RevenueReportViewModel
{
    public decimal GrossSales { get; set; }
    public decimal TotalDiscounts { get; set; }
    public decimal TotalRefunds { get; set; }
    public decimal NetRevenue { get; set; }
    public decimal TotalCostOfGoods { get; set; }
    public decimal GrossProfit { get; set; }
    public decimal ProfitMarginPercent { get; set; }
    public int CompletedSalesCount { get; set; }
    public int ReturnsCount { get; set; }

    public List<GatewaySummaryRow> GatewayBreakdown { get; set; } = [];
    public List<TopProductRow> TopProducts { get; set; } = [];
}

public class GatewaySummaryRow
{
    public string Gateway { get; set; } = string.Empty;
    public string Channel { get; set; } = string.Empty;
    public string Currency { get; set; } = "BDT";
    public int TransactionCount { get; set; }
    public decimal TotalAmount { get; set; }
}

public class TopProductRow
{
    public string Sku { get; set; } = string.Empty;
    public string ProductName { get; set; } = string.Empty;
    public int UnitsSold { get; set; }
    public decimal Revenue { get; set; }
    public decimal Profit { get; set; }
}

public class SandboxCheckoutViewModel
{
    public int SaleId { get; set; }
    public string InvoiceNumber { get; set; } = string.Empty;
    public string MerchantTranId { get; set; } = string.Empty;
    public string Gateway { get; set; } = string.Empty; // SSLCommerz or Stripe
    public string Channel { get; set; } = string.Empty; // bKash, Rocket, Nagad, StripeCard
    public string Currency { get; set; } = "BDT";
    public decimal Amount { get; set; }
    public string CustomerName { get; set; } = "Walk-in Customer";
    public string CustomerPhone { get; set; } = "01700-000000";
}

public class AiAssistantViewModel
{
    public List<AiChatSession> Sessions { get; set; } = [];
    public AiChatSession? ActiveSession { get; set; }
    public List<AiChatMessage> Messages { get; set; } = [];
    public List<AiInsight> Insights { get; set; } = [];
}

public class LoginViewModel
{
    [Required, EmailAddress]
    public string Email { get; set; } = "admin@storezen.com";

    [Required, DataType(DataType.Password)]
    public string Password { get; set; } = "admin123";
}
