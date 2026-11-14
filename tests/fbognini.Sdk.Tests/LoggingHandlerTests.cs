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

    private sealed class StubHandler(HttpStatusCode statusCode, string body) : HttpMessageHandler
    {
        public bool Called { get; private set; }

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            Called = true;
            var response = new HttpResponseMessage(statusCode)
            {
                Content = new StringContent(body, Encoding.UTF8, "application/json"),
            };
            response.Headers.Add("x-response-token", "response-secret");
            return Task.FromResult(response);
        }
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
