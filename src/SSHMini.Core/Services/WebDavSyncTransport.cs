using System.Net.Http.Headers;
using System.Text;
using SSHMini.Core.Models;

namespace SSHMini.Core.Services;

/// <summary>Transfers encrypted sync payloads over WebDAV with runtime-only Basic credentials.</summary>
public sealed class WebDavSyncTransport
{
    private readonly HttpClient _httpClient;
    private readonly int _maximumDownloadBytes;

    public WebDavSyncTransport(
        HttpClient httpClient,
        int maximumDownloadBytes = SyncPayloadReader.DefaultMaximumDownloadBytes)
    {
        _httpClient = httpClient ?? throw new ArgumentNullException(nameof(httpClient));
        SyncPayloadReader.ValidateMaximumLength(maximumDownloadBytes);
        _maximumDownloadBytes = maximumDownloadBytes;
    }

    public async Task UploadAsync(WebDavSyncRequest request, byte[] encryptedPayload, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(encryptedPayload);
        ValidateRequest(request);
        await EnsureRemoteDirectoryAsync(request, cancellationToken).ConfigureAwait(false);

        using var message = new HttpRequestMessage(HttpMethod.Put, request.UploadUrl)
        {
            Content = new ByteArrayContent(encryptedPayload)
        };
        AddAuthorization(message, request);
        message.Content.Headers.ContentType = new MediaTypeHeaderValue("application/octet-stream");

        using var response = await _httpClient.SendAsync(message, cancellationToken).ConfigureAwait(false);
        response.EnsureSuccessStatusCode();
    }

    public async Task<byte[]> DownloadAsync(WebDavSyncRequest request, CancellationToken cancellationToken)
    {
        ValidateRequest(request);

        using var message = new HttpRequestMessage(HttpMethod.Get, request.DownloadUrl);
        AddAuthorization(message, request);
        using var response = await _httpClient.SendAsync(message, HttpCompletionOption.ResponseHeadersRead, cancellationToken)
            .ConfigureAwait(false);
        response.EnsureSuccessStatusCode();
        await using var stream = await response.Content.ReadAsStreamAsync(cancellationToken).ConfigureAwait(false);
        return await SyncPayloadReader.ReadAllAsync(
            stream,
            response.Content.Headers.ContentLength,
            _maximumDownloadBytes,
            cancellationToken).ConfigureAwait(false);
    }

    public async Task<bool> TestAsync(WebDavSyncRequest request, CancellationToken cancellationToken)
    {
        ValidateRequest(request);
        if (request.BaseUrl is null)
        {
            return false;
        }

        using var options = new HttpRequestMessage(HttpMethod.Options, request.BaseUrl);
        AddAuthorization(options, request);
        using (var optionsResponse = await _httpClient.SendAsync(options, HttpCompletionOption.ResponseHeadersRead, cancellationToken).ConfigureAwait(false))
        {
            if (optionsResponse.IsSuccessStatusCode)
            {
                return true;
            }
        }

        using var propfind = new HttpRequestMessage(new HttpMethod("PROPFIND"), request.BaseUrl);
        propfind.Headers.Add("Depth", "0");
        AddAuthorization(propfind, request);
        using var propfindResponse = await _httpClient.SendAsync(propfind, HttpCompletionOption.ResponseHeadersRead, cancellationToken)
            .ConfigureAwait(false);
        return propfindResponse.IsSuccessStatusCode;
    }

    private async Task EnsureRemoteDirectoryAsync(WebDavSyncRequest request, CancellationToken cancellationToken)
    {
        if (request.BaseUrl is null || string.IsNullOrWhiteSpace(request.RemoteDirectory))
        {
            return;
        }

        var segments = request.RemoteDirectory
            .Split(['/', '\\'], StringSplitOptions.RemoveEmptyEntries)
            .Select(static segment => segment.Trim())
            .Where(static segment => segment.Length > 0)
            .ToArray();
        var current = request.BaseUrl;
        foreach (var segment in segments)
        {
            current = current.AbsoluteUri.EndsWith("/", StringComparison.Ordinal)
                ? new Uri(current, segment)
                : new Uri($"{current.AbsoluteUri.TrimEnd('/')}/{segment}");
            await CreateDirectoryAsync(request, current, cancellationToken).ConfigureAwait(false);
        }
    }

    private async Task CreateDirectoryAsync(WebDavSyncRequest request, Uri directoryUrl, CancellationToken cancellationToken)
    {
        using var mkcol = new HttpRequestMessage(new HttpMethod("MKCOL"), directoryUrl);
        AddAuthorization(mkcol, request);
        using var response = await _httpClient.SendAsync(mkcol, HttpCompletionOption.ResponseHeadersRead, cancellationToken)
            .ConfigureAwait(false);
        if (response.StatusCode is System.Net.HttpStatusCode.Created)
        {
            return;
        }

        // 301/405/409 mean the directory already exists or the server cannot create it.
        if (response.StatusCode is System.Net.HttpStatusCode.MovedPermanently
            or System.Net.HttpStatusCode.MethodNotAllowed
            or System.Net.HttpStatusCode.Conflict)
        {
            return;
        }

        response.EnsureSuccessStatusCode();
    }

    private static void AddAuthorization(HttpRequestMessage message, WebDavSyncRequest request)
    {
        var credentialBytes = Encoding.UTF8.GetBytes($"{request.Username}:{request.Password}");
        try
        {
            message.Headers.Authorization = new AuthenticationHeaderValue("Basic", Convert.ToBase64String(credentialBytes));
        }
        finally
        {
            Array.Clear(credentialBytes);
        }
    }

    private static void ValidateRequest(WebDavSyncRequest request)
    {
        ArgumentNullException.ThrowIfNull(request);
        if (!IsHttpUrl(request.UploadUrl)
            || !IsHttpUrl(request.DownloadUrl)
            || string.IsNullOrWhiteSpace(request.Username)
            || string.IsNullOrWhiteSpace(request.Password))
        {
            throw new ArgumentException("A WebDAV sync request requires absolute HTTP URLs and credentials.", nameof(request));
        }
    }

    private static bool IsHttpUrl(Uri? url) =>
        url is { IsAbsoluteUri: true }
        && (url.Scheme == Uri.UriSchemeHttp || url.Scheme == Uri.UriSchemeHttps);
}
