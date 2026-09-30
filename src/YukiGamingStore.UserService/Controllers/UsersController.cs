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

    [HttpPost("reset-password")]
    public async Task<ActionResult<UserOperationResult>> ResetPassword(
        [FromBody] ResetPasswordRequest request,
        CancellationToken cancellationToken) =>
        Ok(await userService.ResetPasswordAsync(request, cancellationToken));
}
