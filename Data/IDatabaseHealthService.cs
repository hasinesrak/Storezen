namespace Storezen.Data;

public interface IDatabaseHealthService
{
    Task<DatabaseStatus> CheckConnectionAsync(CancellationToken cancellationToken = default);
}
