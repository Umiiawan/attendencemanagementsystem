namespace AttendanceSystem.Application.Common;

public sealed record Result<T>(bool IsSuccess, T? Value, string? Error, string? ErrorCode = null)
{
    public static Result<T> Ok(T value) => new(true, value, null);
    public static Result<T> Fail(string error, string? errorCode = null)
        => new(false, default, error, errorCode);
}

public sealed record Result(bool IsSuccess, string? Error, string? ErrorCode = null)
{
    public static Result Ok() => new(true, null);
    public static Result Fail(string error, string? errorCode = null)
        => new(false, error, errorCode);
}
