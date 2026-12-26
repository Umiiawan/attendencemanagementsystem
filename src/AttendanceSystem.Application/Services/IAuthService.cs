using AttendanceSystem.Application.Common;
using AttendanceSystem.Application.DTOs.Auth;

namespace AttendanceSystem.Application.Services;

public interface IAuthService
{
    Task<Result<LoginResponse>> LoginAsync(LoginRequest request, CancellationToken cancellationToken);
    Task<Result<UserDto>> GetCurrentUserAsync(CancellationToken cancellationToken);
    Task<Result> LogoutAsync(CancellationToken cancellationToken);
    Task<Result> ChangePasswordAsync(ChangePasswordRequest request, CancellationToken cancellationToken);
}
