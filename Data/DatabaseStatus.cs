namespace Storezen.Data;

public sealed record DatabaseStatus(
    bool IsConnected,
    string Host,
    uint Port,
    string DatabaseName,
    string? ServerVersion,
    int TableCount,
    string? ErrorMessage
);
