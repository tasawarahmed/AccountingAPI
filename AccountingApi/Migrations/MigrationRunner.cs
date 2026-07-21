using System.Reflection;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using Microsoft.Data.SqlClient;

namespace AccountingApi.Migrations;

public record MigrationScript(string Name, string Content);

/// <summary>
/// Runs on startup. Checks whether the target database exists; if not, runs
/// the first script (script0000 -- which contains CREATE DATABASE) against
/// 'master'. Then checks the SchemaMigrations table inside the target
/// database and applies any scripts not yet recorded there, in numeric
/// filename order (script0001, script0002, ...).
///
/// Convention this class depends on: script names sort correctly as plain
/// strings (script0000 &lt; script0001 &lt; ... &lt; script0010), and the very
/// first script in that order is the one that creates the database. Never
/// edit an already-applied script -- add a new one instead, or the checksum
/// recorded in SchemaMigrations will no longer match the file on disk.
///
/// Note on multi-instance deployments: this runner does not take a
/// distributed lock. If you scale the API to multiple instances that all
/// start at once against a brand-new database, they can race to create it.
/// For that topology, run migrations as a separate release step instead of
/// (or in addition to) on API startup.
/// </summary>
public class MigrationRunner
{
    private const string EnsureMigrationsTableSql = @"
IF NOT EXISTS (SELECT 1 FROM sys.tables WHERE name = 'SchemaMigrations')
BEGIN
    CREATE TABLE SchemaMigrations (
        ScriptName  NVARCHAR(50)  NOT NULL PRIMARY KEY,
        AppliedAt   DATETIME2     NOT NULL DEFAULT SYSUTCDATETIME(),
        Checksum    VARBINARY(32) NULL,
        AppliedBy   NVARCHAR(128) NULL
    );
END;";

    private readonly string _connectionString;
    private readonly ILogger<MigrationRunner> _logger;

    public MigrationRunner(IConfiguration configuration, ILogger<MigrationRunner> logger)
    {
        _connectionString = configuration.GetConnectionString("Default")
            ?? throw new InvalidOperationException(
                "ConnectionStrings:Default is not configured; the migration runner cannot proceed. " +
                "See README.md - Configuration & secrets.");
        _logger = logger;
    }

    public async Task RunAsync(CancellationToken ct = default)
    {
        var scripts = LoadEmbeddedScripts();
        if (scripts.Count == 0)
        {
            _logger.LogWarning("No embedded migration scripts were found. Nothing to do.");
            return;
        }

        var builder = new SqlConnectionStringBuilder(_connectionString);
        var databaseName = builder.InitialCatalog;
        if (string.IsNullOrWhiteSpace(databaseName))
            throw new InvalidOperationException("The connection string must specify an Initial Catalog (target database name).");

        builder.InitialCatalog = "master";
        var masterConnectionString = builder.ConnectionString;

        bool databaseExists;
        await using (var masterConn = new SqlConnection(masterConnectionString))
        {
            await masterConn.OpenAsync(ct);
            databaseExists = await DatabaseExistsAsync(masterConn, databaseName, ct);
        }

        HashSet<string> applied;

        if (!databaseExists)
        {
            var baseline = scripts[0];
            _logger.LogInformation(
                "Database '{Database}' was not found. Running baseline script '{Script}' against master to create it.",
                databaseName, baseline.Name);

            await using (var masterConn = new SqlConnection(masterConnectionString))
            {
                await masterConn.OpenAsync(ct);
                await ExecuteBatchesAsync(masterConn, baseline.Content, ct);
            }

            // The database (and its SchemaMigrations table) now exist -- record the baseline.
            await RecordAppliedAsync(baseline, ct);
            applied = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { baseline.Name };
            _logger.LogInformation("Baseline script '{Script}' applied. Database '{Database}' created.", baseline.Name, databaseName);
        }
        else
        {
            applied = await GetAppliedScriptNamesAsync(ct);
        }

        foreach (var script in scripts)
        {
            if (applied.Contains(script.Name))
            {
                _logger.LogDebug("Migration '{Script}' already applied; skipping.", script.Name);
                continue;
            }

            _logger.LogInformation("Applying migration '{Script}'...", script.Name);
            await using (var conn = new SqlConnection(_connectionString))
            {
                await conn.OpenAsync(ct);
                await ExecuteBatchesAsync(conn, script.Content, ct);
            }
            await RecordAppliedAsync(script, ct);
            _logger.LogInformation("Migration '{Script}' applied successfully.", script.Name);
        }
    }

