using System.Data;
using MySqlConnector;

namespace Storezen.Data;

/// <summary>
/// Small ADO.NET helpers that remove repeated connection / command / reader boilerplate.
/// Parameters are passed as (name, value) pairs; null values are sent as DBNull.
/// </summary>
public static class DbExtensions
{
    public static async Task<MySqlConnection> OpenAsync(this IDbConnectionFactory factory)
    {
        var conn = (MySqlConnection)factory.CreateConnection();
        await conn.OpenAsync();
        return conn;
    }

    public static MySqlCommand Command(
        this MySqlConnection conn, string sql, MySqlTransaction? tx, params (string Name, object? Value)[] args)
    {
        var cmd = new MySqlCommand(sql, conn, tx);
        foreach (var (name, value) in args)
            cmd.Parameters.AddWithValue(name, value ?? DBNull.Value);
        return cmd;
    }

    public static Task<int> ExecuteAsync(this MySqlConnection conn, string sql, params (string, object?)[] args) =>
        conn.ExecuteAsync(sql, null, args);

    public static async Task<int> ExecuteAsync(
        this MySqlConnection conn, string sql, MySqlTransaction? tx, params (string, object?)[] args)
    {
        await using var cmd = conn.Command(sql, tx, args);
        return await cmd.ExecuteNonQueryAsync();
    }

    public static Task<object?> ScalarAsync(this MySqlConnection conn, string sql, params (string, object?)[] args) =>
        conn.ScalarAsync(sql, null, args);

    public static async Task<object?> ScalarAsync(
        this MySqlConnection conn, string sql, MySqlTransaction? tx, params (string, object?)[] args)
    {
        await using var cmd = conn.Command(sql, tx, args);
        return await cmd.ExecuteScalarAsync();
    }

    public static Task<List<T>> QueryAsync<T>(
        this MySqlConnection conn, string sql, Func<MySqlDataReader, T> map, params (string, object?)[] args) =>
        conn.QueryAsync(sql, map, null, args);

    public static async Task<List<T>> QueryAsync<T>(
        this MySqlConnection conn, string sql, Func<MySqlDataReader, T> map,
        MySqlTransaction? tx, params (string, object?)[] args)
    {
        await using var cmd = conn.Command(sql, tx, args);
        await using var reader = await cmd.ExecuteReaderAsync();
        var list = new List<T>();
        while (await reader.ReadAsync())
            list.Add(map(reader));
        return list;
    }

    public static async Task<T?> QuerySingleAsync<T>(
        this MySqlConnection conn, string sql, Func<MySqlDataReader, T> map, params (string, object?)[] args)
        where T : class
    {
        await using var cmd = conn.Command(sql, null, args);
        await using var reader = await cmd.ExecuteReaderAsync();
        return await reader.ReadAsync() ? map(reader) : null;
    }

    // Nullable column readers
    public static string? GetStringOrNull(this MySqlDataReader r, string col) =>
        r.IsDBNull(col) ? null : r.GetString(col);

    public static int? GetInt32OrNull(this MySqlDataReader r, string col) =>
        r.IsDBNull(col) ? null : r.GetInt32(col);

    public static DateTime? GetDateTimeOrNull(this MySqlDataReader r, string col) =>
        r.IsDBNull(col) ? null : r.GetDateTime(col);

    public static DateOnly? GetDateOnlyOrNull(this MySqlDataReader r, string col) =>
        r.IsDBNull(col) ? null : DateOnly.FromDateTime(r.GetDateTime(col));

    public static TEnum GetEnum<TEnum>(this MySqlDataReader r, string col) where TEnum : struct, Enum =>
        Enum.Parse<TEnum>(r.GetString(col));
}
