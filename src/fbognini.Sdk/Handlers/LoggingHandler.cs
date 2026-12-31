using Microsoft.Extensions.Logging;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;

namespace fbognini.Sdk.Handlers
{
    public class LoggingProperys
    {
        public static bool IsSdk => true;
        public string Sdk { get; init; } = string.Empty;
        public string BaseAddress { get; init; } = string.Empty;
        public string Method { get; init; } = string.Empty;
        public string Query { get; init; } = string.Empty;
        public DateTime RequestDate { get; set; }
        public string? RawRequest { get; set; }
        public IEnumerable<KeyValuePair<string, string>>? RequestHeaders { get; set; }
        public bool? IsSuccessStatusCode { get; set; }
        public int? StatusCode { get; set; }
        public string? ContentType { get; set; }
        public DateTime? ResponseDate { get; set; }
        public string? RawResponse { get; set; }
        public IEnumerable<KeyValuePair<string, string>>? ResponseHeaders { get; set; }
        public double? ElapsedMilliseconds { get; set; }

        public Dictionary<string, object?> ToLoggingDictionary() => new()
        {
            ["IsSdk"] = true,
            [nameof(Sdk)] = Sdk,
            [nameof(BaseAddress)] = BaseAddress,
            [nameof(Method)] = Method,
            [nameof(Query)] = Query,
            [nameof(RequestDate)] = RequestDate,
            [nameof(RawRequest)] = RawRequest,
            [nameof(RequestHeaders)] = RequestHeaders,
            [nameof(IsSuccessStatusCode)] = IsSuccessStatusCode,
            [nameof(StatusCode)] = StatusCode,
            [nameof(ContentType)] = ContentType,
            [nameof(ResponseDate)] = ResponseDate,
            [nameof(RawResponse)] = RawResponse,
            [nameof(ResponseHeaders)] = ResponseHeaders,
            [nameof(ElapsedMilliseconds)] = ElapsedMilliseconds,
        };
    }

    public class LoggingHandler : DelegatingHandler
    {
        private readonly ILogger<LoggingHandler> _logger;

        private static readonly List<string> SerializableContentType = new()
        {
            "application/hal+json",
            System.Net.Mime.MediaTypeNames.Application.Json,
            System.Net.Mime.MediaTypeNames.Application.Soap,
            System.Net.Mime.MediaTypeNames.Application.Xml,
            "text/json",
            System.Net.Mime.MediaTypeNames.Text.Html,
            System.Net.Mime.MediaTypeNames.Text.Plain,
            System.Net.Mime.MediaTypeNames.Text.RichText,
            System.Net.Mime.MediaTypeNames.Text.Xml,
        };

        private readonly LoggingHandlerOptions _options;

        public LoggingHandler(ILogger<LoggingHandler> logger)
            : this(logger, LoggingHandlerOptions.Default)
        {
        }

        public LoggingHandler(ILogger<LoggingHandler> logger, LoggingHandlerOptions options)
        {
            _logger = logger;
            _options = options;
        }

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            var minimumLogLevel = GetFromOptions<LogLevel>(request, BaseApiService.MinimumLogLevelName)!;
            var full = _options.Detail == HttpLogDetail.Full;

            var loggingPropertys = new LoggingProperys
            {
                Sdk = GetFromOptions<string>(request, BaseApiService.SdkOptionName)!,
                BaseAddress = GetFromOptions<string>(request, BaseApiService.BaseAddressOptionName)!,
                Method = request.Method.Method,
                Query = full ? request.RequestUri!.OriginalString : WithoutQueryString(request.RequestUri!.OriginalString),
                RequestDate = DateTime.UtcNow,
                RawRequest = full ? Truncate(await GetRawRequest(request.Content)) : null,
                RequestHeaders = full ? GetHeaders(request.Headers) : null,
            };

