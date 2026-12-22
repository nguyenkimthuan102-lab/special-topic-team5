namespace BrainMemo.BuildingBlocks.Abstractions.Ai;

/// <summary>
/// Categorized failure kinds produced by <see cref="IPhoBertClient"/> to distinguish transient
/// infrastructure faults from non-transient authentication, input, or contract violations.
/// </summary>
public enum PhoBertFailureKind
{
    /// <summary>HTTP request timed out before receiving a complete response (transient).</summary>
    Timeout = 1,

    /// <summary>Transport or socket error while communicating with AI service (transient).</summary>
    NetworkError = 2,

    /// <summary>AI service returned HTTP 500 or another unexpected 5xx error (transient).</summary>
    ServerError = 3,

    /// <summary>AI service returned HTTP 503 such as model not loaded or service unavailable (transient).</summary>
    ServiceUnavailable = 4,

    /// <summary>AI service rejected internal API key authentication with HTTP 401 (non-transient).</summary>
    Unauthorized = 5,

    /// <summary>AI service rejected request payload validation with HTTP 422 (non-transient).</summary>
    UnprocessableEntity = 6,

    /// <summary>Response body was empty or malformed JSON (non-transient).</summary>
    InvalidJson = 7,

    /// <summary>Response contained an unrecognized moderation action value (non-transient).</summary>
    UnknownAction = 8,

    /// <summary>Response JSON violated required schema fields, ranges, or batch cardinality (non-transient).</summary>
    InvalidSchema = 9,

    /// <summary>Caller provided invalid input violating service bounds before sending HTTP request (non-transient).</summary>
    InvalidInput = 10,

    /// <summary>AI service returned another unexpected non-success HTTP status code (non-transient).</summary>
    UnexpectedStatusCode = 11,
}

/// <summary>
/// Exception raised when a PhoBERT AI service call fails.
/// Messages are strictly sanitized and never include comment text, PII, or internal API keys.
/// </summary>
public sealed class PhoBertClientException : Exception
{
    public PhoBertClientException(
        PhoBertFailureKind failureKind,
        string safeMessage,
        int? statusCode = null,
        Exception? innerException = null)
        : base(safeMessage, innerException)
    {
        FailureKind = failureKind;
        StatusCode = statusCode;
        IsTransient = IsTransientKind(failureKind);
    }

    public PhoBertFailureKind FailureKind { get; }

    public bool IsTransient { get; }

    public int? StatusCode { get; }

    public static bool IsTransientKind(PhoBertFailureKind failureKind) => failureKind is
        PhoBertFailureKind.Timeout
        or PhoBertFailureKind.NetworkError
        or PhoBertFailureKind.ServerError
        or PhoBertFailureKind.ServiceUnavailable;
}
