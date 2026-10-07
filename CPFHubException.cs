using System.Net;

namespace CPFHub;

/// <summary>Base CPFHub error. <see cref="Status"/> is the HTTP status (0 for timeouts and network errors).</summary>
public class CPFHubException : Exception
{
    public int Status { get; }

    /// <summary>Seconds to wait, from the Retry-After header (429).</summary>
    public int? RetryAfter { get; }

    /// <summary>Raw response body, when there is one.</summary>
    public string? ResponseBody { get; }

    public CPFHubException(string message, int status = 0, int? retryAfter = null, string? responseBody = null, Exception? inner = null)
        : base(message, inner)
    {
        Status = status;
        RetryAfter = retryAfter;
        ResponseBody = responseBody;
    }

    internal static CPFHubException FromStatus(HttpStatusCode code, string message, int? retryAfter, string? body)
    {
        var status = (int)code;
        return status switch
        {
            400 => new CPFHubBadRequestException(message, status, retryAfter, body),
            401 => new CPFHubAuthenticationException(message, status, retryAfter, body),
            403 => new CPFHubForbiddenException(message, status, retryAfter, body),
            404 => new CPFHubNotFoundException(message, status, retryAfter, body),
            422 => new CPFHubUnprocessableException(message, status, retryAfter, body),
            429 => new CPFHubRateLimitException(message, status, retryAfter, body),
            >= 500 => new CPFHubServerException(message, status, retryAfter, body),
            _ => new CPFHubException(message, status, retryAfter, body),
        };
    }
}

/// <summary>400: invalid input.</summary>
public class CPFHubBadRequestException : CPFHubException
{
    public CPFHubBadRequestException(string m, int s, int? r, string? b) : base(m, s, r, b) { }
}

/// <summary>401: missing, invalid or inactive API key.</summary>
public class CPFHubAuthenticationException : CPFHubException
{
    public CPFHubAuthenticationException(string m, int s, int? r, string? b) : base(m, s, r, b) { }
}

/// <summary>403: out of credits on a plan without overage (e.g. Free), or account inactive.</summary>
public class CPFHubForbiddenException : CPFHubException
{
    public CPFHubForbiddenException(string m, int s, int? r, string? b) : base(m, s, r, b) { }
}

/// <summary>404: CPF (or bulk job) not found. Not billed.</summary>
public class CPFHubNotFoundException : CPFHubException
{
    public CPFHubNotFoundException(string m, int s, int? r, string? b) : base(m, s, r, b) { }
}

/// <summary>422: wrong check digit, or Receita Federal refused the real-time lookup (e.g. birth date mismatch). Not billed.</summary>
public class CPFHubUnprocessableException : CPFHubException
{
    public CPFHubUnprocessableException(string m, int s, int? r, string? b) : base(m, s, r, b) { }
}

/// <summary>429: rate limit. Wait <see cref="CPFHubException.RetryAfter"/> seconds. Not billed.</summary>
public class CPFHubRateLimitException : CPFHubException
{
    public CPFHubRateLimitException(string m, int s, int? r, string? b) : base(m, s, r, b) { }
}

/// <summary>5xx: temporary failure. Not billed.</summary>
public class CPFHubServerException : CPFHubException
{
    public CPFHubServerException(string m, int s, int? r, string? b) : base(m, s, r, b) { }
}

/// <summary>Timeout. On a real-time lookup the call may have completed and been billed: do not retry blindly.</summary>
public class CPFHubTimeoutException : CPFHubException
{
    public CPFHubTimeoutException(string m, Exception? inner) : base(m, 0, null, null, inner) { }
}
