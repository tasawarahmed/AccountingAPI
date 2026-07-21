using System.Data;
using Microsoft.Data.SqlClient;

namespace AccountingApi.Data;

public interface IDbConnectionFactory
{
    /// <summary>Opens a new connection to the application database (AccountingDB).</summary>
    Task<IDbConnection> OpenConnectionAsync(CancellationToken ct = default);
}

/// <summary>
/// Reads the connection string from configuration only -- never from a
/// constant, never from a checked-in file. In practice this resolves from
/// (in order of what ASP.NET Core's configuration system layers already
/// handle): environment variable ConnectionStrings__Default, .NET User
/// Secrets during local development, or appsettings.{Environment}.json if
/// you choose to supply one yourself (git-ignored -- see .gitignore).
/// </summary>
public class SqlDbConnectionFactory : IDbConnectionFactory
{
    private readonly string _connectionString;

    public SqlDbConnectionFactory(IConfiguration configuration)
    {
        _connectionString = configuration.GetConnectionString("Default")
            ?? throw new InvalidOperationException(
                "No connection string configured under ConnectionStrings:Default. " +
                "Set it via the ConnectionStrings__Default environment variable, " +
                "via 'dotnet user-secrets', or a git-ignored appsettings.Development.json " +
                "(see appsettings.Development.json.example). The app will not start without it.");
    }

    public async Task<IDbConnection> OpenConnectionAsync(CancellationToken ct = default)
    {
        var connection = new SqlConnection(_connectionString);
        await connection.OpenAsync(ct);
        return connection;
    }
}
