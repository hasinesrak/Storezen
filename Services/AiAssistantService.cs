using System.Data;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using MySqlConnector;
using Storezen.Data;
using Storezen.Models;

namespace Storezen.Services;

public class AiAssistantService(
    IDbConnectionFactory connectionFactory,
    IStoreRepository storeRepository,
    IHttpClientFactory httpClientFactory)
    : IAiAssistantService
{
    private string GroqApiKey => Environment.GetEnvironmentVariable("GROQ_API_KEY") ?? string.Empty;
    public string GroqModel => Environment.GetEnvironmentVariable("GROQ_MODEL") is { Length: > 0 } m ? m : "qwen/qwen3.8-27b";
    public bool IsGroqConfigured => !string.IsNullOrWhiteSpace(GroqApiKey);

    private static readonly Regex ForbiddenSqlRegex = new(
        @"\b(INSERT|UPDATE|DELETE|DROP|ALTER|TRUNCATE|CREATE|REPLACE|RENAME|GRANT|REVOKE|SET|CALL|EXEC|LOAD|OUTFILE|INTO|LOCK|UNLOCK|PASSWORD_HASH)\b",
        RegexOptions.IgnoreCase | RegexOptions.Compiled);

    private async Task<MySqlConnection> OpenConnectionAsync()
    {
        var conn = (MySqlConnection)connectionFactory.CreateConnection();
        await conn.OpenAsync();
        return conn;
    }

    public async Task<AiAssistantViewModel> GetAssistantViewModelAsync(int? sessionId = null)
    {
        var vm = new AiAssistantViewModel();
        await using var conn = await OpenConnectionAsync();

        await using (var cmd = new MySqlCommand(
            "SELECT * FROM ai_chat_sessions ORDER BY updated_at DESC LIMIT 30;", conn))
        await using (var reader = await cmd.ExecuteReaderAsync())
        {
            while (await reader.ReadAsync())
            {
                vm.Sessions.Add(new AiChatSession
                {
                    Id = reader.GetInt32("id"),
                    UserId = reader.IsDBNull("user_id") ? null : reader.GetInt32("user_id"),
                    Title = reader.GetString("title"),
                    CreatedAt = reader.GetDateTime("created_at"),
                    UpdatedAt = reader.GetDateTime("updated_at")
                });
            }
        }

        if (vm.Sessions.Count == 0)
        {
            var newId = await CreateSessionAsync(null, "Store Analytics Chat");
            vm.Sessions.Add(new AiChatSession { Id = newId, Title = "Store Analytics Chat" });
        }

        vm.ActiveSession = sessionId.HasValue
            ? vm.Sessions.FirstOrDefault(s => s.Id == sessionId.Value) ?? vm.Sessions[0]
            : vm.Sessions[0];

        await using (var cmd = new MySqlCommand(
            "SELECT * FROM ai_chat_messages WHERE session_id = @sid ORDER BY created_at ASC;", conn))
        {
            cmd.Parameters.AddWithValue("@sid", vm.ActiveSession.Id);
            await using var reader = await cmd.ExecuteReaderAsync();
            while (await reader.ReadAsync())
            {
                vm.Messages.Add(new AiChatMessage
                {
                    Id = reader.GetInt32("id"),
                    SessionId = reader.GetInt32("session_id"),
                    Sender = Enum.Parse<AiMessageSender>(reader.GetString("sender")),
                    Message = reader.GetString("message"),
                    CreatedAt = reader.GetDateTime("created_at")
                });
            }
        }

        await using (var cmd = new MySqlCommand(
            "SELECT * FROM ai_insights ORDER BY is_acknowledged ASC, created_at DESC LIMIT 12;", conn))
        await using (var reader = await cmd.ExecuteReaderAsync())
        {
            while (await reader.ReadAsync())
            {
                vm.Insights.Add(new AiInsight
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

        return vm;
    }

    public async Task<int> CreateSessionAsync(int? userId, string title = "New Store Chat")
    {
        await using var conn = await OpenConnectionAsync();
        await using var cmd = new MySqlCommand(@"
            INSERT INTO ai_chat_sessions (user_id, title) VALUES (@uid, @title);
            SELECT LAST_INSERT_ID();", conn);
        cmd.Parameters.AddWithValue("@uid", (object?)userId ?? DBNull.Value);
        cmd.Parameters.AddWithValue("@title", title);
        return Convert.ToInt32(await cmd.ExecuteScalarAsync());
    }

    public async Task DeleteSessionAsync(int sessionId)
    {
        await using var conn = await OpenConnectionAsync();
        await using var cmd = new MySqlCommand("DELETE FROM ai_chat_sessions WHERE id = @sid;", conn);
        cmd.Parameters.AddWithValue("@sid", sessionId);
        await cmd.ExecuteNonQueryAsync();
    }

    public async Task<string> AskQuestionAsync(int sessionId, string userQuestion)
    {
        await using var conn = await OpenConnectionAsync();

        int existingCount;
        await using (var cntCmd = new MySqlCommand(
            "SELECT COUNT(*) FROM ai_chat_messages WHERE session_id = @sid;", conn))
        {
            cntCmd.Parameters.AddWithValue("@sid", sessionId);
            existingCount = Convert.ToInt32(await cntCmd.ExecuteScalarAsync());
        }

        await SaveMessageAsync(conn, sessionId, AiMessageSender.User, userQuestion);

        if (existingCount == 0)
        {
            var autoTitle = userQuestion.Length > 44 ? userQuestion[..44] + "..." : userQuestion;
            await using var titleCmd = new MySqlCommand(
                "UPDATE ai_chat_sessions SET title = @title WHERE id = @sid;", conn);
            titleCmd.Parameters.AddWithValue("@title", autoTitle);
            titleCmd.Parameters.AddWithValue("@sid", sessionId);
            await titleCmd.ExecuteNonQueryAsync();
        }

        string reply;
        if (IsGroqConfigured)
        {
            reply = await CallGroqWithReadOnlyDbToolAsync(conn, sessionId)
                    ?? await BuildSmartLocalAnswerAsync(userQuestion);
        }
        else
        {
            reply = await BuildSmartLocalAnswerAsync(userQuestion);
        }

        await SaveMessageAsync(conn, sessionId, AiMessageSender.Assistant, reply);

        await using var upd = new MySqlCommand(
            "UPDATE ai_chat_sessions SET updated_at = NOW() WHERE id = @sid;", conn);
        upd.Parameters.AddWithValue("@sid", sessionId);
        await upd.ExecuteNonQueryAsync();

        return reply;
    }

    // =========================================================================
    // GROQ API (qwen/qwen3-32b) + STRICT READ-ONLY MYSQL QUERY TOOL
    // =========================================================================
    private async Task<string?> CallGroqWithReadOnlyDbToolAsync(MySqlConnection conn, int sessionId)
    {
        try
        {
            var dash = await storeRepository.GetDashboardAsync();
            var report = await storeRepository.GetRevenueReportAsync();

            var systemPrompt = new StringBuilder();
            systemPrompt.AppendLine("You are Storezen AI, an enterprise retail & inventory analyst for a Bangladesh mobile accessories store (currency: BDT).");
            systemPrompt.AppendLine("RULES:");
            systemPrompt.AppendLine("1. You have READ-ONLY access to the Storezen MySQL database via the `query_store_db` tool.");
            systemPrompt.AppendLine("2. You MUST NEVER delete, update, insert, or modify any database record. If a user asks to delete/edit/remove data, politely refuse and explain you only have read-only view access.");
            systemPrompt.AppendLine("3. Whenever the user asks about product availability, stock counts, prices, customers, invoices, suppliers, purchases, batches, returns, or payments, call `query_store_db` with a clean MySQL SELECT query (LIMIT 25) to get exact live facts.");
            systemPrompt.AppendLine("4. Never query `password_hash`. Format answers cleanly with **bold** numbers and bullet points.");
            systemPrompt.AppendLine();
            systemPrompt.AppendLine("DATABASE SCHEMA (storezen):");
            systemPrompt.AppendLine("- categories(id, name, description)");
            systemPrompt.AppendLine("- products(id, category_id, sku, name, brand, cost_price, selling_price, stock_quantity, reorder_level, is_active)");
            systemPrompt.AppendLine("- suppliers(id, name, contact_person, phone, email, address, is_active)");
            systemPrompt.AppendLine("- purchases(id, purchase_number, supplier_id, purchase_date, total_amount, status, notes)");
            systemPrompt.AppendLine("- purchase_items(id, purchase_id, product_id, quantity, unit_cost, line_total, expiry_date)");
            systemPrompt.AppendLine("- stock_batches(id, product_id, purchase_id, batch_number, quantity_received, quantity_remaining, expiry_date)");
            systemPrompt.AppendLine("- customers(id, full_name, phone, email, address)");
            systemPrompt.AppendLine("- sales(id, invoice_number, customer_id, sale_date, subtotal, discount_amount, total_amount, currency, payment_method, payment_channel, payment_status, status)");
            systemPrompt.AppendLine("- sale_items(id, sale_id, product_id, quantity, unit_price, cost_price, line_total)");
            systemPrompt.AppendLine("- payment_transactions(id, sale_id, gateway, payment_channel, currency, amount, merchant_tran_id, gateway_tran_id, status, paid_at)");
            systemPrompt.AppendLine("- returns(id, sale_id, product_id, quantity, reason, refund_amount, restock_item, status, return_date)");
            systemPrompt.AppendLine("- stock_alerts(id, product_id, alert_type, message, is_resolved, created_at)");
            systemPrompt.AppendLine();
            systemPrompt.AppendLine($"LIVE SUMMARY: Net Revenue BDT {report.NetRevenue:N0} (Today BDT {dash.TodayRevenue:N0}) | Gross Profit BDT {report.GrossProfit:N0} ({report.ProfitMarginPercent:0.0}%) | Active SKUs: {dash.TotalProducts} | Low Stock: {dash.LowStockCount} | Open Alerts: {dash.OpenAlertsCount}");

            var messages = new List<object> { new { role = "system", content = systemPrompt.ToString() } };

            await using (var histCmd = new MySqlCommand(@"
                SELECT sender, message FROM (
                    SELECT sender, message, created_at FROM ai_chat_messages
                    WHERE session_id = @sid
                    ORDER BY created_at DESC LIMIT 10
                ) sub ORDER BY created_at ASC;", conn))
            {
                histCmd.Parameters.AddWithValue("@sid", sessionId);
                await using var reader = await histCmd.ExecuteReaderAsync();
                while (await reader.ReadAsync())
                {
                    var role = reader.GetString("sender") == "User" ? "user" : "assistant";
                    messages.Add(new { role, content = reader.GetString("message") });
                }
            }

            var tools = new object[]
            {
                new
                {
                    type = "function",
                    function = new
                    {
                        name = "query_store_db",
                        description = "Execute a READ-ONLY MySQL SELECT query on the live storezen database to check product availability, prices, sales, customers, batches, returns, payments, or alerts.",
                        parameters = new
                        {
                            type = "object",
                            properties = new
                            {
                                sql = new
                                {
                                    type = "string",
                                    description = "A single valid MySQL SELECT statement (no semicolons, no write operations, max 25 rows)."
                                }
                            },
                            required = new[] { "sql" }
                        }
                    }
                }
            };

            var client = httpClientFactory.CreateClient();
            client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", GroqApiKey);

            // Allow up to 2 tool-call rounds so Qwen can inspect the DB and then write a clean final answer
            for (int round = 0; round < 3; round++)
            {
                var payload = new
                {
                    model = GroqModel,
                    messages,
                    tools,
                    tool_choice = round < 2 ? "auto" : "none",
                    temperature = 0.25,
                    max_tokens = 700
                };

                var response = await client.PostAsync(
                    "https://api.groq.com/openai/v1/chat/completions",
                    new StringContent(JsonSerializer.Serialize(payload), Encoding.UTF8, "application/json"));

                if (!response.IsSuccessStatusCode) return null;

                var json = await response.Content.ReadAsStringAsync();
                using var doc = JsonDocument.Parse(json);
                var msgEl = doc.RootElement.GetProperty("choices")[0].GetProperty("message");

                // Check if Qwen requested a read-only DB query
                if (msgEl.TryGetProperty("tool_calls", out var toolCalls) &&
                    toolCalls.ValueKind == JsonValueKind.Array &&
                    toolCalls.GetArrayLength() > 0)
                {
                    var rawAssistantMsg = JsonSerializer.Deserialize<JsonElement>(msgEl.GetRawText());
                    messages.Add(rawAssistantMsg);

                    foreach (var tc in toolCalls.EnumerateArray())
                    {
                        var callId = tc.GetProperty("id").GetString() ?? "call_1";
                        var argsJson = tc.GetProperty("function").GetProperty("arguments").GetString() ?? "{}";
                        string sql = string.Empty;
                        try
                        {
                            using var argsDoc = JsonDocument.Parse(argsJson);
                            sql = argsDoc.RootElement.TryGetProperty("sql", out var sqlEl) ? sqlEl.GetString() ?? "" : "";
                        }
                        catch { }

                        var queryResultJson = await ExecuteReadOnlyQueryAsync(conn, sql);
                        messages.Add(new
                        {
                            role = "tool",
                            tool_call_id = callId,
                            content = queryResultJson
                        });
                    }
                    continue;
                }

                var raw = msgEl.TryGetProperty("content", out var contentEl) ? contentEl.GetString() : null;
                if (string.IsNullOrWhiteSpace(raw)) return null;

                var cleaned = Regex.Replace(raw, "<think>[\\s\\S]*?</think>", string.Empty, RegexOptions.IgnoreCase).Trim();
                return string.IsNullOrWhiteSpace(cleaned) ? raw.Trim() : cleaned;
            }

            return null;
        }
        catch
        {
            return null;
        }
    }

    private static async Task<string> ExecuteReadOnlyQueryAsync(MySqlConnection conn, string sql)
    {
        var trimmed = (sql ?? string.Empty).Trim().TrimEnd(';').Trim();
        if (string.IsNullOrWhiteSpace(trimmed))
            return JsonSerializer.Serialize(new { error = "Empty SQL query." });

        // Strict read-only guard: only single SELECT queries allowed, no writes, no password_hash
        if (!trimmed.StartsWith("SELECT", StringComparison.OrdinalIgnoreCase) ||
            trimmed.Contains(';') ||
            ForbiddenSqlRegex.IsMatch(trimmed))
        {
            return JsonSerializer.Serialize(new { error = "Blocked: only read-only SELECT queries are permitted." });
        }

        try
        {
            // Enforce row cap
            var safeSql = Regex.IsMatch(trimmed, @"\bLIMIT\b", RegexOptions.IgnoreCase)
                ? trimmed
                : $"{trimmed} LIMIT 25";

            await using var cmd = new MySqlCommand(safeSql, conn);
            cmd.CommandTimeout = 5;
            await using var reader = await cmd.ExecuteReaderAsync();

            var rows = new List<Dictionary<string, object?>>();
            int count = 0;
            while (await reader.ReadAsync() && count < 25)
            {
                var row = new Dictionary<string, object?>();
                for (int i = 0; i < reader.FieldCount; i++)
                {
                    var colName = reader.GetName(i);
                    if (colName.Equals("password_hash", StringComparison.OrdinalIgnoreCase)) continue;
                    row[colName] = reader.IsDBNull(i) ? null : reader.GetValue(i);
                }
                rows.Add(row);
                count++;
            }

            return JsonSerializer.Serialize(new { rowCount = rows.Count, rows });
        }
        catch (Exception ex)
        {
            return JsonSerializer.Serialize(new { error = ex.Message });
        }
    }

    // =========================================================================
    // SMART LIVE-MYSQL RETAIL ANALYST (Fallback if Groq is unreachable)
    // =========================================================================
    private async Task<string> BuildSmartLocalAnswerAsync(string question)
    {
        var q = question.ToLowerInvariant();
        if (q.Contains("delete") || q.Contains("remove") || q.Contains("drop") || q.Contains("update"))
            return "I have **read-only access** to the Storezen database. I can search and view stock, sales, and reports, but I cannot delete or modify records.";

        var summary = await storeRepository.GetDashboardAsync();
        return $"**Storezen Live Snapshot:**\n" +
               $"- **Net Revenue:** BDT {summary.TotalNetRevenue:N0} (Today: BDT {summary.TodayRevenue:N0})\n" +
               $"- **Gross Profit:** BDT {summary.TotalGrossProfit:N0} ({summary.ProfitMarginPercent:0.0}% margin)\n" +
               $"- **Inventory:** {summary.TotalProducts} active SKUs ({summary.LowStockCount} low stock, {summary.OpenAlertsCount} open alerts)";
    }

    private static async Task SaveMessageAsync(MySqlConnection conn, int sessionId, AiMessageSender sender, string message)
    {
        await using var cmd = new MySqlCommand(@"
            INSERT INTO ai_chat_messages (session_id, sender, message)
            VALUES (@sid, @sender, @msg);", conn);
        cmd.Parameters.AddWithValue("@sid", sessionId);
        cmd.Parameters.AddWithValue("@sender", sender.ToString());
        cmd.Parameters.AddWithValue("@msg", message);
        await cmd.ExecuteNonQueryAsync();
    }

    public async Task AcknowledgeInsightAsync(int insightId)
    {
        await using var conn = await OpenConnectionAsync();
        await using var cmd = new MySqlCommand(
            "UPDATE ai_insights SET is_acknowledged = TRUE WHERE id = @id;", conn);
        cmd.Parameters.AddWithValue("@id", insightId);
        await cmd.ExecuteNonQueryAsync();
    }

    public async Task GenerateFreshInsightsAsync()
    {
        var suggestions = await storeRepository.GetRestockSuggestionsAsync();
        if (suggestions.Count == 0) return;

        await using var conn = await OpenConnectionAsync();
        var top = suggestions[0];
        var summary = $"AI Restock Alert: {top.ProductName} ({top.Sku}) has only {top.CurrentStock} units left. Recommend ordering {top.RecommendedOrderQty} units (~BDT {top.EstimatedRestockCost:N0}).";

        await using var cmd = new MySqlCommand(@"
            INSERT INTO ai_insights (insight_type, product_id, summary)
            VALUES ('RestockAdvice', @pid, @summary);", conn);
        cmd.Parameters.AddWithValue("@pid", top.ProductId);
        cmd.Parameters.AddWithValue("@summary", summary);
        await cmd.ExecuteNonQueryAsync();
    }
}
