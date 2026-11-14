namespace fbognini.Sdk.Handlers
{
    public enum HttpLogDetail
    {
        // Full url with its query string, custom headers, request and response bodies.
        Full,

        // Metadata on every call, plus the response body of a failed call: the error the server explains is often the only clue.
        FailureBody,

        // Method, path without the query string, status code and elapsed time: nothing that can carry a secret or personal data.
        Metadata,
    }

    public enum HttpLogCalls
    {
        All,

        // Non-success responses, exceptions and timeouts.
        FailuresOnly,
    }

    public sealed record LoggingHandlerOptions(HttpLogDetail Detail = HttpLogDetail.Full, HttpLogCalls Calls = HttpLogCalls.All)
    {
        public static LoggingHandlerOptions Default { get; } = new();
    }
}
