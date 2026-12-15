namespace Course26.ApplicationCore;

public enum ErrorCode
{
    Cancelled = 1,
    InvalidArgument = 3,
    NotFound = 5,
    AlreadyExists = 6,
    PermissionDenied = 7,
    ResourceExhausted = 8,
    FailedPrecondition = 9,
    Unimplemented = 12,
    Unavailable = 14,
    Unauthenticated = 16,
}

public sealed class ChatException(ErrorCode code, string message) : Exception(message)
{
    public ErrorCode Code { get; } = code;
}

public sealed class BrokerException(int code, string message) : Exception(message)
{
    public int Code { get; } = code;
}
