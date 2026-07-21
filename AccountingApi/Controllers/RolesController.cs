using AccountingApi.Dtos;
using AccountingApi.Security;
using AccountingApi.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace AccountingApi.Controllers;

[ApiController]
[Route("api/roles")]
[Authorize(Policy = "Permission:ROLE_MANAGE")]
public class RolesController : ControllerBase
{
    private readonly IRoleService _roleService;
    public RolesController(IRoleService roleService) => _roleService = roleService;

    [HttpGet("permissions")]
    public async Task<ActionResult<IReadOnlyList<PermissionResponse>>> ListPermissions(CancellationToken ct)
        => Ok(await _roleService.ListPermissionsAsync(ct));

    [HttpGet]
    public async Task<ActionResult<IReadOnlyList<RoleResponse>>> List(CancellationToken ct)
        => Ok(await _roleService.ListRolesAsync(ct));

    [HttpGet("{roleId:int}")]
    public async Task<ActionResult<RoleResponse>> Get(int roleId, CancellationToken ct)
        => Ok(await _roleService.GetRoleAsync(roleId, ct));

    [HttpPost]
    public async Task<ActionResult<RoleResponse>> Create(RoleCreateRequest request, CancellationToken ct)
    {
        var created = await _roleService.CreateRoleAsync(request, ct);
        return CreatedAtAction(nameof(Get), new { roleId = created.RoleId }, created);
    }

    [HttpPut("{roleId:int}")]
    public async Task<ActionResult<RoleResponse>> Update(int roleId, RoleUpdateRequest request, CancellationToken ct)
        => Ok(await _roleService.UpdateRoleAsync(roleId, request, ct));

    [HttpPut("{roleId:int}/permissions")]
    public async Task<ActionResult<RoleResponse>> SetPermissions(int roleId, SetRolePermissionsRequest request, CancellationToken ct)
        => Ok(await _roleService.SetRolePermissionsAsync(roleId, request, ct));
}
