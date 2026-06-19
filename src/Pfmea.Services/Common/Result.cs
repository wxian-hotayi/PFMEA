namespace Pfmea.Services.Common;

public enum ErrorCode
{
    None,
    RootFolderNotFound,
    CustomerFolderNotFound,
    XlsxNotFound,
    XlsxUnreadable,
    JsonNotFound,
    JsonMalformed,
    SchemaVersionMismatch,
    WriteFailed,
    ValidationFailed,
    Unknown
}

public class Result
{
    public bool IsSuccess { get; }
    public ErrorCode ErrorCode { get; }
    public string? ErrorMessage { get; }

    protected Result(bool isSuccess, ErrorCode errorCode, string? errorMessage)
    {
        IsSuccess = isSuccess;
        ErrorCode = errorCode;
        ErrorMessage = errorMessage;
    }

    public static Result Ok() => new(true, ErrorCode.None, null);
    public static Result Fail(ErrorCode code, string message) => new(false, code, message);
}

public sealed class Result<T> : Result
{
    public T? Value { get; }

    private Result(bool isSuccess, T? value, ErrorCode errorCode, string? errorMessage)
        : base(isSuccess, errorCode, errorMessage)
    {
        Value = value;
    }

    public static Result<T> Ok(T value) => new(true, value, ErrorCode.None, null);
    public new static Result<T> Fail(ErrorCode code, string message) => new(false, default, code, message);
}
