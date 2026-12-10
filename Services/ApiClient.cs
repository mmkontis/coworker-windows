using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using Coworker.Helpers;

namespace Coworker.Services;

public sealed class ApiRequestOptions
{
    public static readonly ApiRequestOptions Default = new();

    /// Attach the session's Bearer token; refuse locally when nobody is signed in.
    public bool Authenticated { get; init; } = true;

    /// On 401/403, refresh the session once and retry. Off for the refresh call itself.
    public bool RefreshOnUnauthorized { get; init; } = true;

    public TimeSpan Timeout { get; init; } = TimeSpan.FromSeconds(30);

    /// ResponseHeadersRead for streaming bodies (SSE).
    public HttpCompletionOption Completion { get; init; } = HttpCompletionOption.ResponseContentRead;

    public IReadOnlyDictionary<string, string>? Headers { get; init; }
}

/// <summary>
/// The single HTTP pipeline for the coworker API. Every request goes to one fixed path of the Coworker API v1
/// (<see cref="CoworkerApiV1"/>) on the API host, never to the website. One static HttpClient; the Bearer token
/// is set per request (never on shared default headers); 401/403 triggers one session refresh + retry;
/// failures surface as <see cref="ApiException"/>.
/// Feature code adds endpoints as partial <see cref="ApiService"/> files that call this.
/// </summary>
public sealed class ApiClient
{
    public static ApiClient Shared { get; } = new();

    internal static readonly JsonSerializerOptions Json = new()
    {
        PropertyNameCaseInsensitive = true,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
    };

    private static readonly HttpClient Http = CreateHttpClient();

    private ApiClient() { }

    private static HttpClient CreateHttpClient()
    {
        var handler = new SocketsHttpHandler
        {
            PooledConnectionLifetime = TimeSpan.FromMinutes(5),
            AutomaticDecompression = System.Net.DecompressionMethods.All,
        };
        // Timeouts are per call (CancellationTokenSource), not the 100s HttpClient default.
        return new HttpClient(handler) { Timeout = System.Threading.Timeout.InfiniteTimeSpan };
    }

    public static Func<HttpContent?> JsonBody(object body)
    {
        var json = JsonSerializer.Serialize(body, Json);
        return () => new StringContent(json, Encoding.UTF8, "application/json");
    }

    public async Task<T> GetAsync<T>(string path, ApiRequestOptions? options = null, CancellationToken ct = default) =>
        Deserialize<T>(await SendAsync(HttpMethod.Get, path, null, options, ct).ConfigureAwait(false));

    public async Task<T> SendJsonAsync<T>(HttpMethod method, string path, object? body, ApiRequestOptions? options = null, CancellationToken ct = default) =>
        Deserialize<T>(await SendAsync(method, path, body == null ? null : JsonBody(body), options, ct).ConfigureAwait(false));

    public async Task<string> SendAsync(HttpMethod method, string path, Func<HttpContent?>? content = null,
        ApiRequestOptions? options = null, CancellationToken ct = default)
    {
        using var response = await SendRawAsync(method, path, content, options, ct).ConfigureAwait(false);
        return await response.Content.ReadAsStringAsync(ct).ConfigureAwait(false);
    }

    /// Sends the request and returns a 2xx response, or throws <see cref="ApiException"/>. The caller
    /// disposes the response. <paramref name="path"/> is a <see cref="CoworkerApiV1"/> path such as
    /// <see cref="CoworkerApiV1.WordsList"/>, with its query string when it has one.
    public async Task<HttpResponseMessage> SendRawAsync(HttpMethod method, string path, Func<HttpContent?>? content = null,
        ApiRequestOptions? options = null, CancellationToken ct = default)
    {
        options ??= ApiRequestOptions.Default;

        if (options.Authenticated && !SessionService.Shared.IsAuthenticated)
            throw ApiException.NotSignedIn();

        var url = ApiConstants.ApiUrl(path);
        var refreshed = false;

        while (true)
        {
            ApiException error;
            var needsRefresh = false;
            try
            {
                var response = await SendOnceAsync(method, url, content, options, ct).ConfigureAwait(false);
                if (response.IsSuccessStatusCode) return response;

                var status = (int)response.StatusCode;
                var body = await ReadBodyAsync(response, ct).ConfigureAwait(false);
                response.Dispose();
                error = ApiException.FromStatus(status, body);
                needsRefresh = options.Authenticated && options.RefreshOnUnauthorized && !refreshed && status is 401 or 403;
            }
            catch (HttpRequestException ex)
            {
                error = ApiException.Network(ex);
            }
            catch (OperationCanceledException) when (!ct.IsCancellationRequested)
            {
                error = ApiException.Network(new TimeoutException(), timedOut: true);
            }

            if (needsRefresh)
            {
                refreshed = true;
                var result = await SessionService.Shared.RefreshAsync().ConfigureAwait(false);
                if (result == SessionRefreshResult.Refreshed) continue;
                // Rejected: SessionService already invalidated the session. Failed: transient, keep it.
            }

            throw error;
        }
    }

    private static async Task<HttpResponseMessage> SendOnceAsync(HttpMethod method, string url, Func<HttpContent?>? content,
        ApiRequestOptions options, CancellationToken ct)
    {
        using var request = new HttpRequestMessage(method, url) { Content = content?.Invoke() };
        request.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("application/json"));
        // Don't wait for "100 Continue": some hosts never send it, which stalls multipart POSTs.
        request.Headers.ExpectContinue = false;

        if (options.Authenticated)
        {
            var token = SessionService.Shared.AccessToken;
            if (string.IsNullOrEmpty(token)) throw ApiException.NotSignedIn();
            request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        }

        if (options.Headers != null)
        {
            foreach (var (name, value) in options.Headers)
                request.Headers.TryAddWithoutValidation(name, value);
        }

        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
        timeout.CancelAfter(options.Timeout);
        return await Http.SendAsync(request, options.Completion, timeout.Token).ConfigureAwait(false);
    }

    private static async Task<string?> ReadBodyAsync(HttpResponseMessage response, CancellationToken ct)
    {
        try { return await response.Content.ReadAsStringAsync(ct).ConfigureAwait(false); }
        catch (Exception ex) when (ex is HttpRequestException or OperationCanceledException or IOException) { return null; }
    }

    private static T Deserialize<T>(string json)
    {
        try
        {
            return JsonSerializer.Deserialize<T>(json, Json) ?? throw ApiException.InvalidResponse();
        }
        catch (JsonException ex)
        {
            throw ApiException.InvalidResponse(ex);
        }
    }
}
