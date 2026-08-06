using System.Net;
using System.Net.Http.Headers;
using System.Text;
using SSHMini.Core.Models;
using SSHMini.Core.Services;

namespace SSHMini.Core.Tests;

public sealed class WebDavSyncTransportTests
{
    [Fact]
    public async Task UploadAndDownloadAsync_UseConfiguredUrlsAndBasicAuthorization()
    {
        var handler = new CapturingHandler(
        [
            new HttpResponseMessage(HttpStatusCode.NoContent),
            new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new ByteArrayContent([9, 8, 7])
            }
        ]);
        using var client = new HttpClient(handler);
        var transport = new WebDavSyncTransport(client);
        var request = new WebDavSyncRequest(
            new Uri("https://dav.example.test/archives/upload.ssm"),
            new Uri("https://dav.example.test/archives/download.ssm"),
            "alice",
            "runtime-secret");
        var payload = new byte[] { 1, 2, 3, 4 };

        await transport.UploadAsync(request, payload, CancellationToken.None);
        var downloaded = await transport.DownloadAsync(request, CancellationToken.None);

        Assert.Equal([9, 8, 7], downloaded);
        Assert.Equal(2, handler.Requests.Count);
        var upload = handler.Requests[0];
        Assert.Equal(HttpMethod.Put, upload.Method);
        Assert.Equal(request.UploadUrl, upload.Url);
        Assert.Equal("application/octet-stream", upload.ContentType);
        Assert.Equal(payload, upload.Content);
        AssertBasicAuthorization(upload.Authorization, "alice", "runtime-secret");

        var download = handler.Requests[1];
        Assert.Equal(HttpMethod.Get, download.Method);
        Assert.Equal(request.DownloadUrl, download.Url);
        Assert.Empty(download.Content);
        AssertBasicAuthorization(download.Authorization, "alice", "runtime-secret");
    }

    [Fact]
    public async Task UploadAsync_CreatesRemoteDirectoryChainBeforePut()
    {
        var handler = new CapturingHandler(
        [
            new HttpResponseMessage(HttpStatusCode.Created),
            new HttpResponseMessage(HttpStatusCode.MethodNotAllowed),
            new HttpResponseMessage(HttpStatusCode.NoContent)
        ]);
        using var client = new HttpClient(handler);
        var transport = new WebDavSyncTransport(client);
        var request = new WebDavSyncRequest(
            new Uri("https://dav.example.test/ssh/backups/sync.sshmini"),
            new Uri("https://dav.example.test/ssh/backups/sync.sshmini"),
            "alice",
            "runtime-secret",
            new Uri("https://dav.example.test"),
            "/ssh/backups");

        await transport.UploadAsync(request, new byte[] { 1, 2, 3 }, CancellationToken.None);

        Assert.Equal(3, handler.Requests.Count);
        Assert.Equal("MKCOL", handler.Requests[0].Method.Method);
        Assert.Equal("https://dav.example.test/ssh", handler.Requests[0].Url!.AbsoluteUri);
        Assert.Equal("MKCOL", handler.Requests[1].Method.Method);
        Assert.Equal("https://dav.example.test/ssh/backups", handler.Requests[1].Url!.AbsoluteUri);
        Assert.Equal(HttpMethod.Put, handler.Requests[2].Method);
    }

    [Fact]
    public async Task TestAsync_ProbesBaseEndpointWithOptionsInsteadOfArchiveFile()
    {
        var handler = new CapturingHandler([new HttpResponseMessage(HttpStatusCode.OK)]);
        using var client = new HttpClient(handler);
        var transport = new WebDavSyncTransport(client);
        var request = new WebDavSyncRequest(
            new Uri("https://dav.example.test/ssh/sync.sshmini"),
            new Uri("https://dav.example.test/ssh/sync.sshmini"),
            "alice",
            "runtime-secret",
            new Uri("https://dav.example.test"),
            "/ssh");

        var result = await transport.TestAsync(request, CancellationToken.None);

        Assert.True(result);
        var probe = Assert.Single(handler.Requests);
        Assert.Equal(HttpMethod.Options, probe.Method);
        Assert.Equal("https://dav.example.test/", probe.Url!.AbsoluteUri);
    }

    [Fact]
    public async Task TestAsync_FallsBackToPropfindOnBaseEndpointWhenOptionsFails()
    {
        var handler = new CapturingHandler(
        [
            new HttpResponseMessage(HttpStatusCode.MethodNotAllowed),
            new HttpResponseMessage(HttpStatusCode.OK)
        ]);
        using var client = new HttpClient(handler);
        var transport = new WebDavSyncTransport(client);
        var request = new WebDavSyncRequest(
            new Uri("https://dav.example.test/sync.sshmini"),
            new Uri("https://dav.example.test/sync.sshmini"),
            "alice",
            "runtime-secret",
            new Uri("https://dav.example.test"));

        var result = await transport.TestAsync(request, CancellationToken.None);

        Assert.True(result);
        Assert.Equal("PROPFIND", handler.Requests[1].Method.Method);
        Assert.Equal("https://dav.example.test/", handler.Requests[1].Url!.AbsoluteUri);
    }

    [Fact]
    public async Task DownloadAsync_RejectsAnUnknownLengthPayloadOverTheConfiguredLimit()
    {
        var handler = new CapturingHandler(
        [
            new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new UnknownLengthContent([1, 2, 3, 4, 5])
            }
        ]);
        using var client = new HttpClient(handler);
        var transport = new WebDavSyncTransport(client, maximumDownloadBytes: 4);
        var request = new WebDavSyncRequest(
            new Uri("https://dav.example.test/upload.ssm"),
            new Uri("https://dav.example.test/download.ssm"),
            "alice",
            "runtime-secret");

        await Assert.ThrowsAsync<InvalidDataException>(() => transport.DownloadAsync(request, CancellationToken.None));
    }

    private static void AssertBasicAuthorization(AuthenticationHeaderValue? authorization, string username, string password)
    {
        Assert.NotNull(authorization);
        Assert.Equal("Basic", authorization.Scheme);
        Assert.Equal(Convert.ToBase64String(Encoding.UTF8.GetBytes($"{username}:{password}")), authorization.Parameter);
    }

    private sealed class CapturingHandler : HttpMessageHandler
    {
        private readonly Queue<HttpResponseMessage> _responses;

        public CapturingHandler(IEnumerable<HttpResponseMessage> responses)
        {
            _responses = new Queue<HttpResponseMessage>(responses);
        }

        public List<CapturedRequest> Requests { get; } = [];

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            var content = request.Content is null
                ? []
                : await request.Content.ReadAsByteArrayAsync(cancellationToken);
            Requests.Add(new CapturedRequest(
                request.Method,
                request.RequestUri,
                request.Headers.Authorization,
                request.Content?.Headers.ContentType?.MediaType,
                content));
            return _responses.Dequeue();
        }
    }

    private sealed record CapturedRequest(
        HttpMethod Method,
        Uri? Url,
        AuthenticationHeaderValue? Authorization,
        string? ContentType,
        byte[] Content);

    private sealed class UnknownLengthContent(byte[] content) : HttpContent
    {
        protected override bool TryComputeLength(out long length)
        {
            length = 0;
            return false;
        }

        protected override async Task SerializeToStreamAsync(Stream stream, TransportContext? context)
        {
            await stream.WriteAsync(content);
        }
    }
}
