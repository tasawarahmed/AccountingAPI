using AccountingApi.Dtos;
using AccountingApi.Security;
using AccountingApi.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace AccountingApi.Controllers;

[ApiController]
[Route("api")]
[Authorize]
public class FiscalPeriodsController : ControllerBase
{
    private readonly IPeriodService _periodService;
    private readonly ICurrentUser _currentUser;

    public FiscalPeriodsController(IPeriodService periodService, ICurrentUser currentUser)
    {
        _periodService = periodService;
        _currentUser = currentUser;
    }

    [HttpGet("fiscal-years")]
    public async Task<ActionResult<IReadOnlyList<FiscalYearResponse>>> ListFiscalYears(CancellationToken ct)
        => Ok(await _periodService.ListFiscalYearsAsync(ct));

    [HttpPost("fiscal-years")]
    [Authorize(Policy = "Permission:PERIOD_MANAGE")]
    public async Task<ActionResult<FiscalYearResponse>> CreateFiscalYear(FiscalYearCreateRequest request, CancellationToken ct)
        => Ok(await _periodService.CreateFiscalYearAsync(request, ct));

    [HttpGet("periods")]
    public async Task<ActionResult<IReadOnlyList<PeriodResponse>>> ListPeriods([FromQuery] int? fiscalYearId, CancellationToken ct)
        => Ok(await _periodService.ListPeriodsAsync(fiscalYearId, ct));

    [HttpPost("periods")]
    [Authorize(Policy = "Permission:PERIOD_MANAGE")]
    public async Task<ActionResult<PeriodResponse>> CreatePeriod(PeriodCreateRequest request, CancellationToken ct)
        => Ok(await _periodService.CreatePeriodAsync(request, ct));

    [HttpPost("periods/{periodId:int}/close")]
    [Authorize(Policy = "Permission:PERIOD_CLOSE")]
    public async Task<ActionResult<PeriodResponse>> ClosePeriod(int periodId, CancellationToken ct)
        => Ok(await _periodService.ClosePeriodAsync(periodId, _currentUser.UserId, ct));
}
