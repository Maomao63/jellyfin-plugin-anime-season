using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace Jellyfin.Plugin.AnimeSeason.Core;

/// <summary>The v3 API that Sonarr and Radarr share.</summary>
internal static class ArrHttp
{
    private static readonly TimeSpan s_timeout = TimeSpan.FromSeconds(30);

    public static async Task<T> GetAsync<T>(HttpClient http, string service, string baseUrl, string path, string apiKey, CancellationToken cancellationToken)
        where T : new()
        => await CallAsync(
            http,
            HttpMethod.Get,
            service,
            baseUrl,
            path,
            apiKey,
            null,
            async (response, token) => response.IsSuccessStatusCode
                ? await response.Content.ReadFromJsonAsync<T>(token).ConfigureAwait(false) ?? new T()
                : throw Refused(service, response, string.Empty),
            cancellationToken).ConfigureAwait(false);

    /// <summary>Sends a change. The service's own reason for a refusal becomes part of the error.</summary>
    public static async Task SendAsync(HttpClient http, HttpMethod method, string service, string baseUrl, string path, string apiKey, object body, CancellationToken cancellationToken)
        => await CallAsync(
            http,
            method,
            service,
            baseUrl,
            path,
            apiKey,
            body,
            async (response, token) => response.IsSuccessStatusCode
                ? true
                : throw Refused(service, response, await ReasonAsync(response, token).ConfigureAwait(false)),
            cancellationToken).ConfigureAwait(false);

    private static ServiceException Refused(string service, HttpResponseMessage response, string reason)
        => new($"{service} answered with error {(int)response.StatusCode}." + (reason.Length > 0 ? $" ({reason})" : string.Empty), (int)response.StatusCode);

    private static async Task<string> ReasonAsync(HttpResponseMessage response, CancellationToken cancellationToken)
    {
        try
        {
            var answer = await response.Content.ReadFromJsonAsync<JsonNode>(cancellationToken).ConfigureAwait(false);
            return answer is JsonArray { Count: > 0 } problems ? (string?)problems[0]?["errorMessage"] ?? string.Empty : string.Empty;
        }
        catch (Exception ex) when (ex is JsonException or InvalidOperationException or NotSupportedException)
        {
            return string.Empty;
        }
    }

    private static async Task<T> CallAsync<T>(
        HttpClient http,
        HttpMethod method,
        string service,
        string baseUrl,
        string path,
        string apiKey,
        object? body,
        Func<HttpResponseMessage, CancellationToken, Task<T>> read,
        CancellationToken cancellationToken)
    {
        if (!Uri.TryCreate(baseUrl.TrimEnd('/') + "/api/v3/" + path, UriKind.Absolute, out var address) || !address.Scheme.StartsWith("http", StringComparison.Ordinal))
        {
            throw new ServiceException($"The address of {service} is not valid.");
        }

        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeout.CancelAfter(s_timeout);
        using var request = new HttpRequestMessage(method, address);
        request.Headers.TryAddWithoutValidation("X-Api-Key", apiKey);
        if (body is not null)
        {
            request.Content = JsonContent.Create(body, body.GetType());
        }

        try
        {
            using var response = await http.SendAsync(request, timeout.Token).ConfigureAwait(false);
            return await read(response, timeout.Token).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is HttpRequestException or JsonException
            || (ex is OperationCanceledException && !cancellationToken.IsCancellationRequested))
        {
            throw new ServiceException($"{service} cannot be reached.", null, ex);
        }
    }
}
