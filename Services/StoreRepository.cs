using System.Data;
using MySqlConnector;
using Storezen.Data;
using Storezen.Models;

namespace Storezen.Services;

public class StoreRepository(IDbConnectionFactory connectionFactory) : IStoreRepository
{
    private Task<MySqlConnection> OpenConnectionAsync() => connectionFactory.OpenAsync();

    // =========================================================================
    // ROW MAPPERS (one place per entity, reused by every query)
    // =========================================================================
    private static Product MapProduct(MySqlDataReader r) => new()
    {
        Id = r.GetInt32("id"),
        CategoryId = r.GetInt32("category_id"),
        Sku = r.GetString("sku"),
        Name = r.GetString("name"),
        Brand = r.GetStringOrNull("brand"),
        ImageUrl = r.GetStringOrNull("image_url"),
        CostPrice = r.GetDecimal("cost_price"),
        SellingPrice = r.GetDecimal("selling_price"),
        StockQuantity = r.GetInt32("stock_quantity"),
        ReorderLevel = r.GetInt32("reorder_level"),
        IsActive = r.GetBoolean("is_active"),
        CreatedAt = r.GetDateTime("created_at"),
        UpdatedAt = r.GetDateTime("updated_at"),
        Category = new Category { Id = r.GetInt32("category_id"), Name = r.GetString("category_name") }
    };

    /// <summary>Lightweight product reference from joined columns product_id, product_name, product_sku.</summary>
    private static Product MapProductRef(MySqlDataReader r) => new()
    {
        Id = r.GetInt32("product_id"),
        Name = r.GetString("product_name"),
        Sku = r.GetString("product_sku")
    };

    private static Customer MapCustomer(MySqlDataReader r) => new()
    {
        Id = r.GetInt32("id"),
        FullName = r.GetString("full_name"),
        Phone = r.GetString("phone"),
        Email = r.GetStringOrNull("email"),
        Address = r.GetStringOrNull("address"),
        CreatedAt = r.GetDateTime("created_at")
    };

    private static User MapUser(MySqlDataReader r) => new()
    {
        Id = r.GetInt32("id"),
        FullName = r.GetString("full_name"),
        Email = r.GetString("email"),
        Role = r.GetEnum<UserRole>("role"),
        IsActive = r.GetBoolean("is_active"),
        CreatedAt = r.GetDateTime("created_at")
    };

    private static Sale MapSale(MySqlDataReader r, bool withContactDetails) => new()
    {
        Id = r.GetInt32("id"),
        InvoiceNumber = r.GetString("invoice_number"),
        CustomerId = r.GetInt32OrNull("customer_id"),
        SaleDate = r.GetDateTime("sale_date"),
        Subtotal = r.GetDecimal("subtotal"),
        DiscountAmount = r.GetDecimal("discount_amount"),
        TotalAmount = r.GetDecimal("total_amount"),
        Currency = r.GetString("currency"),
        PaymentMethod = r.GetEnum<PaymentMethod>("payment_method"),
        PaymentChannel = r.GetString("payment_channel"),
        PaymentStatus = r.GetEnum<PaymentStatus>("payment_status"),
        Status = r.GetEnum<SaleStatus>("status"),
        Customer = r.IsDBNull("customer_name")
            ? null
            : new Customer
            {
                FullName = r.GetString("customer_name"),
                Phone = r.GetStringOrNull("customer_phone") ?? "",
                Email = withContactDetails ? r.GetStringOrNull("customer_email") : null,
                Address = withContactDetails ? r.GetStringOrNull("customer_address") : null
            }
    };

    private static PaymentTransaction MapPaymentTransaction(MySqlDataReader r) => new()
    {
        Id = r.GetInt32("id"),
        SaleId = r.GetInt32("sale_id"),
        Gateway = r.GetEnum<PaymentGatewayType>("gateway"),
        PaymentChannel = r.GetString("payment_channel"),
        Currency = r.GetString("currency"),
        Amount = r.GetDecimal("amount"),
        MerchantTranId = r.GetString("merchant_tran_id"),
        GatewaySessionId = r.GetStringOrNull("gateway_session_id"),
        GatewayTranId = r.GetStringOrNull("gateway_tran_id"),
        ValidationId = r.GetStringOrNull("validation_id"),
        Status = r.GetEnum<PaymentTransactionStatus>("status"),
        IsSandbox = r.GetBoolean("is_sandbox"),
        Notes = r.GetStringOrNull("notes"),
        PaidAt = r.GetDateTimeOrNull("paid_at"),
        CreatedAt = r.GetDateTime("created_at")
    };

    private static PaymentTransaction MapPaymentWithSale(MySqlDataReader r)
    {
        var pt = MapPaymentTransaction(r);
        pt.InvoiceNumber = r.GetString("invoice_number");
        pt.CustomerName = r.GetStringOrNull("customer_name") ?? "Walk-in Customer";
        return pt;
    }

    // =========================================================================
    // DASHBOARD & ALERTS
    // =========================================================================
    private const string OpenAlertCountSql = "SELECT COUNT(*) FROM stock_alerts WHERE is_resolved = FALSE;";

