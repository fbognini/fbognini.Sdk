# fbognini.SDK

A rich implementation for HttpClient with logging, authentication and exception throwing.

## Logging

`AddLogging()` logs every call with its full url, custom headers and both bodies. When those can carry secrets or personal data, choose what is logged with `LoggingHandlerOptions`:

```csharp
services.AddHttpClient<IMyApiService, MyApiService>()
    .AddLogging(new LoggingHandlerOptions(HttpLogDetail.FailureBody, HttpLogCalls.FailuresOnly));
```

| `HttpLogDetail` | Logged |
| --- | --- |
| `Full` (default) | Full url with query string, custom headers, request and response bodies |
| `FailureBody` | As `Metadata`, plus the response body of a non-success call |
| `Metadata` | Method, path without query string, status code, elapsed time |

| `HttpLogCalls` | Logged |
| --- | --- |
| `All` (default) | Every call, before and after |
| `FailuresOnly` | Non-success responses, exceptions and timeouts |

Headers are logged with `Full` only. `Headers` also logs the response headers of a failed call at any detail, and `RedactedHeaders` keeps a header's name and replaces its value wherever headers are logged:

```csharp
services.AddHttpClient<IMyApiService, MyApiService>()
    .AddLogging(new LoggingHandlerOptions(HttpLogDetail.FailureBody)
    {
        Headers = HttpLogHeaders.FailedResponses,
        RedactedHeaders = new[] { "x-session-token" },
    });
```

| `HttpLogHeaders` | Logged |
| --- | --- |
| `FollowDetail` (default) | Request and response headers with `Full` only |
| `FailedResponses` | Also the response headers of a non-success call: custom headers, `Retry-After`, `WWW-Authenticate`, `ETag`, `Last-Modified` and `Location` without its query string |

`Set-Cookie` is never logged, and `RedactedHeaders` is empty by default.

Bodies are logged whole by default. `MaxBodyLength` cuts each of them to that many characters and appends the original length, as in `... [truncated, 5242880 characters in total]`. It changes only what is logged, never the request sent or the response returned.

Set it on a client that uploads files or reads long pages: a sink that caps the size of an event drops the whole event, status code included. The Seq sink caps it at 256 KB, and an event carries both bodies, with quotes and backslashes escaped:

```csharp
services.AddHttpClient<IMyApiService, MyApiService>()
    .AddLogging(new LoggingHandlerOptions { MaxBodyLength = 50_000 });
```

A cut body may still start with a secret: `MaxBodyLength` limits the size, `HttpLogDetail` decides whether a body is logged.

A handler built by hand takes the same options: `new LoggingHandler(logger, options)`.
