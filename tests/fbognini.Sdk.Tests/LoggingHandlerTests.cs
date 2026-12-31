using System.Net;
using System.Text;
using fbognini.Sdk.Handlers;
using Microsoft.Extensions.Logging;
using Xunit;

namespace fbognini.Sdk.Tests;

public class LoggingHandlerTests
{
    private const string Url = "https://api.example.com/v1/messages/42?token=secret&phone=3331234567";

    private sealed record LoggedEntry(LogLevel Level, string Message, IReadOnlyDictionary<string, object?> Scope);

    private sealed class CapturingLogger : ILogger<LoggingHandler>
    {
        private readonly Stack<IReadOnlyDictionary<string, object?>> scopes = new();

        public List<LoggedEntry> Entries { get; } = new();

        public IDisposable BeginScope<TState>(TState state) where TState : notnull
        {
            scopes.Push(state as IReadOnlyDictionary<string, object?> ?? new Dictionary<string, object?>());
            return new PopScope(scopes);
        }

        public bool IsEnabled(LogLevel logLevel) => true;

        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter)
        {
            var scope = scopes.Count == 0 ? new Dictionary<string, object?>() : scopes.Peek();
            Entries.Add(new LoggedEntry(logLevel, formatter(state, exception), scope));
        }

        private sealed class PopScope(Stack<IReadOnlyDictionary<string, object?>> scopes) : IDisposable
        {
            public void Dispose() => scopes.Pop();
        }
    }

    private sealed class StubHandler(HttpStatusCode statusCode, string body, Action<HttpResponseMessage>? configure = null) : HttpMessageHandler
    {
        public bool Called { get; private set; }

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            Called = true;
            var response = new HttpResponseMessage(statusCode)
            {
                Content = new StringContent(body, Encoding.UTF8, "application/json"),
                RequestMessage = request,
            };
            response.Headers.Add("x-response-token", "response-secret");
            configure?.Invoke(response);
            return Task.FromResult(response);
        }
    }

    private static void WithDiagnosticHeaders(HttpResponseMessage response)
    {
        response.Headers.ETag = new System.Net.Http.Headers.EntityTagHeaderValue("\"v42\"");
        response.Headers.Location = new Uri("https://api.example.com/login?session=secret");
        response.Headers.Add("Retry-After", "120");
        response.Headers.Add("x-request-id", "req-7");
        response.Content.Headers.LastModified = new DateTimeOffset(2026, 11, 18, 18, 45, 15, TimeSpan.Zero);
    }

    private static Dictionary<string, string> ResponseHeaders(LoggedEntry entry)
    {
        var headers = Assert.IsAssignableFrom<IEnumerable<KeyValuePair<string, string>>>(entry.Scope["ResponseHeaders"]);
        return headers.ToDictionary(x => x.Key, x => x.Value, StringComparer.OrdinalIgnoreCase);
    }

    private sealed class ThrowingHandler : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            throw new HttpRequestException("connection refused");
        }
    }

    private static async Task<CapturingLogger> Send(LoggingHandlerOptions? options, HttpMessageHandler inner)
    {
        var logger = new CapturingLogger();
        var handler = options is null ? new LoggingHandler(logger) : new LoggingHandler(logger, options);
        handler.InnerHandler = inner;

        using var client = new HttpClient(handler);
        using var request = new HttpRequestMessage(HttpMethod.Post, Url)
        {
            Content = new ByteArrayContent(Encoding.UTF8.GetBytes("{\"phone\":\"3331234567\"}")),
        };
        request.Headers.Add("x-request-token", "request-secret");

        try
        {
            using var _ = await client.SendAsync(request);
        }
        catch (HttpRequestException)
        {
        }

        return logger;
    }

    private static string Everything(CapturingLogger logger)
    {
        var builder = new StringBuilder();
        foreach (var entry in logger.Entries)
        {
            builder.AppendLine(entry.Message);
            foreach (var property in entry.Scope)
            {
                builder.Append(property.Key).Append('=');
                if (property.Value is IEnumerable<KeyValuePair<string, string>> headers)
                {
                    builder.AppendLine(string.Join(";", headers.Select(x => $"{x.Key}:{x.Value}")));
                    continue;
                }

                builder.AppendLine(property.Value?.ToString());
            }
        }

        return builder.ToString();
    }

    [Fact]
    public async Task Default_LogsRequestAndResponseWithEverything()
    {
        var logger = await Send(null, new StubHandler(HttpStatusCode.OK, "{\"id\":42}"));

        Assert.Equal(2, logger.Entries.Count);
        var response = logger.Entries[1];
        Assert.Equal(LogLevel.Information, response.Level);
        Assert.Equal(Url, response.Scope["Query"]);
        Assert.Equal("{\"phone\":\"3331234567\"}", response.Scope["RawRequest"]);
        Assert.Equal("{\"id\":42}", response.Scope["RawResponse"]);
        Assert.Contains("request-secret", Everything(logger));
        Assert.Contains("response-secret", Everything(logger));
    }

    [Theory]
    [InlineData(HttpStatusCode.OK)]
    [InlineData(HttpStatusCode.BadRequest)]
    public async Task Metadata_NeverLogsQueryHeadersOrBodies(HttpStatusCode statusCode)
    {
        var logger = await Send(new LoggingHandlerOptions(HttpLogDetail.Metadata), new StubHandler(statusCode, "{\"error\":\"3331234567 rejected\"}"));

        Assert.Equal(2, logger.Entries.Count);
        var response = logger.Entries[1];
        Assert.Equal("https://api.example.com/v1/messages/42", response.Scope["Query"]);
        Assert.Equal((int)statusCode, response.Scope["StatusCode"]);
        var everything = Everything(logger);
        Assert.DoesNotContain("secret", everything);
        Assert.DoesNotContain("3331234567", everything);
    }

    [Fact]
    public async Task FailureBody_LogsTheResponseBodyOfAFailedCallOnly()
    {
        var logger = await Send(new LoggingHandlerOptions(HttpLogDetail.FailureBody), new StubHandler(HttpStatusCode.Unauthorized, "{\"error\":\"session expired\"}"));

        var response = logger.Entries[1];
        Assert.Equal(LogLevel.Warning, response.Level);
        Assert.Equal("{\"error\":\"session expired\"}", response.Scope["RawResponse"]);
        Assert.Null(response.Scope["RawRequest"]);
        Assert.Null(response.Scope["RequestHeaders"]);
        Assert.Null(response.Scope["ResponseHeaders"]);
        Assert.Equal("https://api.example.com/v1/messages/42", response.Scope["Query"]);
        Assert.DoesNotContain("secret", Everything(logger));
    }

    [Fact]
    public async Task FailureBody_DoesNotLogTheResponseBodyOfASuccessfulCall()
    {
        var logger = await Send(new LoggingHandlerOptions(HttpLogDetail.FailureBody), new StubHandler(HttpStatusCode.OK, "{\"invoice\":\"IT01234567890\"}"));

        Assert.Equal(2, logger.Entries.Count);
        Assert.Null(logger.Entries[1].Scope["RawResponse"]);
        Assert.DoesNotContain("IT01234567890", Everything(logger));
    }

    [Theory]
    [InlineData(HttpLogDetail.FailureBody)]
    [InlineData(HttpLogDetail.Metadata)]
    public async Task FailedResponses_LogsTheResponseHeadersOfAFailedCall_WithoutQueryStringsAndRedacted(HttpLogDetail detail)
    {
        var options = new LoggingHandlerOptions(detail)
        {
            Headers = HttpLogHeaders.FailedResponses,
            RedactedHeaders = new[] { "X-Response-Token" },
        };

        var logger = await Send(options, new StubHandler(HttpStatusCode.NotModified, string.Empty, WithDiagnosticHeaders));

        var response = logger.Entries[1];
        var headers = ResponseHeaders(response);
        Assert.Equal("\"v42\"", headers["ETag"]);
        Assert.Equal("https://api.example.com/login", headers["Location"]);
        Assert.Equal("120", headers["Retry-After"]);
        Assert.Equal("req-7", headers["x-request-id"]);
        Assert.Equal("Wed, 18 Nov 2026 18:45:15 GMT", headers["Last-Modified"]);
        Assert.Equal("[redacted]", headers["x-response-token"]);
        Assert.Null(response.Scope["RequestHeaders"]);
        Assert.DoesNotContain("secret", Everything(logger));
    }

    [Fact]
    public async Task FailedResponses_LogsNoHeadersForASuccessfulCall()
    {
        var options = new LoggingHandlerOptions(HttpLogDetail.FailureBody) { Headers = HttpLogHeaders.FailedResponses };

        var logger = await Send(options, new StubHandler(HttpStatusCode.OK, "{}", WithDiagnosticHeaders));

        Assert.Null(logger.Entries[1].Scope["ResponseHeaders"]);
        Assert.DoesNotContain("secret", Everything(logger));
    }

    [Fact]
    public async Task Full_KeepsItsHeaders_AndRedactsTheConfiguredOnes()
    {
        var options = new LoggingHandlerOptions { RedactedHeaders = new[] { "x-request-token" } };

        var logger = await Send(options, new StubHandler(HttpStatusCode.NotModified, string.Empty, WithDiagnosticHeaders));

        var headers = ResponseHeaders(logger.Entries[1]);
        Assert.False(headers.ContainsKey("ETag"));
        Assert.False(headers.ContainsKey("Location"));
        Assert.Equal("response-secret", headers["x-response-token"]);
        Assert.DoesNotContain("request-secret", Everything(logger));
        Assert.Contains("x-request-token:[redacted]", Everything(logger));
    }

    [Fact]
    public async Task Default_LogsALongBodyWhole()
    {
        var body = new string('a', 1_000_000);

        var logger = await Send(null, new StubHandler(HttpStatusCode.OK, body));

        Assert.Equal(body, logger.Entries[1].Scope["RawResponse"]);
    }

    [Fact]
    public async Task MaxBodyLength_CutsBothBodiesAndSaysHowLongTheyWere()
    {
        var logger = await Send(new LoggingHandlerOptions { MaxBodyLength = 10 }, new StubHandler(HttpStatusCode.BadRequest, "{\"error\":\"document rejected\"}"));

        Assert.Equal("{\"phone\":\"... [truncated, 22 characters in total]", logger.Entries[0].Scope["RawRequest"]);
        var response = logger.Entries[1];
        Assert.Equal("{\"phone\":\"... [truncated, 22 characters in total]", response.Scope["RawRequest"]);
        Assert.Equal("{\"error\":\"... [truncated, 29 characters in total]", response.Scope["RawResponse"]);
        Assert.Equal(400, response.Scope["StatusCode"]);
    }

    [Fact]
    public async Task MaxBodyLength_KeepsABodyOfExactlyThatLength()
    {
        var logger = await Send(new LoggingHandlerOptions { MaxBodyLength = 9 }, new StubHandler(HttpStatusCode.OK, "{\"id\":42}"));

        Assert.Equal("{\"id\":42}", logger.Entries[1].Scope["RawResponse"]);
    }

    [Fact]
    public async Task MaxBodyLength_NeverSplitsASurrogatePair()
    {
        var logger = await Send(new LoggingHandlerOptions { MaxBodyLength = 2 }, new StubHandler(HttpStatusCode.OK, "a\U0001F600b"));

        Assert.Equal("a... [truncated, 4 characters in total]", logger.Entries[1].Scope["RawResponse"]);
    }

    [Fact]
    public async Task MaxBodyLength_CutsTheBodyOfAFailureToo()
    {
        var logger = await Send(new LoggingHandlerOptions(HttpLogDetail.FailureBody) { MaxBodyLength = 0 }, new StubHandler(HttpStatusCode.BadRequest, "{}"));

        Assert.Null(logger.Entries[1].Scope["RawRequest"]);
        Assert.Equal("... [truncated, 2 characters in total]", logger.Entries[1].Scope["RawResponse"]);
    }

    [Fact]
    public async Task MaxBodyLength_LeavesTheRequestSentAndTheResponseReturnedWhole()
    {
        const string sent = "{\"file\":\"a long document\"}";
        const string returned = "{\"id\":\"a long answer\"}";
        string? received = null;
        var inner = new StubHandler(HttpStatusCode.OK, returned, response => received = response.RequestMessage?.Content?.ReadAsStringAsync().GetAwaiter().GetResult());
        using var client = new HttpClient(new LoggingHandler(new CapturingLogger(), new LoggingHandlerOptions { MaxBodyLength = 5 }) { InnerHandler = inner });

        using var response = await client.PostAsync(Url, new StringContent(sent));

        Assert.Equal(sent, received);
        Assert.Equal(returned, await response.Content.ReadAsStringAsync());
    }

    [Fact]
    public void MaxBodyLength_RefusesANegativeLength()
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => new LoggingHandlerOptions { MaxBodyLength = -1 });
    }

    [Fact]
    public async Task FailuresOnly_LogsNothingForASuccessfulCall()
    {
        var logger = await Send(new LoggingHandlerOptions(HttpLogDetail.Metadata, HttpLogCalls.FailuresOnly), new StubHandler(HttpStatusCode.OK, "{}"));

        Assert.Empty(logger.Entries);
    }

    [Fact]
    public async Task FailuresOnly_LogsOnlyTheResponseOfAFailedCall()
    {
        var logger = await Send(new LoggingHandlerOptions(HttpLogDetail.Metadata, HttpLogCalls.FailuresOnly), new StubHandler(HttpStatusCode.InternalServerError, "{}"));

        var entry = Assert.Single(logger.Entries);
        Assert.Equal(LogLevel.Warning, entry.Level);
        Assert.Equal(500, entry.Scope["StatusCode"]);
    }

    [Fact]
    public async Task FailuresOnly_LogsAnException()
    {
        var logger = await Send(new LoggingHandlerOptions(HttpLogDetail.Metadata, HttpLogCalls.FailuresOnly), new ThrowingHandler());

        var entry = Assert.Single(logger.Entries);
        Assert.Equal(LogLevel.Error, entry.Level);
        Assert.Equal("https://api.example.com/v1/messages/42", entry.Scope["Query"]);
    }
}