            try
            {
                if (_options.Calls == HttpLogCalls.All && LogLevel.Information >= minimumLogLevel)
                {
                    using (_logger.BeginScope(loggingPropertys.ToLoggingDictionary()))
                    {
                        if (string.IsNullOrWhiteSpace(loggingPropertys.Sdk))
                        {
                            _logger.LogInformation("Requesting {Method} {Query}", loggingPropertys.Method, loggingPropertys.Query);
                        }
                        else
                        {
                            _logger.LogInformation("{Sdk} requesting {Method} {Query}", loggingPropertys.Sdk, loggingPropertys.Method, loggingPropertys.Query);
                        }
                    }
                }

                var message = await SendWithWatch();

                loggingPropertys.IsSuccessStatusCode = message.IsSuccessStatusCode;
                loggingPropertys.StatusCode = (int)message.StatusCode;
                loggingPropertys.ContentType = message.Content.Headers.ContentType?.MediaType;

                if (ShouldLogResponseBody(message.IsSuccessStatusCode) && !string.IsNullOrWhiteSpace(loggingPropertys.ContentType) && SerializableContentType.Any(ct => loggingPropertys.ContentType.Contains(ct)))
                {
                    loggingPropertys.RawResponse = Truncate(await message.Content.ReadAsStringAsync(cancellationToken));
                }

                if (full)
                {
                    loggingPropertys.ResponseHeaders = GetHeaders(message.Headers);
                }
                else if (!message.IsSuccessStatusCode && _options.Headers == HttpLogHeaders.FailedResponses)
                {
                    loggingPropertys.ResponseHeaders = GetFailedResponseHeaders(message);
                }

                var level = message.IsSuccessStatusCode ? LogLevel.Information : LogLevel.Warning;
                var logged = !message.IsSuccessStatusCode || _options.Calls == HttpLogCalls.All;
                if (logged && level >= minimumLogLevel)
                {
                    using (_logger.BeginScope(loggingPropertys.ToLoggingDictionary()))
                    {
                        if (string.IsNullOrWhiteSpace(loggingPropertys.Sdk))
                        {
                            _logger.Log(level, "{Method} {Query} responded {StatusCode} in {ElapsedMilliseconds}ms", loggingPropertys.Method, loggingPropertys.Query, loggingPropertys.StatusCode, loggingPropertys.ElapsedMilliseconds);
                        }
                        else
                        {
                            _logger.Log(level, "{Sdk} {Method} {Query} responded {StatusCode} in {ElapsedMilliseconds}ms", loggingPropertys.Sdk, loggingPropertys.Method, loggingPropertys.Query, loggingPropertys.StatusCode, loggingPropertys.ElapsedMilliseconds);
                        }
                    }
                }

                return message;

                async Task<HttpResponseMessage> SendWithWatch()
                {
                    try
                    {
                        return await base.SendAsync(request, cancellationToken);
                    }
                    finally
                    {
                        loggingPropertys.ResponseDate = DateTime.UtcNow;
                        loggingPropertys.ElapsedMilliseconds = (loggingPropertys.ResponseDate.Value - loggingPropertys.RequestDate).TotalMilliseconds;
                    }
                }
            }
            catch (TaskCanceledException)
            {
                // Non posso sapere se si tratta di un annullo tramite CT oppure di un timeout perché sono all'interno di un message handler.
                // Il client potrà gestire la casistica con:
                // - PollyTimeout: catch (TimeoutRejectedException)
                // - HttpClientTimeout: catch (TaskCanceledException ex) when (ex.InnerException is TimeoutException timeoutException)
                using (_logger.BeginScope(loggingPropertys.ToLoggingDictionary()))
                {
                    _logger.LogInformation("{Sdk} {Method} {Query} has been cancelled (or has timed out) in {ElapsedMilliseconds}ms", loggingPropertys.Sdk, loggingPropertys.Method, loggingPropertys.Query, loggingPropertys.ElapsedMilliseconds);
                }

                throw;
            }
            catch (Exception ex)
            {
                using (_logger.BeginScope(loggingPropertys.ToLoggingDictionary()))
                {
                    _logger.LogError(ex, "{Sdk} failed to ask for {Method} {Query}", loggingPropertys.Sdk, loggingPropertys.Method, loggingPropertys.Query);
                }

                throw;
            }
        }

        private bool ShouldLogResponseBody(bool isSuccessStatusCode)
        {
            return _options.Detail switch
            {
                HttpLogDetail.Full => true,
                HttpLogDetail.FailureBody => !isSuccessStatusCode,
                _ => false,
            };
        }

        private string? Truncate(string? body)
        {
            if (body == null || _options.MaxBodyLength is not { } length || body.Length <= length)
            {
                return body;
            }

            // A cut between the two halves of a surrogate pair would leave an invalid string.
            var end = length > 0 && char.IsHighSurrogate(body[length - 1]) ? length - 1 : length;
            return $"{body[..end]}... [truncated, {body.Length} characters in total]";
        }

        private static string WithoutQueryString(string url)
        {
            var index = url.IndexOfAny(new[] { '?', '#' });
            return index < 0 ? url : url[..index];
        }

        private static T? GetFromOptions<T>(HttpRequestMessage request, string key) => request.Options.TryGetValue(new HttpRequestOptionsKey<T>(key), out var sdk) ? sdk : default(T);

        private static async Task<string?> GetRawRequest(HttpContent? content)
        {
            if (content == null)
            {
                return null;
            }

            if (content is JsonContent json)
            {
                return JsonSerializer.Serialize(json.Value);
            }

            if (content is ByteArrayContent byteArray)
            {
                return await byteArray.ReadAsStringAsync();
            }

            return null;
        }

        // GetHeaders drops every header named like a property of the typed collection, ETag and Location among them, and the content headers are a collection of their own.
        private List<KeyValuePair<string, string>> GetFailedResponseHeaders(HttpResponseMessage message)
        {
            var headers = GetHeaders(message.Headers);
            foreach (var name in new[] { "ETag", "Location" })
            {
                if (message.Headers.TryGetValues(name, out var values))
                {
                    headers.AddRange(values.Select(value => Redact(name, name == "Location" ? WithoutQueryString(value) : value)));
                }
            }

            if (message.Content.Headers.TryGetValues("Last-Modified", out var lastModified))
            {
                headers.AddRange(lastModified.Select(value => Redact("Last-Modified", value)));
            }

            return headers;
        }

        private KeyValuePair<string, string> Redact(string name, string value)
        {
            var redacted = _options.RedactedHeaders.Any(x => string.Equals(x, name, StringComparison.OrdinalIgnoreCase));
            return new KeyValuePair<string, string>(name, redacted ? "[redacted]" : value);
        }

        private List<KeyValuePair<string, string>> GetHeaders(HttpHeaders httpHeaders)
        {
            var baseHeaders = httpHeaders.GetType().GetProperties().Select(x => x.Name!).ToList();
            baseHeaders.Add("X-AspNet-Version");
            baseHeaders.Add("X-Content-Type-Options");
            baseHeaders.Add("X-Frame-Options");
            baseHeaders.Add("X-Powered-By");
            baseHeaders.Add("X-XSS-Protection");
            baseHeaders.Add("Cache-Control");
            baseHeaders.Add("Set-Cookie");
            baseHeaders.Add("Strict-Transport-Security");
            baseHeaders.Add("Transfer-Encoding");
            var headers = httpHeaders
                .Where(x => baseHeaders.Contains(x.Key) == false && x.Key.StartsWith("Access-Control") == false).ToList();

            return headers.SelectMany(x => x.Value, (header, value) => Redact(header.Key, value)).ToList();
        }

    }
}
