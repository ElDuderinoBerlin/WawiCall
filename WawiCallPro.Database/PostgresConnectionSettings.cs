using System.Data.Common;
using Npgsql;

namespace WawiCallPro.Database;

/// <summary>Reads PostgreSQL settings saved with older versions of the driver.</summary>
public static class PostgresConnectionSettings
{
    public static NpgsqlConnectionStringBuilder CreateBuilder(string connectionString)
    {
        // Npgsql 11 removed these options. Preserve normal driver parsing for all other strings.
        var settings = new DbConnectionStringBuilder { ConnectionString = connectionString };
        var removedLegacyOption = settings.Remove("Multiplexing");
        removedLegacyOption |= settings.Remove("Write Coalescing Buffer Threshold Bytes");
        removedLegacyOption |= settings.Remove("WriteCoalescingBufferThresholdBytes");
        return new NpgsqlConnectionStringBuilder(removedLegacyOption ? settings.ConnectionString : connectionString);
    }
}