    public async Task<DashboardViewModel> GetDashboardAsync()
    {
        var vm = new DashboardViewModel();
        await using var conn = await OpenConnectionAsync();

        // Today's revenue & total net revenue
        var revenue = (await conn.QueryAsync(@"
            SELECT
                COALESCE(SUM(CASE WHEN DATE(sale_date) = CURDATE() AND payment_status = 'Paid' THEN total_amount ELSE 0 END), 0) AS today_rev,
                COALESCE(SUM(CASE WHEN payment_status = 'Paid' THEN total_amount ELSE 0 END), 0) AS gross_rev,
                COUNT(CASE WHEN payment_status = 'Paid' THEN 1 END) AS paid_orders
            FROM sales;",
            r => (Today: r.GetDecimal("today_rev"), Gross: r.GetDecimal("gross_rev"), Orders: r.GetInt32("paid_orders"))))[0];
        vm.TodayRevenue = revenue.Today;
        vm.TotalNetRevenue = revenue.Gross;
        vm.TotalPaidOrders = revenue.Orders;

        // Subtract refunds from net revenue and today's revenue
        var refunds = (await conn.QueryAsync(@"
            SELECT
                COALESCE(SUM(refund_amount), 0) AS total_refunds,
                COALESCE(SUM(CASE WHEN DATE(return_date) = CURDATE() THEN refund_amount ELSE 0 END), 0) AS today_refunds
            FROM returns WHERE status = 'Refunded';",
            r => (Total: r.GetDecimal("total_refunds"), Today: r.GetDecimal("today_refunds"))))[0];
        vm.TotalNetRevenue = Math.Max(0, vm.TotalNetRevenue - refunds.Total);
        vm.TodayRevenue = Math.Max(0, vm.TodayRevenue - refunds.Today);

        // Gross profit from paid sales
        vm.TotalGrossProfit = Convert.ToDecimal(await conn.ScalarAsync(@"
            SELECT COALESCE(SUM((si.unit_price - si.cost_price) * si.quantity), 0)
            FROM sale_items si
            INNER JOIN sales s ON s.id = si.sale_id
            WHERE s.payment_status = 'Paid';"));
        vm.ProfitMarginPercent = vm.TotalNetRevenue > 0
            ? Math.Round((vm.TotalGrossProfit / vm.TotalNetRevenue) * 100m, 1)
            : 0;

        // Inventory & alert counts
        var inventory = (await conn.QueryAsync(@"
            SELECT
                COUNT(*) AS total_products,
                SUM(CASE WHEN stock_quantity <= reorder_level THEN 1 ELSE 0 END) AS low_stock
            FROM products WHERE is_active = TRUE;",
            r => (Total: r.GetInt32("total_products"), Low: r.GetInt32OrNull("low_stock") ?? 0)))[0];
        vm.TotalProducts = inventory.Total;
        vm.LowStockCount = inventory.Low;

        vm.ExpiringSoonCount = Convert.ToInt32(await conn.ScalarAsync(@"
            SELECT COUNT(*) FROM stock_batches
            WHERE quantity_remaining > 0 AND expiry_date IS NOT NULL
              AND expiry_date <= DATE_ADD(CURDATE(), INTERVAL 30 DAY);"));

        vm.OpenAlertsCount = Convert.ToInt32(await conn.ScalarAsync(OpenAlertCountSql));

        // Payment gateway split (from paid sales)
        var split = await conn.QueryAsync(@"
            SELECT payment_method, COUNT(*) AS cnt, COALESCE(SUM(total_amount), 0) AS total
            FROM sales
            WHERE payment_status = 'Paid'
            GROUP BY payment_method;",
            r => (Method: r.GetString("payment_method"), Count: r.GetInt32("cnt"), Total: r.GetDecimal("total")));
        foreach (var (method, cnt, total) in split)
        {
            if (method is "SSLCommerz" or "MobileBanking")
            {
                vm.SslCommerzCount += cnt;
                vm.SslCommerzTotalBdt += total;
            }
            else if (method is "Stripe" or "Card")
            {
                vm.StripeCount += cnt;
                vm.StripeTotalBdt += total;
            }
            else
            {
                vm.CashCount += cnt;
                vm.CashTotalBdt += total;
            }
        }

        // Top-N lists reuse the same connection and let MySQL apply the LIMIT
        vm.UrgentAlerts = await QueryStockAlertsAsync(conn, unresolvedOnly: true, limit: 5);
        vm.RecentSales = await QuerySalesAsync(conn, limit: 6);
        vm.RecentPayments = await QueryPaymentTransactionsAsync(conn, limit: 6);

        // Active AI insights (top 4)
        vm.ActiveInsights = await conn.QueryAsync(@"
            SELECT id, insight_type, product_id, summary, is_acknowledged, created_at
            FROM ai_insights
            WHERE is_acknowledged = FALSE
            ORDER BY created_at DESC
            LIMIT 4;", AiAssistantService.MapInsight);

        // Last 7 days daily revenue & profit trend for Dashboard Chart.js
        var dailyMap = (await conn.QueryAsync(@"
            SELECT
                DATE(s.sale_date) AS day_date,
                COALESCE(SUM(s.total_amount), 0) AS day_rev,
                COALESCE(SUM(si_agg.day_profit), 0) AS day_profit
            FROM sales s
            LEFT JOIN (
                SELECT sale_id, SUM((unit_price - cost_price) * quantity) AS day_profit
                FROM sale_items
                GROUP BY sale_id
            ) si_agg ON si_agg.sale_id = s.id
            WHERE s.payment_status = 'Paid'
              AND s.sale_date >= DATE_SUB(CURDATE(), INTERVAL 6 DAY)
            GROUP BY DATE(s.sale_date)
            ORDER BY day_date ASC;",
            r => (Day: DateOnly.FromDateTime(r.GetDateTime("day_date")), Rev: r.GetDecimal("day_rev"), Profit: r.GetDecimal("day_profit"))))
            .ToDictionary(x => x.Day, x => (x.Rev, x.Profit));

        var today = DateOnly.FromDateTime(DateTime.Today);
        for (int i = 6; i >= 0; i--)
        {
            var day = today.AddDays(-i);
            dailyMap.TryGetValue(day, out var vals);
            vm.Last7DaysTrend.Add(new DailyChartPoint
            {
                DateLabel = day.ToString("MMM dd"),
                Revenue = vals.Rev,
                Profit = vals.Profit
            });
        }

        return vm;
    }

    public async Task<int> GetOpenAlertCountAsync()
    {
        try
        {
            await using var conn = await OpenConnectionAsync();
            return Convert.ToInt32(await conn.ScalarAsync(OpenAlertCountSql));
        }
        catch
        {
            return 0;
        }
    }

    // =========================================================================
    // CATEGORIES
    // =========================================================================
    public async Task<List<Category>> GetCategoriesAsync()
    {
        await using var conn = await OpenConnectionAsync();
        return await conn.QueryAsync(
            "SELECT id, name, description, created_at FROM categories ORDER BY name;",
            r => new Category
            {
                Id = r.GetInt32("id"),
                Name = r.GetString("name"),
                Description = r.GetStringOrNull("description"),
                CreatedAt = r.GetDateTime("created_at")
            });
    }

    public async Task CreateCategoryAsync(Category category)
    {
        await using var conn = await OpenConnectionAsync();
        await conn.ExecuteAsync(
            "INSERT INTO categories (name, description) VALUES (@name, @desc);",
            ("@name", category.Name.Trim()),
            ("@desc", category.Description?.Trim()));
    }

    public async Task DeleteCategoryAsync(int id)
    {
        await using var conn = await OpenConnectionAsync();
        await conn.ExecuteAsync("DELETE FROM categories WHERE id = @id;", ("@id", id));
    }

    // =========================================================================
    // PRODUCTS
    // =========================================================================
    private const string ProductSelectSql = @"
            SELECT p.id, p.category_id, p.sku, p.name, p.brand, p.image_url, p.cost_price, p.selling_price,
                   p.stock_quantity, p.reorder_level, p.is_active, p.created_at, p.updated_at,
                   c.name AS category_name
            FROM products p
            INNER JOIN categories c ON c.id = p.category_id";

    public async Task<List<Product>> GetProductsAsync(string? search = null, int? categoryId = null, bool lowStockOnly = false)
    {
        var sql = ProductSelectSql + " WHERE p.is_active = TRUE";
        var args = new List<(string, object?)>();

        if (!string.IsNullOrWhiteSpace(search))
        {
            sql += " AND (p.name LIKE @search OR p.sku LIKE @search OR p.brand LIKE @search)";
            args.Add(("@search", $"%{search.Trim()}%"));
        }
        if (categoryId is > 0)
        {
            sql += " AND p.category_id = @catId";
            args.Add(("@catId", categoryId.Value));
        }
        if (lowStockOnly)
            sql += " AND p.stock_quantity <= p.reorder_level";

        sql += " ORDER BY p.name;";

        await using var conn = await OpenConnectionAsync();
        return await conn.QueryAsync(sql, MapProduct, [.. args]);
    }

    public async Task<Product?> GetProductByIdAsync(int id)
    {
        await using var conn = await OpenConnectionAsync();
        return await conn.QuerySingleAsync(ProductSelectSql + " WHERE p.id = @id;", MapProduct, ("@id", id));
    }

    private static (string, object?)[] ProductParams(Product p) =>
    [
        ("@catId", p.CategoryId),
        ("@sku", p.Sku.Trim().ToUpperInvariant()),
        ("@name", p.Name.Trim()),
        ("@brand", p.Brand?.Trim()),
        ("@img", p.ImageUrl?.Trim()),
        ("@cost", p.CostPrice),
        ("@sell", p.SellingPrice),
        ("@qty", p.StockQuantity),
        ("@reorder", p.ReorderLevel)
    ];

    public async Task CreateProductAsync(Product product)
    {
        await using var conn = await OpenConnectionAsync();
        await conn.ExecuteAsync(@"
            INSERT INTO products (category_id, sku, name, brand, image_url, cost_price, selling_price, stock_quantity, reorder_level)
            VALUES (@catId, @sku, @name, @brand, @img, @cost, @sell, @qty, @reorder);",
            ProductParams(product));
    }

    public async Task UpdateProductAsync(Product product)
    {
        await using var conn = await OpenConnectionAsync();
        await conn.ExecuteAsync(@"
            UPDATE products
            SET category_id = @catId, sku = @sku, name = @name, brand = @brand, image_url = @img,
                cost_price = @cost, selling_price = @sell, stock_quantity = @qty, reorder_level = @reorder
            WHERE id = @id;",
            [("@id", product.Id), .. ProductParams(product)]);
    }

    public async Task DeleteProductAsync(int id)
    {
        await using var conn = await OpenConnectionAsync();
        await conn.ExecuteAsync("UPDATE products SET is_active = FALSE WHERE id = @id;", ("@id", id));
    }

    // =========================================================================
    // SUPPLIERS & PURCHASES
    // =========================================================================
    public async Task<List<Supplier>> GetSuppliersAsync()
    {
        await using var conn = await OpenConnectionAsync();
        return await conn.QueryAsync(
            "SELECT * FROM suppliers WHERE is_active = TRUE ORDER BY name;",
            r => new Supplier
            {
                Id = r.GetInt32("id"),
                Name = r.GetString("name"),
                ContactPerson = r.GetStringOrNull("contact_person"),
                Phone = r.GetString("phone"),
                Email = r.GetStringOrNull("email"),
                Address = r.GetStringOrNull("address"),
                IsActive = r.GetBoolean("is_active"),
                CreatedAt = r.GetDateTime("created_at")
            });
    }

    public async Task CreateSupplierAsync(Supplier supplier)
    {
        await using var conn = await OpenConnectionAsync();
        await conn.ExecuteAsync(@"
            INSERT INTO suppliers (name, contact_person, phone, email, address)
            VALUES (@name, @contact, @phone, @email, @address);",
            ("@name", supplier.Name.Trim()),
            ("@contact", supplier.ContactPerson?.Trim()),
            ("@phone", supplier.Phone.Trim()),
            ("@email", supplier.Email?.Trim()),
            ("@address", supplier.Address?.Trim()));
    }

    public async Task DeleteSupplierAsync(int id)
    {
        await using var conn = await OpenConnectionAsync();
        await conn.ExecuteAsync("UPDATE suppliers SET is_active = FALSE WHERE id = @id;", ("@id", id));
    }

    public async Task<List<Purchase>> GetPurchasesAsync()
    {
        await using var conn = await OpenConnectionAsync();
        return await conn.QueryAsync(@"
            SELECT pu.*, s.name AS supplier_name
            FROM purchases pu
            INNER JOIN suppliers s ON s.id = pu.supplier_id
            ORDER BY pu.purchase_date DESC;",
            r => new Purchase
            {
                Id = r.GetInt32("id"),
                PurchaseNumber = r.GetString("purchase_number"),
                SupplierId = r.GetInt32("supplier_id"),
                PurchaseDate = r.GetDateTime("purchase_date"),
                TotalAmount = r.GetDecimal("total_amount"),
                Status = r.GetEnum<PurchaseStatus>("status"),
                Notes = r.GetStringOrNull("notes"),
                Supplier = new Supplier { Id = r.GetInt32("supplier_id"), Name = r.GetString("supplier_name") }
            });
    }

    public async Task<int> CreatePurchaseAsync(CreatePurchaseViewModel model, int? userId)
    {
        await using var conn = await OpenConnectionAsync();
        await using var tx = await conn.BeginTransactionAsync();

        var lineTotal = model.Quantity * model.UnitCost;
        var poNumber = $"PO-{DateTime.UtcNow:yyyyMMdd}-{Random.Shared.Next(1000, 9999)}";
        var batchNumber = $"BCH-{DateTime.UtcNow:yyyyMMdd}-{Random.Shared.Next(100, 999)}";
        object? expiry = model.ExpiryDate?.ToDateTime(TimeOnly.MinValue);

        var purchaseId = Convert.ToInt32(await conn.ScalarAsync(@"
            INSERT INTO purchases (purchase_number, supplier_id, created_by, total_amount, status, notes)
            VALUES (@po, @supId, @userId, @total, 'Received', @notes);
            SELECT LAST_INSERT_ID();", tx,
            ("@po", poNumber),
            ("@supId", model.SupplierId),
            ("@userId", userId),
            ("@total", lineTotal),
            ("@notes", model.Notes)));

        await conn.ExecuteAsync(@"
            INSERT INTO purchase_items (purchase_id, product_id, quantity, unit_cost, line_total, expiry_date)
            VALUES (@pId, @prodId, @qty, @cost, @total, @exp);", tx,
            ("@pId", purchaseId),
            ("@prodId", model.ProductId),
            ("@qty", model.Quantity),
            ("@cost", model.UnitCost),
            ("@total", lineTotal),
            ("@exp", expiry));

        // Create stock batch for expiry tracking
        await conn.ExecuteAsync(@"
            INSERT INTO stock_batches (product_id, purchase_id, batch_number, quantity_received, quantity_remaining, expiry_date)
            VALUES (@prodId, @pId, @batch, @qty, @qty, @exp);", tx,
            ("@prodId", model.ProductId),
            ("@pId", purchaseId),
            ("@batch", batchNumber),
            ("@qty", model.Quantity),
            ("@exp", expiry));

        // Increase product stock quantity
        await conn.ExecuteAsync(
            "UPDATE products SET stock_quantity = stock_quantity + @qty, cost_price = @cost WHERE id = @prodId;", tx,
            ("@qty", model.Quantity),
            ("@cost", model.UnitCost),
            ("@prodId", model.ProductId));

        // Auto-resolve LowStock/OutOfStock alerts if stock is now above reorder_level
        await conn.ExecuteAsync(@"
            UPDATE stock_alerts sa
            INNER JOIN products p ON p.id = sa.product_id
            SET sa.is_resolved = TRUE, sa.resolved_at = NOW()
            WHERE sa.product_id = @prodId
              AND sa.alert_type IN ('LowStock', 'OutOfStock')
              AND sa.is_resolved = FALSE
              AND p.stock_quantity > p.reorder_level;", tx,
            ("@prodId", model.ProductId));

        await tx.CommitAsync();
        return purchaseId;
    }

    // =========================================================================
    // STOCK BATCHES, ALERTS & RESTOCK ANALYSIS
    // =========================================================================
    public async Task<List<StockBatch>> GetStockBatchesAsync()
    {
        await using var conn = await OpenConnectionAsync();
        return await conn.QueryAsync(@"
            SELECT sb.*, p.name AS product_name, p.sku AS product_sku
            FROM stock_batches sb
            INNER JOIN products p ON p.id = sb.product_id
            ORDER BY CASE WHEN sb.expiry_date IS NULL THEN 1 ELSE 0 END, sb.expiry_date ASC;",
            r => new StockBatch
            {
                Id = r.GetInt32("id"),
                ProductId = r.GetInt32("product_id"),
                PurchaseId = r.GetInt32OrNull("purchase_id"),
                BatchNumber = r.GetString("batch_number"),
                QuantityReceived = r.GetInt32("quantity_received"),
                QuantityRemaining = r.GetInt32("quantity_remaining"),
                ExpiryDate = r.GetDateOnlyOrNull("expiry_date"),
                ReceivedAt = r.GetDateTime("received_at"),
                Product = MapProductRef(r)
            });
    }

    public async Task<List<StockAlert>> GetStockAlertsAsync(bool unresolvedOnly = false)
    {
        await using var conn = await OpenConnectionAsync();
        return await QueryStockAlertsAsync(conn, unresolvedOnly);
    }

    private static Task<List<StockAlert>> QueryStockAlertsAsync(MySqlConnection conn, bool unresolvedOnly, int? limit = null)
    {
        var sql = @"
            SELECT sa.*, p.name AS product_name, p.sku AS product_sku
            FROM stock_alerts sa
            INNER JOIN products p ON p.id = sa.product_id";
        if (unresolvedOnly)
            sql += " WHERE sa.is_resolved = FALSE";
        sql += " ORDER BY sa.is_resolved ASC, sa.created_at DESC";
        sql += limit.HasValue ? $" LIMIT {limit.Value};" : ";";

        return conn.QueryAsync(sql, r => new StockAlert
        {
            Id = r.GetInt32("id"),
            ProductId = r.GetInt32("product_id"),
            AlertType = r.GetEnum<StockAlertType>("alert_type"),
            Message = r.GetString("message"),
            IsResolved = r.GetBoolean("is_resolved"),
            CreatedAt = r.GetDateTime("created_at"),
            ResolvedAt = r.GetDateTimeOrNull("resolved_at"),
            Product = MapProductRef(r)
        });
    }

    public async Task<int> RefreshStockAlertsAsync()
    {
        // Collect candidate alerts: low/out-of-stock products, then expiring/expired batches
        var candidates = new List<(int ProductId, string Type, string Message)>();

        foreach (var p in await GetProductsAsync(lowStockOnly: true))
        {
            candidates.Add(p.StockQuantity <= 0
                ? (p.Id, "OutOfStock", $"{p.Name} ({p.Sku}) is OUT OF STOCK.")
                : (p.Id, "LowStock", $"{p.Name} ({p.Sku}) stock is {p.StockQuantity} (reorder level: {p.ReorderLevel})."));
        }

        var today = DateOnly.FromDateTime(DateTime.Today);
        foreach (var b in (await GetStockBatchesAsync()).Where(x => x.QuantityRemaining > 0 && x.ExpiryDate.HasValue))
        {
            var daysLeft = b.ExpiryDate!.Value.DayNumber - today.DayNumber;
            if (daysLeft > 30) continue;

            candidates.Add(daysLeft < 0
                ? (b.ProductId, "Expired", $"Batch {b.BatchNumber} for {b.Product?.Name} expired on {b.ExpiryDate:yyyy-MM-dd}.")
                : (b.ProductId, "ExpiringSoon", $"Batch {b.BatchNumber} for {b.Product?.Name} expires in {daysLeft} days ({b.ExpiryDate:yyyy-MM-dd})."));
        }

        // Insert only alerts that do not already exist unresolved for the same product & type
        await using var conn = await OpenConnectionAsync();
        int created = 0;
        foreach (var (productId, type, msg) in candidates)
        {
            var exists = Convert.ToInt32(await conn.ScalarAsync(@"
                SELECT COUNT(*) FROM stock_alerts
                WHERE product_id = @pid AND alert_type = @type AND is_resolved = FALSE;",
                ("@pid", productId), ("@type", type))) > 0;
            if (exists) continue;

            await conn.ExecuteAsync(@"
                INSERT INTO stock_alerts (product_id, alert_type, message)
                VALUES (@pid, @type, @msg);",
                ("@pid", productId), ("@type", type), ("@msg", msg));
            created++;
        }

        return created;
    }

    public async Task ResolveAlertAsync(int alertId)
    {
        await using var conn = await OpenConnectionAsync();
        await conn.ExecuteAsync(
            "UPDATE stock_alerts SET is_resolved = TRUE, resolved_at = NOW() WHERE id = @id;", ("@id", alertId));
    }

    public async Task<List<RestockSuggestionViewModel>> GetRestockSuggestionsAsync()
    {
        await using var conn = await OpenConnectionAsync();
        return await conn.QueryAsync(@"
            SELECT p.id, p.sku, p.name, c.name AS category_name,
                   p.stock_quantity, p.reorder_level, p.cost_price,
                   COALESCE((
                       SELECT SUM(si.quantity)
                       FROM sale_items si
                       INNER JOIN sales s ON s.id = si.sale_id
                       WHERE si.product_id = p.id
                         AND s.payment_status = 'Paid'
                         AND s.sale_date >= DATE_SUB(NOW(), INTERVAL 30 DAY)
                   ), 0) AS sold_30d
            FROM products p
            INNER JOIN categories c ON c.id = p.category_id
            WHERE p.is_active = TRUE AND p.stock_quantity <= p.reorder_level
            ORDER BY p.stock_quantity ASC;",
            r =>
            {
                var stock = r.GetInt32("stock_quantity");
                var reorder = r.GetInt32("reorder_level");
                var sold30 = r.GetInt32("sold_30d");
                var target = Math.Max(reorder * 2, sold30 + reorder);
                var recommended = Math.Max(10, target - stock);

                return new RestockSuggestionViewModel
                {
                    ProductId = r.GetInt32("id"),
                    Sku = r.GetString("sku"),
                    ProductName = r.GetString("name"),
                    CategoryName = r.GetString("category_name"),
                    CurrentStock = stock,
                    ReorderLevel = reorder,
                    UnitsSoldLast30Days = sold30,
                    RecommendedOrderQty = recommended,
                    EstimatedRestockCost = recommended * r.GetDecimal("cost_price")
                };
            });
    }

    // =========================================================================
    // CUSTOMERS
    // =========================================================================
    public async Task<List<Customer>> GetCustomersAsync()
    {
        await using var conn = await OpenConnectionAsync();
        return await conn.QueryAsync("SELECT * FROM customers ORDER BY full_name;", MapCustomer);
    }

    public async Task<Customer?> GetCustomerByIdAsync(int id)
    {
        await using var conn = await OpenConnectionAsync();
        return await conn.QuerySingleAsync("SELECT * FROM customers WHERE id = @id;", MapCustomer, ("@id", id));
    }

    public async Task CreateCustomerAsync(Customer customer)
    {
        await using var conn = await OpenConnectionAsync();
        await conn.ExecuteAsync(@"
            INSERT INTO customers (full_name, phone, email, address)
            VALUES (@name, @phone, @email, @address);",
            ("@name", customer.FullName.Trim()),
            ("@phone", customer.Phone.Trim()),
            ("@email", customer.Email?.Trim()),
            ("@address", customer.Address?.Trim()));
    }

    // =========================================================================
    // SALES & PAYMENT TRANSACTIONS
    // =========================================================================
    public async Task<List<Sale>> GetSalesAsync()
    {
        await using var conn = await OpenConnectionAsync();
        return await QuerySalesAsync(conn);
    }

    private static Task<List<Sale>> QuerySalesAsync(MySqlConnection conn, int? limit = null) =>
        conn.QueryAsync(@"
            SELECT s.*, c.full_name AS customer_name, c.phone AS customer_phone
            FROM sales s
            LEFT JOIN customers c ON c.id = s.customer_id
            ORDER BY s.sale_date DESC" + (limit.HasValue ? $" LIMIT {limit.Value};" : ";"),
            r => MapSale(r, withContactDetails: false));

    public async Task<Sale?> GetSaleDetailsAsync(int saleId)
    {
        await using var conn = await OpenConnectionAsync();

        var sale = await conn.QuerySingleAsync(@"
            SELECT s.*, c.full_name AS customer_name, c.phone AS customer_phone, c.email AS customer_email, c.address AS customer_address
            FROM sales s
            LEFT JOIN customers c ON c.id = s.customer_id
            WHERE s.id = @id;",
            r => MapSale(r, withContactDetails: true), ("@id", saleId));
        if (sale is null) return null;

        // Load line items
        var items = await conn.QueryAsync(@"
            SELECT si.*, p.name AS product_name, p.sku AS product_sku
            FROM sale_items si
            INNER JOIN products p ON p.id = si.product_id
            WHERE si.sale_id = @id;",
            r => new SaleItem
            {
                Id = r.GetInt32("id"),
                SaleId = saleId,
                ProductId = r.GetInt32("product_id"),
                Quantity = r.GetInt32("quantity"),
                UnitPrice = r.GetDecimal("unit_price"),
                CostPrice = r.GetDecimal("cost_price"),
                LineTotal = r.GetDecimal("line_total"),
                Product = MapProductRef(r)
            }, ("@id", saleId));
        foreach (var item in items) sale.Items.Add(item);

        // Load latest payment transaction
        sale.LatestPayment = await conn.QuerySingleAsync(@"
            SELECT * FROM payment_transactions
            WHERE sale_id = @id
            ORDER BY created_at DESC LIMIT 1;",
            MapPaymentTransaction, ("@id", saleId));

        return sale;
    }

    public async Task<(int SaleId, string InvoiceNumber, decimal TotalBdt)> CreatePendingSaleAsync(
        CreateSaleViewModel model,
        PaymentMethod paymentMethod,
        string paymentChannel,
        string currency,
        int? userId,
        bool markPaidImmediately)
    {
        var product = await GetProductByIdAsync(model.ProductId)
            ?? throw new InvalidOperationException("Selected product does not exist.");

        if (product.StockQuantity < model.Quantity)
            throw new InvalidOperationException($"Insufficient stock. Available: {product.StockQuantity}");

        var subtotal = product.SellingPrice * model.Quantity;
        var discount = Math.Min(model.DiscountAmount, subtotal);
        var total = Math.Max(1m, subtotal - discount);
        var invoice = $"INV-{DateTime.UtcNow:yyyyMMdd}-{Random.Shared.Next(1000, 9999)}";

        await using var conn = await OpenConnectionAsync();
        await using var tx = await conn.BeginTransactionAsync();

        var saleId = Convert.ToInt32(await conn.ScalarAsync(@"
            INSERT INTO sales (invoice_number, customer_id, created_by, subtotal, discount_amount, total_amount,
                               currency, payment_method, payment_channel, payment_status, status)
            VALUES (@inv, @custId, @userId, @sub, @disc, @total, @curr, @pm, @chan, @pstat, @stat);
            SELECT LAST_INSERT_ID();", tx,
            ("@inv", invoice),
            ("@custId", model.CustomerId),
            ("@userId", userId),
            ("@sub", subtotal),
            ("@disc", discount),
            ("@total", total),
            ("@curr", currency),
            ("@pm", paymentMethod.ToString()),
            ("@chan", paymentChannel),
            ("@pstat", markPaidImmediately ? "Paid" : "Pending"),
            ("@stat", markPaidImmediately ? "Completed" : "PendingPayment")));

        await conn.ExecuteAsync(@"
            INSERT INTO sale_items (sale_id, product_id, quantity, unit_price, cost_price, line_total)
            VALUES (@sId, @pId, @qty, @price, @cost, @line);", tx,
            ("@sId", saleId),
            ("@pId", product.Id),
            ("@qty", model.Quantity),
            ("@price", product.SellingPrice),
            ("@cost", product.CostPrice),
            ("@line", subtotal));

        if (markPaidImmediately)
            await DeductStockInternalAsync(conn, tx, product.Id, model.Quantity);

        await tx.CommitAsync();
        return (saleId, invoice, total);
    }

    public async Task MarkSalePaidAndDeductStockAsync(int saleId)
    {
        await using var conn = await OpenConnectionAsync();
        await using var tx = await conn.BeginTransactionAsync();

        // Check if already paid so callbacks are idempotent
        var current = (await conn.ScalarAsync(
            "SELECT payment_status FROM sales WHERE id = @id FOR UPDATE;", tx, ("@id", saleId)))?.ToString();
        if (current == "Paid")
        {
            await tx.CommitAsync();
            return;
        }

        await conn.ExecuteAsync(
            "UPDATE sales SET payment_status = 'Paid', status = 'Completed' WHERE id = @id;", tx, ("@id", saleId));

        // Deduct stock for all items in this sale
        var items = await conn.QueryAsync(
            "SELECT product_id, quantity FROM sale_items WHERE sale_id = @id;",
            r => (ProductId: r.GetInt32("product_id"), Quantity: r.GetInt32("quantity")), tx, ("@id", saleId));

        foreach (var (productId, quantity) in items)
            await DeductStockInternalAsync(conn, tx, productId, quantity);

        await tx.CommitAsync();
    }

    private static async Task DeductStockInternalAsync(MySqlConnection conn, MySqlTransaction tx, int productId, int quantity)
    {
        await conn.ExecuteAsync(
            "UPDATE products SET stock_quantity = GREATEST(0, stock_quantity - @qty) WHERE id = @pid;", tx,
            ("@qty", quantity), ("@pid", productId));

        // FEFO batch deduction (First Expired, First Out)
        var batches = await conn.QueryAsync(@"
            SELECT id, quantity_remaining FROM stock_batches
            WHERE product_id = @pid AND quantity_remaining > 0
            ORDER BY CASE WHEN expiry_date IS NULL THEN 1 ELSE 0 END, expiry_date ASC, received_at ASC;",
            r => (Id: r.GetInt32("id"), Remaining: r.GetInt32("quantity_remaining")), tx, ("@pid", productId));

        int remainingToDeduct = quantity;
        foreach (var (batchId, batchRemaining) in batches)
        {
            if (remainingToDeduct <= 0) break;
            var take = Math.Min(batchRemaining, remainingToDeduct);
            await conn.ExecuteAsync(
                "UPDATE stock_batches SET quantity_remaining = quantity_remaining - @take WHERE id = @bid;", tx,
                ("@take", take), ("@bid", batchId));
            remainingToDeduct -= take;
        }
    }

    public async Task MarkSaleFailedAsync(int saleId, SaleStatus status)
    {
        await using var conn = await OpenConnectionAsync();
        await conn.ExecuteAsync(
            "UPDATE sales SET payment_status = 'Failed', status = @stat WHERE id = @id AND payment_status <> 'Paid';",
            ("@stat", status.ToString()), ("@id", saleId));
    }

    private const string PaymentWithSaleSql = @"
            SELECT pt.*, s.invoice_number, c.full_name AS customer_name
            FROM payment_transactions pt
            INNER JOIN sales s ON s.id = pt.sale_id
            LEFT JOIN customers c ON c.id = s.customer_id";

    public async Task<List<PaymentTransaction>> GetPaymentTransactionsAsync()
    {
        await using var conn = await OpenConnectionAsync();
        return await QueryPaymentTransactionsAsync(conn);
    }

    private static Task<List<PaymentTransaction>> QueryPaymentTransactionsAsync(MySqlConnection conn, int? limit = null) =>
        conn.QueryAsync(
            PaymentWithSaleSql + " ORDER BY pt.created_at DESC" + (limit.HasValue ? $" LIMIT {limit.Value};" : ";"),
            MapPaymentWithSale);

    public async Task<PaymentTransaction?> GetPaymentByMerchantTranIdAsync(string merchantTranId)
    {
        await using var conn = await OpenConnectionAsync();
        return await conn.QuerySingleAsync(
            PaymentWithSaleSql + " WHERE pt.merchant_tran_id = @tid;", MapPaymentWithSale, ("@tid", merchantTranId));
    }

    public async Task CreatePaymentTransactionAsync(PaymentTransaction tx)
    {
        await using var conn = await OpenConnectionAsync();
        await conn.ExecuteAsync(@"
            INSERT INTO payment_transactions
                (sale_id, gateway, payment_channel, currency, amount, merchant_tran_id,
                 gateway_session_id, gateway_tran_id, validation_id, status, is_sandbox, notes, paid_at)
            VALUES
                (@saleId, @gw, @chan, @curr, @amt, @mtid, @gsid, @gtid, @vid, @stat, @sb, @notes, @paidAt);",
            ("@saleId", tx.SaleId),
            ("@gw", tx.Gateway.ToString()),
            ("@chan", tx.PaymentChannel),
            ("@curr", tx.Currency),
            ("@amt", tx.Amount),
            ("@mtid", tx.MerchantTranId),
            ("@gsid", tx.GatewaySessionId),
            ("@gtid", tx.GatewayTranId),
            ("@vid", tx.ValidationId),
            ("@stat", tx.Status.ToString()),
            ("@sb", tx.IsSandbox),
            ("@notes", tx.Notes),
            ("@paidAt", tx.PaidAt));
    }

    public async Task UpdatePaymentTransactionStatusAsync(
        string merchantTranId,
        PaymentTransactionStatus status,
        string? gatewayTranId = null,
        string? validationId = null,
        string? notes = null)
    {
        await using var conn = await OpenConnectionAsync();
        await conn.ExecuteAsync(@"
            UPDATE payment_transactions
            SET status = @stat,
                gateway_tran_id = COALESCE(@gtid, gateway_tran_id),
                validation_id = COALESCE(@vid, validation_id),
                notes = COALESCE(@notes, notes),
                paid_at = CASE WHEN @stat = 'Paid' THEN NOW() ELSE paid_at END
            WHERE merchant_tran_id = @mtid;",
            ("@stat", status.ToString()),
            ("@gtid", gatewayTranId),
            ("@vid", validationId),
            ("@notes", notes),
            ("@mtid", merchantTranId));
    }

    // =========================================================================
    // RETURNS & REFUNDS
    // =========================================================================
    public async Task<List<ReturnRecord>> GetReturnsAsync()
    {
        await using var conn = await OpenConnectionAsync();
        return await conn.QueryAsync(@"
            SELECT r.*, s.invoice_number, p.name AS product_name, p.sku AS product_sku
            FROM returns r
            INNER JOIN sales s ON s.id = r.sale_id
            INNER JOIN products p ON p.id = r.product_id
            ORDER BY r.return_date DESC;",
            r => new ReturnRecord
            {
                Id = r.GetInt32("id"),
                SaleId = r.GetInt32("sale_id"),
                ProductId = r.GetInt32("product_id"),
                Quantity = r.GetInt32("quantity"),
                Reason = r.GetString("reason"),
                RefundAmount = r.GetDecimal("refund_amount"),
                RestockItem = r.GetBoolean("restock_item"),
                Status = r.GetEnum<ReturnStatus>("status"),
                ReturnDate = r.GetDateTime("return_date"),
                Sale = new Sale { Id = r.GetInt32("sale_id"), InvoiceNumber = r.GetString("invoice_number") },
                Product = MapProductRef(r)
            });
    }

    public async Task CreateReturnAsync(CreateReturnViewModel model)
    {
        await using var conn = await OpenConnectionAsync();
        await using var tx = await conn.BeginTransactionAsync();

        await conn.ExecuteAsync(@"
            INSERT INTO returns (sale_id, product_id, quantity, reason, refund_amount, restock_item, status)
            VALUES (@sId, @pId, @qty, @reason, @refund, @restock, 'Refunded');", tx,
            ("@sId", model.SaleId),
            ("@pId", model.ProductId),
            ("@qty", model.Quantity),
            ("@reason", model.Reason.Trim()),
            ("@refund", model.RefundAmount),
            ("@restock", model.RestockItem));

        if (model.RestockItem)
        {
            await conn.ExecuteAsync(
                "UPDATE products SET stock_quantity = stock_quantity + @qty WHERE id = @pId;", tx,
                ("@qty", model.Quantity), ("@pId", model.ProductId));
        }

        await conn.ExecuteAsync(
            "UPDATE sales SET status = 'PartiallyReturned' WHERE id = @sId;", tx, ("@sId", model.SaleId));

        await tx.CommitAsync();
    }

    // =========================================================================
    // REVENUE & PROFIT REPORTS
    // =========================================================================
    public async Task<RevenueReportViewModel> GetRevenueReportAsync()
    {
        var vm = new RevenueReportViewModel();
        await using var conn = await OpenConnectionAsync();

        var sales = (await conn.QueryAsync(@"
            SELECT
                COALESCE(SUM(subtotal), 0) AS gross_sales,
                COALESCE(SUM(discount_amount), 0) AS discounts,
                COALESCE(SUM(total_amount), 0) AS net_before_returns,
                COUNT(*) AS cnt
            FROM sales
            WHERE payment_status = 'Paid';",
            r => (Gross: r.GetDecimal("gross_sales"), Discounts: r.GetDecimal("discounts"),
                  Net: r.GetDecimal("net_before_returns"), Count: r.GetInt32("cnt"))))[0];
        vm.GrossSales = sales.Gross;
        vm.TotalDiscounts = sales.Discounts;
        vm.CompletedSalesCount = sales.Count;

        var returns = (await conn.QueryAsync(@"
            SELECT COUNT(*) AS cnt, COALESCE(SUM(refund_amount), 0) AS total_refunds
            FROM returns WHERE status = 'Refunded';",
            r => (Count: r.GetInt32("cnt"), Total: r.GetDecimal("total_refunds"))))[0];
        vm.ReturnsCount = returns.Count;
        vm.TotalRefunds = returns.Total;

        vm.NetRevenue = Math.Max(0, sales.Net - vm.TotalRefunds);

        vm.TotalCostOfGoods = Convert.ToDecimal(await conn.ScalarAsync(@"
            SELECT COALESCE(SUM(si.cost_price * si.quantity), 0) AS cogs
            FROM sale_items si
            INNER JOIN sales s ON s.id = si.sale_id
            WHERE s.payment_status = 'Paid';"));

        vm.GrossProfit = vm.NetRevenue - vm.TotalCostOfGoods;
        vm.ProfitMarginPercent = vm.NetRevenue > 0
            ? Math.Round((vm.GrossProfit / vm.NetRevenue) * 100m, 1)
            : 0;

        // Gateway breakdown
        vm.GatewayBreakdown = await conn.QueryAsync(@"
            SELECT gateway, payment_channel, currency, COUNT(*) AS cnt, COALESCE(SUM(amount), 0) AS total
            FROM payment_transactions
            WHERE status = 'Paid'
            GROUP BY gateway, payment_channel, currency
            ORDER BY total DESC;",
            r => new GatewaySummaryRow
            {
                Gateway = r.GetString("gateway"),
                Channel = r.GetString("payment_channel"),
                Currency = r.GetString("currency"),
                TransactionCount = r.GetInt32("cnt"),
                TotalAmount = r.GetDecimal("total")
            });

        // Top selling products
        vm.TopProducts = await conn.QueryAsync(@"
            SELECT p.sku, p.name, SUM(si.quantity) AS units,
                   SUM(si.line_total) AS revenue,
                   SUM((si.unit_price - si.cost_price) * si.quantity) AS profit
            FROM sale_items si
            INNER JOIN sales s ON s.id = si.sale_id
            INNER JOIN products p ON p.id = si.product_id
            WHERE s.payment_status = 'Paid'
            GROUP BY p.id, p.sku, p.name
            ORDER BY revenue DESC
            LIMIT 8;",
            r => new TopProductRow
            {
                Sku = r.GetString("sku"),
                ProductName = r.GetString("name"),
                UnitsSold = r.GetInt32("units"),
                Revenue = r.GetDecimal("revenue"),
                Profit = r.GetDecimal("profit")
            });

        return vm;
    }

    // =========================================================================
    // USERS & AUTH
    // =========================================================================
    public async Task<User?> AuthenticateUserAsync(string email, string password)
    {
        await using var conn = await OpenConnectionAsync();
        return await conn.QuerySingleAsync(@"
            SELECT * FROM users
            WHERE email = @email AND password_hash = @pwd AND is_active = TRUE
            LIMIT 1;",
            MapUser,
            ("@email", email.Trim().ToLowerInvariant()),
            ("@pwd", password));
    }

    public async Task<User?> GetUserByIdAsync(int id)
    {
        await using var conn = await OpenConnectionAsync();
        return await conn.QuerySingleAsync("SELECT * FROM users WHERE id = @id LIMIT 1;", MapUser, ("@id", id));
    }

    public async Task<List<User>> GetUsersAsync()
    {
        await using var conn = await OpenConnectionAsync();
        return await conn.QueryAsync("SELECT * FROM users ORDER BY created_at DESC;", MapUser);
    }

    public async Task CreateUserAsync(User user)
    {
        await using var conn = await OpenConnectionAsync();
        await conn.ExecuteAsync(@"
            INSERT INTO users (full_name, email, password_hash, role, is_active)
            VALUES (@name, @email, @pwd, @role, TRUE);",
            ("@name", user.FullName.Trim()),
            ("@email", user.Email.Trim().ToLowerInvariant()),
            ("@pwd", user.PasswordHash),
            ("@role", user.Role.ToString()));
    }

    public async Task UpdateUserProfileAsync(int userId, string fullName, string email)
    {
        await using var conn = await OpenConnectionAsync();
        await conn.ExecuteAsync(
            "UPDATE users SET full_name = @name, email = @email WHERE id = @id;",
            ("@name", fullName.Trim()),
            ("@email", email.Trim().ToLowerInvariant()),
            ("@id", userId));
    }

    public async Task<bool> ChangeUserPasswordAsync(int userId, string currentPassword, string newPassword)
    {
        await using var conn = await OpenConnectionAsync();
        var matches = Convert.ToInt32(await conn.ScalarAsync(
            "SELECT COUNT(*) FROM users WHERE id = @id AND password_hash = @cur;",
            ("@id", userId), ("@cur", currentPassword))) > 0;
        if (!matches) return false;

        await conn.ExecuteAsync(
            "UPDATE users SET password_hash = @pwd WHERE id = @id;", ("@pwd", newPassword), ("@id", userId));
        return true;
    }
}
