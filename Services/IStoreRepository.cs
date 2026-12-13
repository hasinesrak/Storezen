using Storezen.Models;

namespace Storezen.Services;

public interface IStoreRepository
{
    // Dashboard & Alerts
    Task<DashboardViewModel> GetDashboardAsync();
    Task<int> GetOpenAlertCountAsync();

    // Categories
    Task<List<Category>> GetCategoriesAsync();
    Task CreateCategoryAsync(Category category);
    Task DeleteCategoryAsync(int id);

    // Products
    Task<List<Product>> GetProductsAsync(string? search = null, int? categoryId = null, bool lowStockOnly = false);
    Task<Product?> GetProductByIdAsync(int id);
    Task CreateProductAsync(Product product);
    Task UpdateProductAsync(Product product);
    Task DeleteProductAsync(int id);

    // Suppliers
    Task<List<Supplier>> GetSuppliersAsync();
    Task CreateSupplierAsync(Supplier supplier);
    Task DeleteSupplierAsync(int id);

    // Purchases & Batches
    Task<List<Purchase>> GetPurchasesAsync();
    Task<int> CreatePurchaseAsync(CreatePurchaseViewModel model, int? userId);
    Task<List<StockBatch>> GetStockBatchesAsync();
    Task<List<StockAlert>> GetStockAlertsAsync(bool unresolvedOnly = false);
    Task<int> RefreshStockAlertsAsync();
    Task ResolveAlertAsync(int alertId);
    Task<List<RestockSuggestionViewModel>> GetRestockSuggestionsAsync();

    // Customers
    Task<List<Customer>> GetCustomersAsync();
    Task<Customer?> GetCustomerByIdAsync(int id);
    Task CreateCustomerAsync(Customer customer);

    // Sales & Payments
    Task<List<Sale>> GetSalesAsync();
    Task<Sale?> GetSaleDetailsAsync(int saleId);
    Task<(int SaleId, string InvoiceNumber, decimal TotalBdt)> CreatePendingSaleAsync(
        CreateSaleViewModel model,
        PaymentMethod paymentMethod,
        string paymentChannel,
        string currency,
        int? userId,
        bool markPaidImmediately);
    Task MarkSalePaidAndDeductStockAsync(int saleId);
    Task MarkSaleFailedAsync(int saleId, SaleStatus status);

    Task<List<PaymentTransaction>> GetPaymentTransactionsAsync();
    Task<PaymentTransaction?> GetPaymentByMerchantTranIdAsync(string merchantTranId);
    Task CreatePaymentTransactionAsync(PaymentTransaction tx);
    Task UpdatePaymentTransactionStatusAsync(
        string merchantTranId,
        PaymentTransactionStatus status,
        string? gatewayTranId = null,
        string? validationId = null,
        string? notes = null);

    // Returns
    Task<List<ReturnRecord>> GetReturnsAsync();
    Task CreateReturnAsync(CreateReturnViewModel model);

    // Reports
    Task<RevenueReportViewModel> GetRevenueReportAsync();

    // Users & Auth
    Task<User?> AuthenticateUserAsync(string email, string password);
    Task<User?> GetUserByIdAsync(int id);
    Task<List<User>> GetUsersAsync();
    Task CreateUserAsync(User user);
    Task UpdateUserProfileAsync(int userId, string fullName, string email);
    Task<bool> ChangeUserPasswordAsync(int userId, string currentPassword, string newPassword);
}
