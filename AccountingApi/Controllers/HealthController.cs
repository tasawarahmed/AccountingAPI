using AccountingApi.Data;
using Dapper;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace AccountingApi.Controllers;

public record HealthResponse(string Status, bool DatabaseReachable, int MigrationsApplied, DateTime? LastMigrationAppliedAt);

[ApiController]
[Route("api/health")]
[AllowAnonymous]
public class HealthController : ControllerBase
{
    private readonly IDbConnectionFactory _db;
    private readonly ILogger<HealthController> _logger;

    public HealthController(IDbConnectionFactory db, ILogger<HealthController> logger)
    {
        _db = db;
        _logger = logger;
    }

    [HttpGet]
    public async Task<ActionResult<HealthResponse>> Get(CancellationToken ct)
    {
        try
        {
            using var conn = await _db.OpenConnectionAsync(ct);
            var count = await conn.QuerySingleAsync<int>("SELECT COUNT(1) FROM SchemaMigrations");
            var lastAppliedAt = await conn.QuerySingleOrDefaultAsync<DateTime?>("SELECT MAX(AppliedAt) FROM SchemaMigrations");

            return Ok(new HealthResponse("Healthy", true, count, lastAppliedAt));
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Health check failed to reach the database.");
            return StatusCode(StatusCodes.Status503ServiceUnavailable,
                new HealthResponse("Unhealthy", false, 0, null));
        }
    }
}
