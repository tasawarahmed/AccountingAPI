using AccountingApi.Dtos;
using AccountingApi.Security;
using AccountingApi.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace AccountingApi.Controllers;

[ApiController]
[Route("api/accounts")]
[Authorize]
public class ChartOfAccountsController : ControllerBase
{
    private readonly IAccountService _accountService;
    public ChartOfAccountsController(IAccountService accountService) => _accountService = accountService;

    [HttpGet("types")]
    public async Task<ActionResult<IReadOnlyList<AccountTypeResponse>>> ListTypes(CancellationToken ct)
        => Ok(await _accountService.ListAccountTypesAsync(ct));

    [HttpGet]
    public async Task<ActionResult<IReadOnlyList<AccountResponse>>> List(CancellationToken ct)
        => Ok(await _accountService.ListAsync(ct));

    [HttpGet("{accountId:int}")]
    public async Task<ActionResult<AccountResponse>> Get(int accountId, CancellationToken ct)
        => Ok(await _accountService.GetAsync(accountId, ct));

    [HttpPost]
    [Authorize(Policy = "Permission:COA_MANAGE")]
    public async Task<ActionResult<AccountResponse>> Create(AccountCreateRequest request, CancellationToken ct)
    {
        var created = await _accountService.CreateAsync(request, ct);
        return CreatedAtAction(nameof(Get), new { accountId = created.AccountId }, created);
    }

    [HttpPut("{accountId:int}")]
    [Authorize(Policy = "Permission:COA_MANAGE")]
    public async Task<ActionResult<AccountResponse>> Update(int accountId, AccountUpdateRequest request, CancellationToken ct)
        => Ok(await _accountService.UpdateAsync(accountId, request, ct));
}