    private static async Task<bool> DatabaseExistsAsync(SqlConnection connection, string databaseName, CancellationToken ct)
    {
        await using var cmd = new SqlCommand("SELECT COUNT(1) FROM sys.databases WHERE name = @name", connection);
        cmd.Parameters.AddWithValue("@name", databaseName);
        var count = (int)(await cmd.ExecuteScalarAsync(ct))!;
        return count > 0;
    }

    private async Task<HashSet<string>> GetAppliedScriptNamesAsync(CancellationToken ct)
    {
        await using var conn = new SqlConnection(_connectionString);
        await conn.OpenAsync(ct);
        await EnsureMigrationsTableAsync(conn, ct);

        var result = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        await using var cmd = new SqlCommand("SELECT ScriptName FROM SchemaMigrations", conn);
        await using var reader = await cmd.ExecuteReaderAsync(ct);
        while (await reader.ReadAsync(ct))
            result.Add(reader.GetString(0));
        return result;
    }

    private async Task RecordAppliedAsync(MigrationScript script, CancellationToken ct)
    {
        await using var conn = new SqlConnection(_connectionString);
        await conn.OpenAsync(ct);
        await EnsureMigrationsTableAsync(conn, ct);

        await using var cmd = new SqlCommand(
            "INSERT INTO SchemaMigrations (ScriptName, Checksum, AppliedBy) VALUES (@name, @checksum, @appliedBy);",
            conn);
        cmd.Parameters.AddWithValue("@name", script.Name);
        cmd.Parameters.AddWithValue("@checksum", ComputeChecksum(script.Content));
        cmd.Parameters.AddWithValue("@appliedBy", Environment.MachineName);
        await cmd.ExecuteNonQueryAsync(ct);
    }

    private static async Task EnsureMigrationsTableAsync(SqlConnection conn, CancellationToken ct)
    {
        await using var cmd = new SqlCommand(EnsureMigrationsTableSql, conn);
        await cmd.ExecuteNonQueryAsync(ct);
    }

    private static byte[] ComputeChecksum(string content) => SHA256.HashData(Encoding.UTF8.GetBytes(content));

    private static async Task ExecuteBatchesAsync(SqlConnection connection, string script, CancellationToken ct)
    {
        // GO is a sqlcmd/SSMS batch separator, not real T-SQL -- SqlCommand
        // can't execute a script that contains it. Split on standalone GO
        // lines (exactly how database/migrations/*.sql are formatted) and
        // run each batch as its own command, in order, on the same connection
        // (so a "USE OtherDb" in an earlier batch still affects later ones).
        var batches = Regex.Split(script, @"^\s*GO\s*$", RegexOptions.Multiline | RegexOptions.IgnoreCase);

        foreach (var rawBatch in batches)
        {
            var batch = rawBatch.Trim();
            if (batch.Length == 0) continue;

            await using var cmd = new SqlCommand(batch, connection) { CommandTimeout = 120 };
            await cmd.ExecuteNonQueryAsync(ct);
        }
    }

    private static List<MigrationScript> LoadEmbeddedScripts()
    {
        var assembly = Assembly.GetExecutingAssembly();
        var scripts = new List<MigrationScript>();

        foreach (var resourceName in assembly.GetManifestResourceNames())
        {
            if (!resourceName.EndsWith(".sql", StringComparison.OrdinalIgnoreCase)) continue;

            using var stream = assembly.GetManifestResourceStream(resourceName)!;
            using var reader = new StreamReader(stream);
            var content = reader.ReadToEnd();

            // e.g. "AccountingApi.Migrations.Scripts.script0000.sql" -> "script0000"
            var parts = resourceName.Split('.');
            var name = parts.Length >= 2 ? parts[^2] : resourceName;

            scripts.Add(new MigrationScript(name, content));
        }

        return scripts.OrderBy(s => s.Name, StringComparer.OrdinalIgnoreCase).ToList();
    }
}
