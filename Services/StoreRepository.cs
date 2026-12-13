using System.Data;
using MySqlConnector;
using Storezen.Data;
using Storezen.Models;

namespace Storezen.Services;

public class StoreRepository(IDbConnectionFactory connectionFactory) : IStoreRepository
{
    private async Task<MySqlConnection> OpenConnectionAsync()
    {
        var conn = (MySqlConnection)connectionFactory.CreateConnection();
        await conn.OpenAsync();
        return conn;
    }

    // =========================================================================
    // DASHBOARD & ALERTS
    // =========================================================================
    public async Task<DashboardViewModel> GetDashboardAsync()
    {
        var vm = new DashboardViewModel();
        await using var conn = await OpenConnectionAsync();

        // 1. Today's revenue & total net revenue
        await using (var cmd = new MySqlCommand(@"
            SELECT
                COALESCE(SUM(CASE WHEN DATE(sale_date) = CURDATE() AND payment_status = 'Paid' THEN total_amount ELSE 0 END), 0) AS today_rev,
                COALESCE(SUM(CASE WHEN payment_status = 'Paid' THEN total_amount ELSE 0 END), 0) AS gross_rev,
                COUNT(CASE WHEN payment_status = 'Paid' THEN 1 END) AS paid_orders
            FROM sales;", conn))
        await using (var reader = await cmd.ExecuteReaderAsync())
        {
            if (await reader.ReadAsync())
            {
                vm.TodayRevenue = reader.GetDecimal("today_rev");
                vm.TotalNetRevenue = reader.GetDecimal("gross_rev");
                vm.TotalPaidOrders = reader.GetInt32("paid_orders");
            }
        }

        // Subtract refunds from net revenue and today's revenue
        await using (var cmd = new MySqlCommand(@"
            SELECT
                COALESCE(SUM(refund_amount), 0) AS total_refunds,
                COALESCE(SUM(CASE WHEN DATE(return_date) = CURDATE() THEN refund_amount ELSE 0 END), 0) AS today_refunds
            FROM returns WHERE status = 'Refunded';", conn))
        await using (var reader = await cmd.ExecuteReaderAsync())
        {
            if (await reader.ReadAsync())
            {
                vm.TotalNetRevenue = Math.Max(0, vm.TotalNetRevenue - reader.GetDecimal("total_refunds"));
                vm.TodayRevenue = Math.Max(0, vm.TodayRevenue - reader.GetDecimal("today_refunds"));
            }
        }

        // Gross profit from paid sales
        await using (var cmd = new MySqlCommand(@"
            SELECT COALESCE(SUM((si.unit_price - si.cost_price) * si.quantity), 0)
            FROM sale_items si
            INNER JOIN sales s ON s.id = si.sale_id
            WHERE s.payment_status = 'Paid';", conn))
        {
            vm.TotalGrossProfit = Convert.ToDecimal(await cmd.ExecuteScalarAsync());
            vm.ProfitMarginPercent = vm.TotalNetRevenue > 0
                ? Math.Round((vm.TotalGrossProfit / vm.TotalNetRevenue) * 100m, 1)
                : 0;
        }

        // Inventory & alert counts
        await using (var cmd = new MySqlCommand(@"
            SELECT
                COUNT(*) AS total_products,
                SUM(CASE WHEN stock_quantity <= reorder_level THEN 1 ELSE 0 END) AS low_stock
            FROM products WHERE is_active = TRUE;", conn))
        await using (var reader = await cmd.ExecuteReaderAsync())
        {
            if (await reader.ReadAsync())
            {
                vm.TotalProducts = reader.GetInt32("total_products");
                vm.LowStockCount = reader.IsDBNull("low_stock") ? 0 : reader.GetInt32("low_stock");
            }
        }

        await using (var cmd = new MySqlCommand(@"
            SELECT COUNT(*) FROM stock_batches
            WHERE quantity_remaining > 0 AND expiry_date IS NOT NULL
              AND expiry_date <= DATE_ADD(CURDATE(), INTERVAL 30 DAY);", conn))
        {
            vm.ExpiringSoonCount = Convert.ToInt32(await cmd.ExecuteScalarAsync());
        }

        await using (var cmd = new MySqlCommand(
            "SELECT COUNT(*) FROM stock_alerts WHERE is_resolved = FALSE;", conn))
        {
            vm.OpenAlertsCount = Convert.ToInt32(await cmd.ExecuteScalarAsync());
        }

        // Payment gateway split (from paid sales)
        await using (var cmd = new MySqlCommand(@"
            SELECT payment_method, COUNT(*) AS cnt, COALESCE(SUM(total_amount), 0) AS total
            FROM sales
            WHERE payment_status = 'Paid'
            GROUP BY payment_method;", conn))
        await using (var reader = await cmd.ExecuteReaderAsync())
        {
            while (await reader.ReadAsync())
            {
                var method = reader.GetString("payment_method");
                var cnt = reader.GetInt32("cnt");
                var total = reader.GetDecimal("total");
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
        }

        // Urgent alerts (top 5)
        vm.UrgentAlerts = (await GetStockAlertsAsync(unresolvedOnly: true)).Take(5).ToList();

        // Recent sales (top 6)
        vm.RecentSales = (await GetSalesAsync()).Take(6).ToList();

        // Recent payment transactions (top 6)
        vm.RecentPayments = (await GetPaymentTransactionsAsync()).Take(6).ToList();

        // Active AI insights (top 4)
        await using (var cmd = new MySqlCommand(@"
            SELECT id, insight_type, product_id, summary, is_acknowledged, created_at
            FROM ai_insights
            WHERE is_acknowledged = FALSE
            ORDER BY created_at DESC
            LIMIT 4;", conn))
        await using (var reader = await cmd.ExecuteReaderAsync())
        {
            while (await reader.ReadAsync())
            {
                vm.ActiveInsights.Add(new AiInsight
                {
                    Id = reader.GetInt32("id"),
                    InsightType = Enum.Parse<AiInsightType>(reader.GetString("insight_type")),
                    ProductId = reader.IsDBNull("product_id") ? null : reader.GetInt32("product_id"),
                    Summary = reader.GetString("summary"),
                    IsAcknowledged = reader.GetBoolean("is_acknowledged"),
                    CreatedAt = reader.GetDateTime("created_at")
                });
            }
        }

        // Last 7 days daily revenue & profit trend for Dashboard Chart.js
        var dailyMap = new Dictionary<DateOnly, (decimal Rev, decimal Profit)>();
        await using (var cmd = new MySqlCommand(@"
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
            ORDER BY day_date ASC;", conn))
        await using (var reader = await cmd.ExecuteReaderAsync())
        {
            while (await reader.ReadAsync())
            {
                var d = DateOnly.FromDateTime(reader.GetDateTime("day_date"));
                dailyMap[d] = (reader.GetDecimal("day_rev"), reader.GetDecimal("day_profit"));
            }
        }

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
            await using var cmd = new MySqlCommand(
                "SELECT COUNT(*) FROM stock_alerts WHERE is_resolved = FALSE;", conn);
            return Convert.ToInt32(await cmd.ExecuteScalarAsync());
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
        var list = new List<Category>();
        await using var conn = await OpenConnectionAsync();
        await using var cmd = new MySqlCommand(
            "SELECT id, name, description, created_at FROM categories ORDER BY name;", conn);
        await using var reader = await cmd.ExecuteReaderAsync();
        while (await reader.ReadAsync())
        {
            list.Add(new Category
            {
                Id = reader.GetInt32("id"),
                Name = reader.GetString("name"),
                Description = reader.IsDBNull("description") ? null : reader.GetString("description"),
                CreatedAt = reader.GetDateTime("created_at")
            });
        }
        return list;
    }

    public async Task CreateCategoryAsync(Category category)
    {
        await using var conn = await OpenConnectionAsync();
        await using var cmd = new MySqlCommand(
            "INSERT INTO categories (name, description) VALUES (@name, @desc);", conn);
        cmd.Parameters.AddWithValue("@name", category.Name.Trim());
        cmd.Parameters.AddWithValue("@desc", (object?)category.Description?.Trim() ?? DBNull.Value);
        await cmd.ExecuteNonQueryAsync();
    }

    public async Task DeleteCategoryAsync(int id)
    {
        await using var conn = await OpenConnectionAsync();
        await using var cmd = new MySqlCommand("DELETE FROM categories WHERE id = @id;", conn);
        cmd.Parameters.AddWithValue("@id", id);
        await cmd.ExecuteNonQueryAsync();
    }

    // =========================================================================
    // PRODUCTS
    // =========================================================================
    public async Task<List<Product>> GetProductsAsync(string? search = null, int? categoryId = null, bool lowStockOnly = false)
    {
        var list = new List<Product>();
        await using var conn = await OpenConnectionAsync();

        var sql = @"
            SELECT p.id, p.category_id, p.sku, p.name, p.brand, p.image_url, p.cost_price, p.selling_price,
                   p.stock_quantity, p.reorder_level, p.is_active, p.created_at, p.updated_at,
                   c.name AS category_name
            FROM products p
            INNER JOIN categories c ON c.id = p.category_id
            WHERE p.is_active = TRUE";

        if (!string.IsNullOrWhiteSpace(search))
            sql += " AND (p.name LIKE @search OR p.sku LIKE @search OR p.brand LIKE @search)";
        if (categoryId.HasValue && categoryId.Value > 0)
            sql += " AND p.category_id = @catId";
        if (lowStockOnly)
            sql += " AND p.stock_quantity <= p.reorder_level";

        sql += " ORDER BY p.name;";

        await using var cmd = new MySqlCommand(sql, conn);
        if (!string.IsNullOrWhiteSpace(search))
            cmd.Parameters.AddWithValue("@search", $"%{search.Trim()}%");
        if (categoryId.HasValue && categoryId.Value > 0)
            cmd.Parameters.AddWithValue("@catId", categoryId.Value);

        await using var reader = await cmd.ExecuteReaderAsync();
        while (await reader.ReadAsync())
        {
            list.Add(new Product
            {
                Id = reader.GetInt32("id"),
                CategoryId = reader.GetInt32("category_id"),
                Sku = reader.GetString("sku"),
                Name = reader.GetString("name"),
                Brand = reader.IsDBNull("brand") ? null : reader.GetString("brand"),
                ImageUrl = reader.IsDBNull("image_url") ? null : reader.GetString("image_url"),
                CostPrice = reader.GetDecimal("cost_price"),
                SellingPrice = reader.GetDecimal("selling_price"),
                StockQuantity = reader.GetInt32("stock_quantity"),
                ReorderLevel = reader.GetInt32("reorder_level"),
                IsActive = reader.GetBoolean("is_active"),
                CreatedAt = reader.GetDateTime("created_at"),
                UpdatedAt = reader.GetDateTime("updated_at"),
                Category = new Category { Id = reader.GetInt32("category_id"), Name = reader.GetString("category_name") }
            });
        }
        return list;
    }

    public async Task<Product?> GetProductByIdAsync(int id)
    {
        await using var conn = await OpenConnectionAsync();
        await using var cmd = new MySqlCommand(@"
            SELECT p.*, c.name AS category_name
            FROM products p
            INNER JOIN categories c ON c.id = p.category_id
            WHERE p.id = @id;", conn);
        cmd.Parameters.AddWithValue("@id", id);

        await using var reader = await cmd.ExecuteReaderAsync();
        if (!await reader.ReadAsync()) return null;

        return new Product
        {
            Id = reader.GetInt32("id"),
            CategoryId = reader.GetInt32("category_id"),
            Sku = reader.GetString("sku"),
            Name = reader.GetString("name"),
            Brand = reader.IsDBNull("brand") ? null : reader.GetString("brand"),
            ImageUrl = reader.IsDBNull("image_url") ? null : reader.GetString("image_url"),
            CostPrice = reader.GetDecimal("cost_price"),
            SellingPrice = reader.GetDecimal("selling_price"),
            StockQuantity = reader.GetInt32("stock_quantity"),
            ReorderLevel = reader.GetInt32("reorder_level"),
            IsActive = reader.GetBoolean("is_active"),
            Category = new Category { Id = reader.GetInt32("category_id"), Name = reader.GetString("category_name") }
        };
    }

    public async Task CreateProductAsync(Product product)
    {
        await using var conn = await OpenConnectionAsync();
        await using var cmd = new MySqlCommand(@"
            INSERT INTO products (category_id, sku, name, brand, image_url, cost_price, selling_price, stock_quantity, reorder_level)
            VALUES (@catId, @sku, @name, @brand, @img, @cost, @sell, @qty, @reorder);", conn);
        cmd.Parameters.AddWithValue("@catId", product.CategoryId);
        cmd.Parameters.AddWithValue("@sku", product.Sku.Trim().ToUpperInvariant());
        cmd.Parameters.AddWithValue("@name", product.Name.Trim());
        cmd.Parameters.AddWithValue("@brand", (object?)product.Brand?.Trim() ?? DBNull.Value);
        cmd.Parameters.AddWithValue("@img", (object?)product.ImageUrl?.Trim() ?? DBNull.Value);
        cmd.Parameters.AddWithValue("@cost", product.CostPrice);
        cmd.Parameters.AddWithValue("@sell", product.SellingPrice);
        cmd.Parameters.AddWithValue("@qty", product.StockQuantity);
        cmd.Parameters.AddWithValue("@reorder", product.ReorderLevel);
        await cmd.ExecuteNonQueryAsync();
    }

    public async Task UpdateProductAsync(Product product)
    {
        await using var conn = await OpenConnectionAsync();
        await using var cmd = new MySqlCommand(@"
            UPDATE products
            SET category_id = @catId, sku = @sku, name = @name, brand = @brand, image_url = @img,
                cost_price = @cost, selling_price = @sell, stock_quantity = @qty, reorder_level = @reorder
            WHERE id = @id;", conn);
        cmd.Parameters.AddWithValue("@id", product.Id);
        cmd.Parameters.AddWithValue("@catId", product.CategoryId);
        cmd.Parameters.AddWithValue("@sku", product.Sku.Trim().ToUpperInvariant());
        cmd.Parameters.AddWithValue("@name", product.Name.Trim());
        cmd.Parameters.AddWithValue("@brand", (object?)product.Brand?.Trim() ?? DBNull.Value);
        cmd.Parameters.AddWithValue("@img", (object?)product.ImageUrl?.Trim() ?? DBNull.Value);
        cmd.Parameters.AddWithValue("@cost", product.CostPrice);
        cmd.Parameters.AddWithValue("@sell", product.SellingPrice);
        cmd.Parameters.AddWithValue("@qty", product.StockQuantity);
        cmd.Parameters.AddWithValue("@reorder", product.ReorderLevel);
        await cmd.ExecuteNonQueryAsync();
    }

    public async Task DeleteProductAsync(int id)
    {
        await using var conn = await OpenConnectionAsync();
        await using var cmd = new MySqlCommand("UPDATE products SET is_active = FALSE WHERE id = @id;", conn);
        cmd.Parameters.AddWithValue("@id", id);
        await cmd.ExecuteNonQueryAsync();
    }

    // =========================================================================
    // SUPPLIERS & PURCHASES
    // =========================================================================
    public async Task<List<Supplier>> GetSuppliersAsync()
    {
        var list = new List<Supplier>();
        await using var conn = await OpenConnectionAsync();
        await using var cmd = new MySqlCommand(
            "SELECT * FROM suppliers WHERE is_active = TRUE ORDER BY name;", conn);
        await using var reader = await cmd.ExecuteReaderAsync();
        while (await reader.ReadAsync())
        {
            list.Add(new Supplier
            {
                Id = reader.GetInt32("id"),
                Name = reader.GetString("name"),
                ContactPerson = reader.IsDBNull("contact_person") ? null : reader.GetString("contact_person"),
                Phone = reader.GetString("phone"),
                Email = reader.IsDBNull("email") ? null : reader.GetString("email"),
                Address = reader.IsDBNull("address") ? null : reader.GetString("address"),
                IsActive = reader.GetBoolean("is_active"),
                CreatedAt = reader.GetDateTime("created_at")
            });
        }
        return list;
    }

    public async Task CreateSupplierAsync(Supplier supplier)
    {
        await using var conn = await OpenConnectionAsync();
        await using var cmd = new MySqlCommand(@"
            INSERT INTO suppliers (name, contact_person, phone, email, address)
            VALUES (@name, @contact, @phone, @email, @address);", conn);
        cmd.Parameters.AddWithValue("@name", supplier.Name.Trim());
        cmd.Parameters.AddWithValue("@contact", (object?)supplier.ContactPerson?.Trim() ?? DBNull.Value);
        cmd.Parameters.AddWithValue("@phone", supplier.Phone.Trim());
        cmd.Parameters.AddWithValue("@email", (object?)supplier.Email?.Trim() ?? DBNull.Value);
        cmd.Parameters.AddWithValue("@address", (object?)supplier.Address?.Trim() ?? DBNull.Value);
        await cmd.ExecuteNonQueryAsync();
    }

    public async Task DeleteSupplierAsync(int id)
    {
        await using var conn = await OpenConnectionAsync();
        await using var cmd = new MySqlCommand("UPDATE suppliers SET is_active = FALSE WHERE id = @id;", conn);
        cmd.Parameters.AddWithValue("@id", id);
        await cmd.ExecuteNonQueryAsync();
    }

    public async Task<List<Purchase>> GetPurchasesAsync()
    {
        var list = new List<Purchase>();
        await using var conn = await OpenConnectionAsync();
        await using var cmd = new MySqlCommand(@"
            SELECT pu.*, s.name AS supplier_name
            FROM purchases pu
            INNER JOIN suppliers s ON s.id = pu.supplier_id
            ORDER BY pu.purchase_date DESC;", conn);
        await using var reader = await cmd.ExecuteReaderAsync();
        while (await reader.ReadAsync())
        {
            list.Add(new Purchase
            {
                Id = reader.GetInt32("id"),
                PurchaseNumber = reader.GetString("purchase_number"),
                SupplierId = reader.GetInt32("supplier_id"),
                PurchaseDate = reader.GetDateTime("purchase_date"),
                TotalAmount = reader.GetDecimal("total_amount"),
                Status = Enum.Parse<PurchaseStatus>(reader.GetString("status")),
                Notes = reader.IsDBNull("notes") ? null : reader.GetString("notes"),
                Supplier = new Supplier { Id = reader.GetInt32("supplier_id"), Name = reader.GetString("supplier_name") }
            });
        }
        return list;
    }

    public async Task<int> CreatePurchaseAsync(CreatePurchaseViewModel model, int? userId)
    {
        await using var conn = await OpenConnectionAsync();
        await using var tx = await conn.BeginTransactionAsync();

        var lineTotal = model.Quantity * model.UnitCost;
        var poNumber = $"PO-{DateTime.UtcNow:yyyyMMdd}-{Random.Shared.Next(1000, 9999)}";
        var batchNumber = $"BCH-{DateTime.UtcNow:yyyyMMdd}-{Random.Shared.Next(100, 999)}";

        int purchaseId;
        await using (var cmd = new MySqlCommand(@"
            INSERT INTO purchases (purchase_number, supplier_id, created_by, total_amount, status, notes)
            VALUES (@po, @supId, @userId, @total, 'Received', @notes);
            SELECT LAST_INSERT_ID();", conn, tx))
        {
            cmd.Parameters.AddWithValue("@po", poNumber);
            cmd.Parameters.AddWithValue("@supId", model.SupplierId);
            cmd.Parameters.AddWithValue("@userId", (object?)userId ?? DBNull.Value);
            cmd.Parameters.AddWithValue("@total", lineTotal);
            cmd.Parameters.AddWithValue("@notes", (object?)model.Notes ?? DBNull.Value);
            purchaseId = Convert.ToInt32(await cmd.ExecuteScalarAsync());
        }

        await using (var cmd = new MySqlCommand(@"
            INSERT INTO purchase_items (purchase_id, product_id, quantity, unit_cost, line_total, expiry_date)
            VALUES (@pId, @prodId, @qty, @cost, @total, @exp);", conn, tx))
        {
            cmd.Parameters.AddWithValue("@pId", purchaseId);
            cmd.Parameters.AddWithValue("@prodId", model.ProductId);
            cmd.Parameters.AddWithValue("@qty", model.Quantity);
            cmd.Parameters.AddWithValue("@cost", model.UnitCost);
            cmd.Parameters.AddWithValue("@total", lineTotal);
            cmd.Parameters.AddWithValue("@exp", model.ExpiryDate.HasValue ? model.ExpiryDate.Value.ToDateTime(TimeOnly.MinValue) : DBNull.Value);
            await cmd.ExecuteNonQueryAsync();
        }

        // Create stock batch for expiry tracking
        await using (var cmd = new MySqlCommand(@"
            INSERT INTO stock_batches (product_id, purchase_id, batch_number, quantity_received, quantity_remaining, expiry_date)
            VALUES (@prodId, @pId, @batch, @qty, @qty, @exp);", conn, tx))
        {
            cmd.Parameters.AddWithValue("@prodId", model.ProductId);
            cmd.Parameters.AddWithValue("@pId", purchaseId);
            cmd.Parameters.AddWithValue("@batch", batchNumber);
            cmd.Parameters.AddWithValue("@qty", model.Quantity);
            cmd.Parameters.AddWithValue("@exp", model.ExpiryDate.HasValue ? model.ExpiryDate.Value.ToDateTime(TimeOnly.MinValue) : DBNull.Value);
            await cmd.ExecuteNonQueryAsync();
        }

        // Increase product stock quantity
        await using (var cmd = new MySqlCommand(
            "UPDATE products SET stock_quantity = stock_quantity + @qty, cost_price = @cost WHERE id = @prodId;", conn, tx))
        {
            cmd.Parameters.AddWithValue("@qty", model.Quantity);
            cmd.Parameters.AddWithValue("@cost", model.UnitCost);
            cmd.Parameters.AddWithValue("@prodId", model.ProductId);
            await cmd.ExecuteNonQueryAsync();
        }

        // Auto-resolve LowStock/OutOfStock alerts if stock is now above reorder_level
        await using (var cmd = new MySqlCommand(@"
            UPDATE stock_alerts sa
            INNER JOIN products p ON p.id = sa.product_id
            SET sa.is_resolved = TRUE, sa.resolved_at = NOW()
            WHERE sa.product_id = @prodId
              AND sa.alert_type IN ('LowStock', 'OutOfStock')
              AND sa.is_resolved = FALSE
              AND p.stock_quantity > p.reorder_level;", conn, tx))
        {
            cmd.Parameters.AddWithValue("@prodId", model.ProductId);
            await cmd.ExecuteNonQueryAsync();
        }

        await tx.CommitAsync();
        return purchaseId;
    }

    // =========================================================================
    // STOCK BATCHES, ALERTS & RESTOCK ANALYSIS
    // =========================================================================
    public async Task<List<StockBatch>> GetStockBatchesAsync()
    {
        var list = new List<StockBatch>();
        await using var conn = await OpenConnectionAsync();
        await using var cmd = new MySqlCommand(@"
            SELECT sb.*, p.name AS product_name, p.sku AS product_sku
            FROM stock_batches sb
            INNER JOIN products p ON p.id = sb.product_id
            ORDER BY CASE WHEN sb.expiry_date IS NULL THEN 1 ELSE 0 END, sb.expiry_date ASC;", conn);
        await using var reader = await cmd.ExecuteReaderAsync();
        while (await reader.ReadAsync())
        {
            DateOnly? expiry = reader.IsDBNull("expiry_date")
                ? null
                : DateOnly.FromDateTime(reader.GetDateTime("expiry_date"));

            list.Add(new StockBatch
            {
                Id = reader.GetInt32("id"),
                ProductId = reader.GetInt32("product_id"),
                PurchaseId = reader.IsDBNull("purchase_id") ? null : reader.GetInt32("purchase_id"),
                BatchNumber = reader.GetString("batch_number"),
                QuantityReceived = reader.GetInt32("quantity_received"),
                QuantityRemaining = reader.GetInt32("quantity_remaining"),
                ExpiryDate = expiry,
                ReceivedAt = reader.GetDateTime("received_at"),
                Product = new Product
                {
                    Id = reader.GetInt32("product_id"),
                    Name = reader.GetString("product_name"),
                    Sku = reader.GetString("product_sku")
                }
            });
        }
        return list;
    }

    public async Task<List<StockAlert>> GetStockAlertsAsync(bool unresolvedOnly = false)
    {
        var list = new List<StockAlert>();
        await using var conn = await OpenConnectionAsync();
        var sql = @"
            SELECT sa.*, p.name AS product_name, p.sku AS product_sku
            FROM stock_alerts sa
            INNER JOIN products p ON p.id = sa.product_id";
        if (unresolvedOnly)
            sql += " WHERE sa.is_resolved = FALSE";
        sql += " ORDER BY sa.is_resolved ASC, sa.created_at DESC;";

        await using var cmd = new MySqlCommand(sql, conn);
        await using var reader = await cmd.ExecuteReaderAsync();
        while (await reader.ReadAsync())
        {
            list.Add(new StockAlert
            {
                Id = reader.GetInt32("id"),
                ProductId = reader.GetInt32("product_id"),
                AlertType = Enum.Parse<StockAlertType>(reader.GetString("alert_type")),
                Message = reader.GetString("message"),
                IsResolved = reader.GetBoolean("is_resolved"),
                CreatedAt = reader.GetDateTime("created_at"),
                ResolvedAt = reader.IsDBNull("resolved_at") ? null : reader.GetDateTime("resolved_at"),
                Product = new Product
                {
                    Id = reader.GetInt32("product_id"),
                    Name = reader.GetString("product_name"),
                    Sku = reader.GetString("product_sku")
                }
            });
        }
        return list;
    }

    public async Task<int> RefreshStockAlertsAsync()
    {
        await using var conn = await OpenConnectionAsync();
        int created = 0;

        // Low stock / out of stock
        var lowProducts = await GetProductsAsync(lowStockOnly: true);
        foreach (var p in lowProducts)
        {
            var type = p.StockQuantity <= 0 ? "OutOfStock" : "LowStock";
            var msg = p.StockQuantity <= 0
                ? $"{p.Name} ({p.Sku}) is OUT OF STOCK."
                : $"{p.Name} ({p.Sku}) stock is {p.StockQuantity} (reorder level: {p.ReorderLevel}).";

            await using var existsCmd = new MySqlCommand(@"
                SELECT COUNT(*) FROM stock_alerts
                WHERE product_id = @pid AND alert_type = @type AND is_resolved = FALSE;", conn);
            existsCmd.Parameters.AddWithValue("@pid", p.Id);
            existsCmd.Parameters.AddWithValue("@type", type);
            if (Convert.ToInt32(await existsCmd.ExecuteScalarAsync()) == 0)
            {
                await using var ins = new MySqlCommand(@"
                    INSERT INTO stock_alerts (product_id, alert_type, message)
                    VALUES (@pid, @type, @msg);", conn);
                ins.Parameters.AddWithValue("@pid", p.Id);
                ins.Parameters.AddWithValue("@type", type);
                ins.Parameters.AddWithValue("@msg", msg);
                await ins.ExecuteNonQueryAsync();
                created++;
            }
        }

        // Expiring soon / expired batches
        var batches = await GetStockBatchesAsync();
        var today = DateOnly.FromDateTime(DateTime.Today);
        foreach (var b in batches.Where(x => x.QuantityRemaining > 0 && x.ExpiryDate.HasValue))
        {
            var daysLeft = b.ExpiryDate!.Value.DayNumber - today.DayNumber;
            if (daysLeft > 30) continue;

            var type = daysLeft < 0 ? "Expired" : "ExpiringSoon";
            var msg = daysLeft < 0
                ? $"Batch {b.BatchNumber} for {b.Product?.Name} expired on {b.ExpiryDate:yyyy-MM-dd}."
                : $"Batch {b.BatchNumber} for {b.Product?.Name} expires in {daysLeft} days ({b.ExpiryDate:yyyy-MM-dd}).";

            await using var existsCmd = new MySqlCommand(@"
                SELECT COUNT(*) FROM stock_alerts
                WHERE product_id = @pid AND alert_type = @type AND is_resolved = FALSE;", conn);
            existsCmd.Parameters.AddWithValue("@pid", b.ProductId);
            existsCmd.Parameters.AddWithValue("@type", type);
            if (Convert.ToInt32(await existsCmd.ExecuteScalarAsync()) == 0)
            {
                await using var ins = new MySqlCommand(@"
                    INSERT INTO stock_alerts (product_id, alert_type, message)
                    VALUES (@pid, @type, @msg);", conn);
                ins.Parameters.AddWithValue("@pid", b.ProductId);
                ins.Parameters.AddWithValue("@type", type);
                ins.Parameters.AddWithValue("@msg", msg);
                await ins.ExecuteNonQueryAsync();
                created++;
            }
        }

        return created;
    }

    public async Task ResolveAlertAsync(int alertId)
    {
        await using var conn = await OpenConnectionAsync();
        await using var cmd = new MySqlCommand(
            "UPDATE stock_alerts SET is_resolved = TRUE, resolved_at = NOW() WHERE id = @id;", conn);
        cmd.Parameters.AddWithValue("@id", alertId);
        await cmd.ExecuteNonQueryAsync();
    }

    public async Task<List<RestockSuggestionViewModel>> GetRestockSuggestionsAsync()
    {
        var list = new List<RestockSuggestionViewModel>();
        await using var conn = await OpenConnectionAsync();
        await using var cmd = new MySqlCommand(@"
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
            ORDER BY p.stock_quantity ASC;", conn);

        await using var reader = await cmd.ExecuteReaderAsync();
        while (await reader.ReadAsync())
        {
            var stock = reader.GetInt32("stock_quantity");
            var reorder = reader.GetInt32("reorder_level");
            var sold30 = reader.GetInt32("sold_30d");
            var cost = reader.GetDecimal("cost_price");
            var target = Math.Max(reorder * 2, sold30 + reorder);
            var recommended = Math.Max(10, target - stock);

            list.Add(new RestockSuggestionViewModel
            {
                ProductId = reader.GetInt32("id"),
                Sku = reader.GetString("sku"),
                ProductName = reader.GetString("name"),
                CategoryName = reader.GetString("category_name"),
                CurrentStock = stock,
                ReorderLevel = reorder,
                UnitsSoldLast30Days = sold30,
                RecommendedOrderQty = recommended,
                EstimatedRestockCost = recommended * cost
            });
        }
        return list;
    }

    // =========================================================================
    // CUSTOMERS
    // =========================================================================
    public async Task<List<Customer>> GetCustomersAsync()
    {
        var list = new List<Customer>();
        await using var conn = await OpenConnectionAsync();
        await using var cmd = new MySqlCommand("SELECT * FROM customers ORDER BY full_name;", conn);
        await using var reader = await cmd.ExecuteReaderAsync();
        while (await reader.ReadAsync())
        {
            list.Add(new Customer
            {
                Id = reader.GetInt32("id"),
                FullName = reader.GetString("full_name"),
                Phone = reader.GetString("phone"),
                Email = reader.IsDBNull("email") ? null : reader.GetString("email"),
                Address = reader.IsDBNull("address") ? null : reader.GetString("address"),
                CreatedAt = reader.GetDateTime("created_at")
            });
        }
        return list;
    }

    public async Task<Customer?> GetCustomerByIdAsync(int id)
    {
        await using var conn = await OpenConnectionAsync();
        await using var cmd = new MySqlCommand("SELECT * FROM customers WHERE id = @id;", conn);
        cmd.Parameters.AddWithValue("@id", id);
        await using var reader = await cmd.ExecuteReaderAsync();
        if (!await reader.ReadAsync()) return null;

        return new Customer
        {
            Id = reader.GetInt32("id"),
            FullName = reader.GetString("full_name"),
            Phone = reader.GetString("phone"),
            Email = reader.IsDBNull("email") ? null : reader.GetString("email"),
            Address = reader.IsDBNull("address") ? null : reader.GetString("address"),
            CreatedAt = reader.GetDateTime("created_at")
        };
    }

    public async Task CreateCustomerAsync(Customer customer)
    {
        await using var conn = await OpenConnectionAsync();
        await using var cmd = new MySqlCommand(@"
            INSERT INTO customers (full_name, phone, email, address)
            VALUES (@name, @phone, @email, @address);", conn);
        cmd.Parameters.AddWithValue("@name", customer.FullName.Trim());
        cmd.Parameters.AddWithValue("@phone", customer.Phone.Trim());
        cmd.Parameters.AddWithValue("@email", (object?)customer.Email?.Trim() ?? DBNull.Value);
        cmd.Parameters.AddWithValue("@address", (object?)customer.Address?.Trim() ?? DBNull.Value);
        await cmd.ExecuteNonQueryAsync();
    }

    // =========================================================================
    // SALES & PAYMENT TRANSACTIONS
    // =========================================================================
    public async Task<List<Sale>> GetSalesAsync()
    {
        var list = new List<Sale>();
        await using var conn = await OpenConnectionAsync();
        await using var cmd = new MySqlCommand(@"
            SELECT s.*, c.full_name AS customer_name, c.phone AS customer_phone
            FROM sales s
            LEFT JOIN customers c ON c.id = s.customer_id
            ORDER BY s.sale_date DESC;", conn);
        await using var reader = await cmd.ExecuteReaderAsync();
        while (await reader.ReadAsync())
        {
            list.Add(new Sale
            {
                Id = reader.GetInt32("id"),
                InvoiceNumber = reader.GetString("invoice_number"),
                CustomerId = reader.IsDBNull("customer_id") ? null : reader.GetInt32("customer_id"),
                SaleDate = reader.GetDateTime("sale_date"),
                Subtotal = reader.GetDecimal("subtotal"),
                DiscountAmount = reader.GetDecimal("discount_amount"),
                TotalAmount = reader.GetDecimal("total_amount"),
                Currency = reader.GetString("currency"),
                PaymentMethod = Enum.Parse<PaymentMethod>(reader.GetString("payment_method")),
                PaymentChannel = reader.GetString("payment_channel"),
                PaymentStatus = Enum.Parse<PaymentStatus>(reader.GetString("payment_status")),
                Status = Enum.Parse<SaleStatus>(reader.GetString("status")),
                Customer = reader.IsDBNull("customer_name")
                    ? null
                    : new Customer
                    {
                        FullName = reader.GetString("customer_name"),
                        Phone = reader.IsDBNull("customer_phone") ? "" : reader.GetString("customer_phone")
                    }
            });
        }
        return list;
    }

    public async Task<Sale?> GetSaleDetailsAsync(int saleId)
    {
        await using var conn = await OpenConnectionAsync();
        Sale? sale = null;

        await using (var cmd = new MySqlCommand(@"
            SELECT s.*, c.full_name AS customer_name, c.phone AS customer_phone, c.email AS customer_email, c.address AS customer_address
            FROM sales s
            LEFT JOIN customers c ON c.id = s.customer_id
            WHERE s.id = @id;", conn))
        {
            cmd.Parameters.AddWithValue("@id", saleId);
            await using var reader = await cmd.ExecuteReaderAsync();
            if (await reader.ReadAsync())
            {
                sale = new Sale
                {
                    Id = reader.GetInt32("id"),
                    InvoiceNumber = reader.GetString("invoice_number"),
                    CustomerId = reader.IsDBNull("customer_id") ? null : reader.GetInt32("customer_id"),
                    SaleDate = reader.GetDateTime("sale_date"),
                    Subtotal = reader.GetDecimal("subtotal"),
                    DiscountAmount = reader.GetDecimal("discount_amount"),
                    TotalAmount = reader.GetDecimal("total_amount"),
                    Currency = reader.GetString("currency"),
                    PaymentMethod = Enum.Parse<PaymentMethod>(reader.GetString("payment_method")),
                    PaymentChannel = reader.GetString("payment_channel"),
                    PaymentStatus = Enum.Parse<PaymentStatus>(reader.GetString("payment_status")),
                    Status = Enum.Parse<SaleStatus>(reader.GetString("status")),
                    Customer = reader.IsDBNull("customer_name")
                        ? null
                        : new Customer
                        {
                            FullName = reader.GetString("customer_name"),
                            Phone = reader.IsDBNull("customer_phone") ? "" : reader.GetString("customer_phone"),
                            Email = reader.IsDBNull("customer_email") ? null : reader.GetString("customer_email"),
                            Address = reader.IsDBNull("customer_address") ? null : reader.GetString("customer_address")
                        }
                };
            }
        }

        if (sale is null) return null;

        // Load line items
        await using (var cmd = new MySqlCommand(@"
            SELECT si.*, p.name AS product_name, p.sku AS product_sku
            FROM sale_items si
            INNER JOIN products p ON p.id = si.product_id
            WHERE si.sale_id = @id;", conn))
        {
            cmd.Parameters.AddWithValue("@id", saleId);
            await using var reader = await cmd.ExecuteReaderAsync();
            while (await reader.ReadAsync())
            {
                sale.Items.Add(new SaleItem
                {
                    Id = reader.GetInt32("id"),
                    SaleId = saleId,
                    ProductId = reader.GetInt32("product_id"),
                    Quantity = reader.GetInt32("quantity"),
                    UnitPrice = reader.GetDecimal("unit_price"),
                    CostPrice = reader.GetDecimal("cost_price"),
                    LineTotal = reader.GetDecimal("line_total"),
                    Product = new Product
                    {
                        Id = reader.GetInt32("product_id"),
                        Name = reader.GetString("product_name"),
                        Sku = reader.GetString("product_sku")
                    }
                });
            }
        }

        // Load latest payment transaction
        await using (var cmd = new MySqlCommand(@"
            SELECT * FROM payment_transactions
            WHERE sale_id = @id
            ORDER BY created_at DESC LIMIT 1;", conn))
        {
            cmd.Parameters.AddWithValue("@id", saleId);
            await using var reader = await cmd.ExecuteReaderAsync();
            if (await reader.ReadAsync())
            {
                sale.LatestPayment = MapPaymentTransaction(reader);
            }
        }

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

        int saleId;
        await using (var cmd = new MySqlCommand(@"
            INSERT INTO sales (invoice_number, customer_id, created_by, subtotal, discount_amount, total_amount,
                               currency, payment_method, payment_channel, payment_status, status)
            VALUES (@inv, @custId, @userId, @sub, @disc, @total, @curr, @pm, @chan, @pstat, @stat);
            SELECT LAST_INSERT_ID();", conn, tx))
        {
            cmd.Parameters.AddWithValue("@inv", invoice);
            cmd.Parameters.AddWithValue("@custId", (object?)model.CustomerId ?? DBNull.Value);
            cmd.Parameters.AddWithValue("@userId", (object?)userId ?? DBNull.Value);
            cmd.Parameters.AddWithValue("@sub", subtotal);
            cmd.Parameters.AddWithValue("@disc", discount);
            cmd.Parameters.AddWithValue("@total", total);
            cmd.Parameters.AddWithValue("@curr", currency);
            cmd.Parameters.AddWithValue("@pm", paymentMethod.ToString());
            cmd.Parameters.AddWithValue("@chan", paymentChannel);
            cmd.Parameters.AddWithValue("@pstat", markPaidImmediately ? "Paid" : "Pending");
            cmd.Parameters.AddWithValue("@stat", markPaidImmediately ? "Completed" : "PendingPayment");
            saleId = Convert.ToInt32(await cmd.ExecuteScalarAsync());
        }

        await using (var cmd = new MySqlCommand(@"
            INSERT INTO sale_items (sale_id, product_id, quantity, unit_price, cost_price, line_total)
            VALUES (@sId, @pId, @qty, @price, @cost, @line);", conn, tx))
        {
            cmd.Parameters.AddWithValue("@sId", saleId);
            cmd.Parameters.AddWithValue("@pId", product.Id);
            cmd.Parameters.AddWithValue("@qty", model.Quantity);
            cmd.Parameters.AddWithValue("@price", product.SellingPrice);
            cmd.Parameters.AddWithValue("@cost", product.CostPrice);
            cmd.Parameters.AddWithValue("@line", subtotal);
            await cmd.ExecuteNonQueryAsync();
        }

        if (markPaidImmediately)
        {
            await DeductStockInternalAsync(conn, tx, product.Id, model.Quantity);
        }

        await tx.CommitAsync();
        return (saleId, invoice, total);
    }

    public async Task MarkSalePaidAndDeductStockAsync(int saleId)
    {
        await using var conn = await OpenConnectionAsync();
        await using var tx = await conn.BeginTransactionAsync();

        // Check if already paid so callbacks are idempotent
        await using (var checkCmd = new MySqlCommand(
            "SELECT payment_status FROM sales WHERE id = @id FOR UPDATE;", conn, tx))
        {
            checkCmd.Parameters.AddWithValue("@id", saleId);
            var current = (await checkCmd.ExecuteScalarAsync())?.ToString();
            if (current == "Paid")
            {
                await tx.CommitAsync();
                return;
            }
        }

        await using (var upd = new MySqlCommand(
            "UPDATE sales SET payment_status = 'Paid', status = 'Completed' WHERE id = @id;", conn, tx))
        {
            upd.Parameters.AddWithValue("@id", saleId);
            await upd.ExecuteNonQueryAsync();
        }

        // Deduct stock for all items in this sale
        var items = new List<(int ProductId, int Quantity)>();
        await using (var cmd = new MySqlCommand(
            "SELECT product_id, quantity FROM sale_items WHERE sale_id = @id;", conn, tx))
        {
            cmd.Parameters.AddWithValue("@id", saleId);
            await using var reader = await cmd.ExecuteReaderAsync();
            while (await reader.ReadAsync())
                items.Add((reader.GetInt32("product_id"), reader.GetInt32("quantity")));
        }

        foreach (var (productId, quantity) in items)
        {
            await DeductStockInternalAsync(conn, tx, productId, quantity);
        }

        await tx.CommitAsync();
    }

    private static async Task DeductStockInternalAsync(MySqlConnection conn, MySqlTransaction tx, int productId, int quantity)
    {
        await using (var cmd = new MySqlCommand(
            "UPDATE products SET stock_quantity = GREATEST(0, stock_quantity - @qty) WHERE id = @pid;", conn, tx))
        {
            cmd.Parameters.AddWithValue("@qty", quantity);
            cmd.Parameters.AddWithValue("@pid", productId);
            await cmd.ExecuteNonQueryAsync();
        }

        // FEFO batch deduction (First Expired, First Out)
        int remainingToDeduct = quantity;
        var batches = new List<(int Id, int Remaining)>();
        await using (var cmd = new MySqlCommand(@"
            SELECT id, quantity_remaining FROM stock_batches
            WHERE product_id = @pid AND quantity_remaining > 0
            ORDER BY CASE WHEN expiry_date IS NULL THEN 1 ELSE 0 END, expiry_date ASC, received_at ASC;", conn, tx))
        {
            cmd.Parameters.AddWithValue("@pid", productId);
            await using var reader = await cmd.ExecuteReaderAsync();
            while (await reader.ReadAsync())
                batches.Add((reader.GetInt32("id"), reader.GetInt32("quantity_remaining")));
        }

        foreach (var (batchId, batchRemaining) in batches)
        {
            if (remainingToDeduct <= 0) break;
            var take = Math.Min(batchRemaining, remainingToDeduct);
            await using var upd = new MySqlCommand(
                "UPDATE stock_batches SET quantity_remaining = quantity_remaining - @take WHERE id = @bid;", conn, tx);
            upd.Parameters.AddWithValue("@take", take);
            upd.Parameters.AddWithValue("@bid", batchId);
            await upd.ExecuteNonQueryAsync();
            remainingToDeduct -= take;
        }
    }

    public async Task MarkSaleFailedAsync(int saleId, SaleStatus status)
    {
        await using var conn = await OpenConnectionAsync();
        await using var cmd = new MySqlCommand(
            "UPDATE sales SET payment_status = 'Failed', status = @stat WHERE id = @id AND payment_status <> 'Paid';", conn);
        cmd.Parameters.AddWithValue("@stat", status.ToString());
        cmd.Parameters.AddWithValue("@id", saleId);
        await cmd.ExecuteNonQueryAsync();
    }

    public async Task<List<PaymentTransaction>> GetPaymentTransactionsAsync()
    {
        var list = new List<PaymentTransaction>();
        await using var conn = await OpenConnectionAsync();
        await using var cmd = new MySqlCommand(@"
            SELECT pt.*, s.invoice_number, c.full_name AS customer_name
            FROM payment_transactions pt
            INNER JOIN sales s ON s.id = pt.sale_id
            LEFT JOIN customers c ON c.id = s.customer_id
            ORDER BY pt.created_at DESC;", conn);
        await using var reader = await cmd.ExecuteReaderAsync();
        while (await reader.ReadAsync())
        {
            var pt = MapPaymentTransaction(reader);
            pt.InvoiceNumber = reader.GetString("invoice_number");
            pt.CustomerName = reader.IsDBNull("customer_name") ? "Walk-in Customer" : reader.GetString("customer_name");
            list.Add(pt);
        }
        return list;
    }

    public async Task<PaymentTransaction?> GetPaymentByMerchantTranIdAsync(string merchantTranId)
    {
        await using var conn = await OpenConnectionAsync();
        await using var cmd = new MySqlCommand(@"
            SELECT pt.*, s.invoice_number, c.full_name AS customer_name
            FROM payment_transactions pt
            INNER JOIN sales s ON s.id = pt.sale_id
            LEFT JOIN customers c ON c.id = s.customer_id
            WHERE pt.merchant_tran_id = @tid;", conn);
        cmd.Parameters.AddWithValue("@tid", merchantTranId);
        await using var reader = await cmd.ExecuteReaderAsync();
        if (!await reader.ReadAsync()) return null;

        var pt = MapPaymentTransaction(reader);
        pt.InvoiceNumber = reader.GetString("invoice_number");
        pt.CustomerName = reader.IsDBNull("customer_name") ? "Walk-in Customer" : reader.GetString("customer_name");
        return pt;
    }

    public async Task CreatePaymentTransactionAsync(PaymentTransaction tx)
    {
        await using var conn = await OpenConnectionAsync();
        await using var cmd = new MySqlCommand(@"
            INSERT INTO payment_transactions
                (sale_id, gateway, payment_channel, currency, amount, merchant_tran_id,
                 gateway_session_id, gateway_tran_id, validation_id, status, is_sandbox, notes, paid_at)
            VALUES
                (@saleId, @gw, @chan, @curr, @amt, @mtid, @gsid, @gtid, @vid, @stat, @sb, @notes, @paidAt);", conn);
        cmd.Parameters.AddWithValue("@saleId", tx.SaleId);
        cmd.Parameters.AddWithValue("@gw", tx.Gateway.ToString());
        cmd.Parameters.AddWithValue("@chan", tx.PaymentChannel);
        cmd.Parameters.AddWithValue("@curr", tx.Currency);
        cmd.Parameters.AddWithValue("@amt", tx.Amount);
        cmd.Parameters.AddWithValue("@mtid", tx.MerchantTranId);
        cmd.Parameters.AddWithValue("@gsid", (object?)tx.GatewaySessionId ?? DBNull.Value);
        cmd.Parameters.AddWithValue("@gtid", (object?)tx.GatewayTranId ?? DBNull.Value);
        cmd.Parameters.AddWithValue("@vid", (object?)tx.ValidationId ?? DBNull.Value);
        cmd.Parameters.AddWithValue("@stat", tx.Status.ToString());
        cmd.Parameters.AddWithValue("@sb", tx.IsSandbox);
        cmd.Parameters.AddWithValue("@notes", (object?)tx.Notes ?? DBNull.Value);
        cmd.Parameters.AddWithValue("@paidAt", (object?)tx.PaidAt ?? DBNull.Value);
        await cmd.ExecuteNonQueryAsync();
    }

    public async Task UpdatePaymentTransactionStatusAsync(
        string merchantTranId,
        PaymentTransactionStatus status,
        string? gatewayTranId = null,
        string? validationId = null,
        string? notes = null)
    {
        await using var conn = await OpenConnectionAsync();
        await using var cmd = new MySqlCommand(@"
            UPDATE payment_transactions
            SET status = @stat,
                gateway_tran_id = COALESCE(@gtid, gateway_tran_id),
                validation_id = COALESCE(@vid, validation_id),
                notes = COALESCE(@notes, notes),
                paid_at = CASE WHEN @stat = 'Paid' THEN NOW() ELSE paid_at END
            WHERE merchant_tran_id = @mtid;", conn);
        cmd.Parameters.AddWithValue("@stat", status.ToString());
        cmd.Parameters.AddWithValue("@gtid", (object?)gatewayTranId ?? DBNull.Value);
        cmd.Parameters.AddWithValue("@vid", (object?)validationId ?? DBNull.Value);
        cmd.Parameters.AddWithValue("@notes", (object?)notes ?? DBNull.Value);
        cmd.Parameters.AddWithValue("@mtid", merchantTranId);
        await cmd.ExecuteNonQueryAsync();
    }

    private static PaymentTransaction MapPaymentTransaction(MySqlDataReader reader) => new()
    {
        Id = reader.GetInt32("id"),
        SaleId = reader.GetInt32("sale_id"),
        Gateway = Enum.Parse<PaymentGatewayType>(reader.GetString("gateway")),
        PaymentChannel = reader.GetString("payment_channel"),
        Currency = reader.GetString("currency"),
        Amount = reader.GetDecimal("amount"),
        MerchantTranId = reader.GetString("merchant_tran_id"),
        GatewaySessionId = reader.IsDBNull("gateway_session_id") ? null : reader.GetString("gateway_session_id"),
        GatewayTranId = reader.IsDBNull("gateway_tran_id") ? null : reader.GetString("gateway_tran_id"),
        ValidationId = reader.IsDBNull("validation_id") ? null : reader.GetString("validation_id"),
        Status = Enum.Parse<PaymentTransactionStatus>(reader.GetString("status")),
        IsSandbox = reader.GetBoolean("is_sandbox"),
        Notes = reader.IsDBNull("notes") ? null : reader.GetString("notes"),
        PaidAt = reader.IsDBNull("paid_at") ? null : reader.GetDateTime("paid_at"),
        CreatedAt = reader.GetDateTime("created_at")
    };

    // =========================================================================
    // RETURNS & REFUNDS
    // =========================================================================
    public async Task<List<ReturnRecord>> GetReturnsAsync()
    {
        var list = new List<ReturnRecord>();
        await using var conn = await OpenConnectionAsync();
        await using var cmd = new MySqlCommand(@"
            SELECT r.*, s.invoice_number, p.name AS product_name, p.sku AS product_sku
            FROM returns r
            INNER JOIN sales s ON s.id = r.sale_id
            INNER JOIN products p ON p.id = r.product_id
            ORDER BY r.return_date DESC;", conn);
        await using var reader = await cmd.ExecuteReaderAsync();
        while (await reader.ReadAsync())
        {
            list.Add(new ReturnRecord
            {
                Id = reader.GetInt32("id"),
                SaleId = reader.GetInt32("sale_id"),
                ProductId = reader.GetInt32("product_id"),
                Quantity = reader.GetInt32("quantity"),
                Reason = reader.GetString("reason"),
                RefundAmount = reader.GetDecimal("refund_amount"),
                RestockItem = reader.GetBoolean("restock_item"),
                Status = Enum.Parse<ReturnStatus>(reader.GetString("status")),
                ReturnDate = reader.GetDateTime("return_date"),
                Sale = new Sale { Id = reader.GetInt32("sale_id"), InvoiceNumber = reader.GetString("invoice_number") },
                Product = new Product
                {
                    Id = reader.GetInt32("product_id"),
                    Name = reader.GetString("product_name"),
                    Sku = reader.GetString("product_sku")
                }
            });
        }
        return list;
    }

    public async Task CreateReturnAsync(CreateReturnViewModel model)
    {
        await using var conn = await OpenConnectionAsync();
        await using var tx = await conn.BeginTransactionAsync();

        await using (var cmd = new MySqlCommand(@"
            INSERT INTO returns (sale_id, product_id, quantity, reason, refund_amount, restock_item, status)
            VALUES (@sId, @pId, @qty, @reason, @refund, @restock, 'Refunded');", conn, tx))
        {
            cmd.Parameters.AddWithValue("@sId", model.SaleId);
            cmd.Parameters.AddWithValue("@pId", model.ProductId);
            cmd.Parameters.AddWithValue("@qty", model.Quantity);
            cmd.Parameters.AddWithValue("@reason", model.Reason.Trim());
            cmd.Parameters.AddWithValue("@refund", model.RefundAmount);
            cmd.Parameters.AddWithValue("@restock", model.RestockItem);
            await cmd.ExecuteNonQueryAsync();
        }

        if (model.RestockItem)
        {
            await using var cmd = new MySqlCommand(
                "UPDATE products SET stock_quantity = stock_quantity + @qty WHERE id = @pId;", conn, tx);
            cmd.Parameters.AddWithValue("@qty", model.Quantity);
            cmd.Parameters.AddWithValue("@pId", model.ProductId);
            await cmd.ExecuteNonQueryAsync();
        }

        await using (var cmd = new MySqlCommand(
            "UPDATE sales SET status = 'PartiallyReturned' WHERE id = @sId;", conn, tx))
        {
            cmd.Parameters.AddWithValue("@sId", model.SaleId);
            await cmd.ExecuteNonQueryAsync();
        }

        await tx.CommitAsync();
    }

    // =========================================================================
    // REVENUE & PROFIT REPORTS
    // =========================================================================
    public async Task<RevenueReportViewModel> GetRevenueReportAsync()
    {
        var vm = new RevenueReportViewModel();
        await using var conn = await OpenConnectionAsync();

        await using (var cmd = new MySqlCommand(@"
            SELECT
                COALESCE(SUM(subtotal), 0) AS gross_sales,
                COALESCE(SUM(discount_amount), 0) AS discounts,
                COALESCE(SUM(total_amount), 0) AS net_before_returns,
                COUNT(*) AS cnt
            FROM sales
            WHERE payment_status = 'Paid';", conn))
        await using (var reader = await cmd.ExecuteReaderAsync())
        {
            if (await reader.ReadAsync())
            {
                vm.GrossSales = reader.GetDecimal("gross_sales");
                vm.TotalDiscounts = reader.GetDecimal("discounts");
                vm.NetRevenue = reader.GetDecimal("net_before_returns");
                vm.CompletedSalesCount = reader.GetInt32("cnt");
            }
        }

        await using (var cmd = new MySqlCommand(@"
            SELECT COUNT(*) AS cnt, COALESCE(SUM(refund_amount), 0) AS total_refunds
            FROM returns WHERE status = 'Refunded';", conn))
        await using (var reader = await cmd.ExecuteReaderAsync())
        {
            if (await reader.ReadAsync())
            {
                vm.ReturnsCount = reader.GetInt32("cnt");
                vm.TotalRefunds = reader.GetDecimal("total_refunds");
            }
        }

        vm.NetRevenue = Math.Max(0, vm.NetRevenue - vm.TotalRefunds);

        await using (var cmd = new MySqlCommand(@"
            SELECT COALESCE(SUM(si.cost_price * si.quantity), 0) AS cogs
            FROM sale_items si
            INNER JOIN sales s ON s.id = si.sale_id
            WHERE s.payment_status = 'Paid';", conn))
        {
            vm.TotalCostOfGoods = Convert.ToDecimal(await cmd.ExecuteScalarAsync());
        }

        vm.GrossProfit = vm.NetRevenue - vm.TotalCostOfGoods;
        vm.ProfitMarginPercent = vm.NetRevenue > 0
            ? Math.Round((vm.GrossProfit / vm.NetRevenue) * 100m, 1)
            : 0;

        // Gateway breakdown
        await using (var cmd = new MySqlCommand(@"
            SELECT gateway, payment_channel, currency, COUNT(*) AS cnt, COALESCE(SUM(amount), 0) AS total
            FROM payment_transactions
            WHERE status = 'Paid'
            GROUP BY gateway, payment_channel, currency
            ORDER BY total DESC;", conn))
        await using (var reader = await cmd.ExecuteReaderAsync())
        {
            while (await reader.ReadAsync())
            {
                vm.GatewayBreakdown.Add(new GatewaySummaryRow
                {
                    Gateway = reader.GetString("gateway"),
                    Channel = reader.GetString("payment_channel"),
                    Currency = reader.GetString("currency"),
                    TransactionCount = reader.GetInt32("cnt"),
                    TotalAmount = reader.GetDecimal("total")
                });
            }
        }

        // Top selling products
        await using (var cmd = new MySqlCommand(@"
            SELECT p.sku, p.name, SUM(si.quantity) AS units,
                   SUM(si.line_total) AS revenue,
                   SUM((si.unit_price - si.cost_price) * si.quantity) AS profit
            FROM sale_items si
            INNER JOIN sales s ON s.id = si.sale_id
            INNER JOIN products p ON p.id = si.product_id
            WHERE s.payment_status = 'Paid'
            GROUP BY p.id, p.sku, p.name
            ORDER BY revenue DESC
            LIMIT 8;", conn))
        await using (var reader = await cmd.ExecuteReaderAsync())
        {
            while (await reader.ReadAsync())
            {
                vm.TopProducts.Add(new TopProductRow
                {
                    Sku = reader.GetString("sku"),
                    ProductName = reader.GetString("name"),
                    UnitsSold = reader.GetInt32("units"),
                    Revenue = reader.GetDecimal("revenue"),
                    Profit = reader.GetDecimal("profit")
                });
            }
        }

        return vm;
    }

    // =========================================================================
    // USERS & AUTH
    // =========================================================================
    public async Task<User?> AuthenticateUserAsync(string email, string password)
    {
        await using var conn = await OpenConnectionAsync();
        await using var cmd = new MySqlCommand(@"
            SELECT * FROM users
            WHERE email = @email AND password_hash = @pwd AND is_active = TRUE
            LIMIT 1;", conn);
        cmd.Parameters.AddWithValue("@email", email.Trim().ToLowerInvariant());
        cmd.Parameters.AddWithValue("@pwd", password);

        await using var reader = await cmd.ExecuteReaderAsync();
        if (!await reader.ReadAsync()) return null;

        return new User
        {
            Id = reader.GetInt32("id"),
            FullName = reader.GetString("full_name"),
            Email = reader.GetString("email"),
            Role = Enum.Parse<UserRole>(reader.GetString("role")),
            IsActive = reader.GetBoolean("is_active"),
            CreatedAt = reader.GetDateTime("created_at")
        };
    }

    public async Task<User?> GetUserByIdAsync(int id)
    {
        await using var conn = await OpenConnectionAsync();
        await using var cmd = new MySqlCommand("SELECT * FROM users WHERE id = @id LIMIT 1;", conn);
        cmd.Parameters.AddWithValue("@id", id);
        await using var reader = await cmd.ExecuteReaderAsync();
        if (!await reader.ReadAsync()) return null;

        return new User
        {
            Id = reader.GetInt32("id"),
            FullName = reader.GetString("full_name"),
            Email = reader.GetString("email"),
            Role = Enum.Parse<UserRole>(reader.GetString("role")),
            IsActive = reader.GetBoolean("is_active"),
            CreatedAt = reader.GetDateTime("created_at")
        };
    }

    public async Task<List<User>> GetUsersAsync()
    {
        var list = new List<User>();
        await using var conn = await OpenConnectionAsync();
        await using var cmd = new MySqlCommand("SELECT * FROM users ORDER BY created_at DESC;", conn);
        await using var reader = await cmd.ExecuteReaderAsync();
        while (await reader.ReadAsync())
        {
            list.Add(new User
            {
                Id = reader.GetInt32("id"),
                FullName = reader.GetString("full_name"),
                Email = reader.GetString("email"),
                Role = Enum.Parse<UserRole>(reader.GetString("role")),
                IsActive = reader.GetBoolean("is_active"),
                CreatedAt = reader.GetDateTime("created_at")
            });
        }
        return list;
    }

    public async Task CreateUserAsync(User user)
    {
        await using var conn = await OpenConnectionAsync();
        await using var cmd = new MySqlCommand(@"
            INSERT INTO users (full_name, email, password_hash, role, is_active)
            VALUES (@name, @email, @pwd, @role, TRUE);", conn);
        cmd.Parameters.AddWithValue("@name", user.FullName.Trim());
        cmd.Parameters.AddWithValue("@email", user.Email.Trim().ToLowerInvariant());
        cmd.Parameters.AddWithValue("@pwd", user.PasswordHash);
        cmd.Parameters.AddWithValue("@role", user.Role.ToString());
        await cmd.ExecuteNonQueryAsync();
    }

    public async Task UpdateUserProfileAsync(int userId, string fullName, string email)
    {
        await using var conn = await OpenConnectionAsync();
        await using var cmd = new MySqlCommand(
            "UPDATE users SET full_name = @name, email = @email WHERE id = @id;", conn);
        cmd.Parameters.AddWithValue("@name", fullName.Trim());
        cmd.Parameters.AddWithValue("@email", email.Trim().ToLowerInvariant());
        cmd.Parameters.AddWithValue("@id", userId);
        await cmd.ExecuteNonQueryAsync();
    }

    public async Task<bool> ChangeUserPasswordAsync(int userId, string currentPassword, string newPassword)
    {
        await using var conn = await OpenConnectionAsync();
        await using (var check = new MySqlCommand(
            "SELECT COUNT(*) FROM users WHERE id = @id AND password_hash = @cur;", conn))
        {
            check.Parameters.AddWithValue("@id", userId);
            check.Parameters.AddWithValue("@cur", currentPassword);
            if (Convert.ToInt32(await check.ExecuteScalarAsync()) == 0)
                return false;
        }

        await using (var upd = new MySqlCommand(
            "UPDATE users SET password_hash = @pwd WHERE id = @id;", conn))
        {
            upd.Parameters.AddWithValue("@pwd", newPassword);
            upd.Parameters.AddWithValue("@id", userId);
            await upd.ExecuteNonQueryAsync();
        }
        return true;
    }
}
