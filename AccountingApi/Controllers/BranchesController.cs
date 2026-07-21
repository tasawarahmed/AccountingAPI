using AccountingApi.Dtos;
using AccountingApi.Security;
using AccountingApi.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace AccountingApi.Controllers;

[ApiController]
[Route("api/branches")]
[Authorize]
public class BranchesController : ControllerBase
{
    private readonly IBranchService _branchService;
    public BranchesController(IBranchService branchService) => _branchService = branchService;

    [HttpGet]
    public async Task<ActionResult<IReadOnlyList<BranchResponse>>> List(CancellationToken ct)
        => Ok(await _branchService.ListAsync(ct));

    [HttpGet("{branchId:int}")]
    public async Task<ActionResult<BranchResponse>> Get(int branchId, CancellationToken ct)
        => Ok(await _branchService.GetAsync(branchId, ct));

    [HttpPost]
    [Authorize(Policy = "Permission:BRANCH_MANAGE")]
    public async Task<ActionResult<BranchResponse>> Create(BranchCreateRequest request, CancellationToken ct)
    {
        var created = await _branchService.CreateAsync(request, ct);
        return CreatedAtAction(nameof(Get), new { branchId = created.BranchId }, created);
    }

    [HttpPut("{branchId:int}")]
    [Authorize(Policy = "Permission:BRANCH_MANAGE")]
    public async Task<ActionResult<BranchResponse>> Update(int branchId, BranchUpdateRequest request, CancellationToken ct)
        => Ok(await _branchService.UpdateAsync(branchId, request, ct));
}
