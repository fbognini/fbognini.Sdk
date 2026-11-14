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

A handler built by hand takes the same options: `new LoggingHandler(logger, options)`.
