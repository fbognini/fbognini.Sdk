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

    public enum HttpLogHeaders
    {
        // Request and response headers only with HttpLogDetail.Full.
        FollowDetail,

        // Also the response headers of a non-success call, whatever the detail: a 304, a 429 or a redirect to a login page is often explained only there.
        FailedResponses,
    }

    public sealed record LoggingHandlerOptions(HttpLogDetail Detail = HttpLogDetail.Full, HttpLogCalls Calls = HttpLogCalls.All)
    {
        private readonly int? _maxBodyLength;

        public static LoggingHandlerOptions Default { get; } = new();

        public HttpLogHeaders Headers { get; init; } = HttpLogHeaders.FollowDetail;

        // Wherever headers are logged, these keep their name and lose their value, compared ignoring case.
        public IReadOnlyCollection<string> RedactedHeaders { get; init; } = Array.Empty<string>();

        // In characters, for each of the two bodies: a sink that caps the size of an event drops the whole event, status code included, over one long body.
        public int? MaxBodyLength
        {
            get => _maxBodyLength;
            init
            {
                if (value < 0)
                {
                    throw new ArgumentOutOfRangeException(nameof(MaxBodyLength), value, "The length cannot be negative.");
                }

                _maxBodyLength = value;
            }
        }
    }
}
