using AccountingApi.Dtos;
using AccountingApi.Security;
using AccountingApi.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace AccountingApi.Controllers;

[ApiController]
[Route("api/users")]
[Authorize]
public class UsersController : ControllerBase
{
    private readonly IUserService _userService;
    private readonly ICurrentUser _currentUser;

    public UsersController(IUserService userService, ICurrentUser currentUser)
    {
        _userService = userService;
        _currentUser = currentUser;
    }

    // ---- Self-service (any authenticated user) ----

    [HttpGet("me")]
    public async Task<ActionResult<UserResponse>> GetMe(CancellationToken ct)
        => Ok(await _userService.GetAsync(_currentUser.UserId, ct));

    [HttpPost("me/change-password")]
    public async Task<IActionResult> ChangeMyPassword(ChangePasswordRequest request, CancellationToken ct)
    {
        await _userService.ChangePasswordAsync(_currentUser.UserId, request, ct);
        return NoContent();
    }

    // ---- Admin (USER_MANAGE) ----

    [HttpGet]
    [Authorize(Policy = "Permission:USER_MANAGE")]
    public async Task<ActionResult<IReadOnlyList<UserResponse>>> List(CancellationToken ct)
        => Ok(await _userService.ListAsync(ct));

    [HttpGet("{userId:int}")]
    [Authorize(Policy = "Permission:USER_MANAGE")]
    public async Task<ActionResult<UserResponse>> Get(int userId, CancellationToken ct)
        => Ok(await _userService.GetAsync(userId, ct));

    [HttpPost]
    [Authorize(Policy = "Permission:USER_MANAGE")]
    public async Task<ActionResult<UserResponse>> Create(UserCreateRequest request, CancellationToken ct)
    {
        var created = await _userService.CreateAsync(request, ct);
        return CreatedAtAction(nameof(Get), new { userId = created.UserId }, created);
    }

    [HttpPut("{userId:int}")]
    [Authorize(Policy = "Permission:USER_MANAGE")]
    public async Task<ActionResult<UserResponse>> Update(int userId, UserUpdateRequest request, CancellationToken ct)
        => Ok(await _userService.UpdateAsync(userId, request, ct));

    [HttpPost("{userId:int}/roles")]
    [Authorize(Policy = "Permission:USER_MANAGE")]
    public async Task<ActionResult<UserResponse>> AssignRole(int userId, AssignRoleRequest request, CancellationToken ct)
        => Ok(await _userService.AssignRoleAsync(userId, request, ct));

    [HttpDelete("{userId:int}/roles/{userRoleId:int}")]
    [Authorize(Policy = "Permission:USER_MANAGE")]
    public async Task<IActionResult> RemoveRole(int userId, int userRoleId, CancellationToken ct)
    {
        await _userService.RemoveRoleAsync(userId, userRoleId, ct);
        return NoContent();
    }
}
