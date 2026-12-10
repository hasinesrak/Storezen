namespace Storezen.Data;

public sealed class DatabaseHealthService(IDbConnectionFactory connectionFactory) : IDatabaseHealthService
{
    public async Task<DatabaseStatus> CheckConnectionAsync(CancellationToken cancellationToken = default)
    {
        try
        {
            await using var connection = connectionFactory.CreateConnection();
            await connection.OpenAsync(cancellationToken);

            await using var versionCmd = connection.CreateCommand();
            versionCmd.CommandText = "SELECT VERSION();";
            var version = (await versionCmd.ExecuteScalarAsync(cancellationToken))?.ToString();

            await using var countCmd = connection.CreateCommand();
            countCmd.CommandText =
                "SELECT COUNT(*) FROM information_schema.tables WHERE table_schema = DATABASE();";
            var tableCount = Convert.ToInt32(await countCmd.ExecuteScalarAsync(cancellationToken));

            return new DatabaseStatus(
                IsConnected: true,
                Host: connectionFactory.Host,
                Port: connectionFactory.Port,
                DatabaseName: connectionFactory.DatabaseName,
                ServerVersion: version,
                TableCount: tableCount,
                ErrorMessage: null
            );
        }
        catch (Exception ex)
        {
            return new DatabaseStatus(
                IsConnected: false,
                Host: connectionFactory.Host,
                Port: connectionFactory.Port,
                DatabaseName: connectionFactory.DatabaseName,
                ServerVersion: null,
                TableCount: 0,
                ErrorMessage: ex.Message
            );
        }
    }
}
