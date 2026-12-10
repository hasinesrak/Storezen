using System.Data.Common;

namespace Storezen.Data;

public interface IDbConnectionFactory
{
    string Host { get; }
    uint Port { get; }
    string DatabaseName { get; }
    DbConnection CreateConnection();
}
