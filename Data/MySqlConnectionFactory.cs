using System.Data.Common;
using MySqlConnector;

namespace Storezen.Data;

public sealed class MySqlConnectionFactory : IDbConnectionFactory
{
    private readonly string _connectionString;

    public string Host { get; }
    public uint Port { get; }
    public string DatabaseName { get; }

    public MySqlConnectionFactory(IConfiguration configuration)
    {
        var configuredString = configuration.GetConnectionString("DefaultConnection");

        Host = Environment.GetEnvironmentVariable("DB_HOST") ?? "127.0.0.1";
        Port = uint.TryParse(Environment.GetEnvironmentVariable("DB_PORT"), out var port) ? port : 3307;
        DatabaseName = Environment.GetEnvironmentVariable("DB_DATABASE") ?? "storezen";
        var username = Environment.GetEnvironmentVariable("DB_USERNAME") ?? "root";
        var password = Environment.GetEnvironmentVariable("DB_PASSWORD") ?? string.Empty;

        if (!string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable("DB_HOST")) ||
            string.IsNullOrWhiteSpace(configuredString))
        {
            var builder = new MySqlConnectionStringBuilder
            {
                Server = Host,
                Port = Port,
                Database = DatabaseName,
                UserID = username,
                Password = password,
                ConnectionTimeout = 5
            };
            _connectionString = builder.ConnectionString;
        }
        else
        {
            var builder = new MySqlConnectionStringBuilder(configuredString);
            Host = builder.Server;
            Port = builder.Port;
            DatabaseName = builder.Database;
            _connectionString = builder.ConnectionString;
        }
    }

    public DbConnection CreateConnection() => new MySqlConnection(_connectionString);
}
