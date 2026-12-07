using System.Data.Common;
using Microsoft.EntityFrameworkCore.Diagnostics;

namespace Damebooru.Data;

public sealed class SqlitePragmaConnectionInterceptor : DbConnectionInterceptor
{
    private const string PragmasSql = "PRAGMA synchronous = NORMAL;";

    public override void ConnectionOpened(DbConnection connection, ConnectionEndEventData eventData)
    {
        using var command = connection.CreateCommand();
        command.CommandText = PragmasSql;
        command.ExecuteNonQuery();
    }

    public override async Task ConnectionOpenedAsync(
        DbConnection connection,
        ConnectionEndEventData eventData,
        CancellationToken cancellationToken = default)
    {
        await using var command = connection.CreateCommand();
        command.CommandText = PragmasSql;
        await command.ExecuteNonQueryAsync(cancellationToken);
    }
}
