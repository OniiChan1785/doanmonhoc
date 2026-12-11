using Microsoft.AspNetCore.Mvc;
using YukiGamingStore.UserService.DTOs;
using YukiGamingStore.UserService.Services;

namespace YukiGamingStore.UserService.Controllers;

[ApiController]
[Route("api/users")]
public sealed class UsersController(IUserService userService) : ControllerBase
{
    [HttpPost("login")]
    public async Task<ActionResult<UserOperationResult>> Login(
        [FromBody] LoginRequest request,
        CancellationToken cancellationToken) =>
        Ok(await userService.LoginAsync(request, cancellationToken));

    [HttpPost("register")]
    public async Task<ActionResult<UserOperationResult>> Register(
        [FromBody] RegisterRequest request,
        CancellationToken cancellationToken) =>
        Ok(await userService.RegisterAsync(request, cancellationToken));

    [HttpGet("{userId:long}")]
    public async Task<ActionResult<UserDto>> GetById(long userId, CancellationToken cancellationToken)
    {
        var user = await userService.GetByIdAsync(userId, cancellationToken);
        return user is null ? NotFound() : Ok(user);
    }

    [HttpPut("{userId:long}/profile")]
    public async Task<ActionResult<UserOperationResult>> UpdateProfile(
        long userId,
        [FromBody] UpdateProfileRequest request,
        CancellationToken cancellationToken) =>
        Ok(await userService.UpdateProfileAsync(userId, request, cancellationToken));

    [HttpPut("{userId:long}/password")]
    public async Task<ActionResult<UserOperationResult>> ChangePassword(
        long userId,
        [FromBody] ChangePasswordRequest request,
        CancellationToken cancellationToken) =>
        Ok(await userService.ChangePasswordAsync(userId, request, cancellationToken));

    [HttpPost("forgot-password")]
    public async Task<ActionResult<UserOperationResult>> ForgotPassword(
        [FromBody] ForgotPasswordRequest request,
        CancellationToken cancellationToken) =>
        Ok(await userService.ForgotPasswordAsync(request, cancellationToken));

    // ---------- Dùng nội bộ bởi WebMvc (Database per Service: WebMvc không còn đọc bảng tài khoản) ----------

    [HttpGet("{userId:long}/session")]
    public async Task<ActionResult<UserSessionDto>> GetSession(long userId, CancellationToken cancellationToken)
    {
        var session = await userService.GetSessionAsync(userId, cancellationToken);
        return session is null ? NotFound() : Ok(session);
    }

    [HttpGet("email-exists")]
    public async Task<ActionResult<bool>> EmailExists(string? email, long? exceptUserId, CancellationToken cancellationToken) =>
        Ok(await userService.EmailExistsAsync(email, exceptUserId, cancellationToken));

    [HttpPost("social-login")]
    public async Task<ActionResult<UserOperationResult>> SocialLogin(
        [FromBody] SocialLoginRequest request,
        CancellationToken cancellationToken) =>
        Ok(await userService.SocialLoginAsync(request, cancellationToken));

    [HttpGet]
    public async Task<ActionResult<IReadOnlyList<UserDto>>> List(string? q, int take = 1000, CancellationToken cancellationToken = default) =>
        Ok(await userService.ListAsync(q, take, cancellationToken));

    [HttpPost("batch")]
    public async Task<ActionResult<IReadOnlyList<UserDto>>> GetMany(
        [FromBody] UserIdsRequest request,
        CancellationToken cancellationToken) =>
        Ok(await userService.GetManyAsync(request.Ids, cancellationToken));

    [HttpGet("customers/count")]
    public async Task<ActionResult<int>> CountCustomers(DateTime? from, DateTime? to, CancellationToken cancellationToken) =>
        Ok(await userService.CountCustomersAsync(from, to, cancellationToken));

    [HttpPost("admin")]
    public async Task<ActionResult<UserOperationResult>> AdminCreate(
        [FromBody] AdminCreateUserRequest request,
        CancellationToken cancellationToken) =>
        Ok(await userService.AdminCreateAsync(request, cancellationToken));

    [HttpPut("{userId:long}/admin")]
    public async Task<ActionResult<UserOperationResult>> AdminUpdate(
        long userId,
        [FromBody] AdminUpdateUserRequest request,
        CancellationToken cancellationToken) =>
        Ok(await userService.AdminUpdateAsync(userId, request, cancellationToken));

    [HttpPost("{userId:long}/toggle")]
    public async Task<ActionResult<UserOperationResult>> ToggleActive(long userId, CancellationToken cancellationToken) =>
        Ok(await userService.ToggleActiveAsync(userId, cancellationToken));

    [HttpPost("{userId:long}/delete")]
    public async Task<ActionResult<UserOperationResult>> Delete(long userId, CancellationToken cancellationToken) =>
        Ok(await userService.DeleteAsync(userId, cancellationToken));

    [HttpPost("reset-password")]
    public async Task<ActionResult<UserOperationResult>> ResetPassword(
        [FromBody] ResetPasswordRequest request,
        CancellationToken cancellationToken) =>
        Ok(await userService.ResetPasswordAsync(request, cancellationToken));
}
