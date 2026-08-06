using System.Net;
using System.Reflection;
using Amazon.S3;
using Amazon.S3.Model;
using SSHMini.Core.Models;
using SSHMini.Core.Services;

namespace SSHMini.Core.Tests;

public sealed class S3SyncTransportTests
{
    [Fact]
    public async Task TestAsync_ReturnsTrueWhenListObjectsSucceeds_EvenForEmptyPrefix()
    {
        var factory = new FakeFactory();
        var transport = new S3SyncTransport(factory);
        var request = new S3SyncRequest(
            new SyncRemoteConnection
            {
                Provider = SyncProvider.S3,
                S3Bucket = "bucket",
                S3Region = "ap-east-1",
                ObjectKey = "sync.bin",
                RemoteDirectory = "sshmini"
            },
            "access-key",
            "secret-key");

        var result = await transport.TestAsync(request, CancellationToken.None);

        Assert.True(result);
        Assert.Equal("sshmini", factory.LastPrefix);
    }

    [Fact]
    public async Task TestAsync_ReturnsFalseWhenListObjectsThrows()
    {
        var factory = new FakeFactory { ThrowOnList = true };
        var transport = new S3SyncTransport(factory);
        var request = new S3SyncRequest(
            new SyncRemoteConnection
            {
                Provider = SyncProvider.S3,
                S3Bucket = "bucket",
                S3Region = "ap-east-1",
                ObjectKey = "sync.bin"
            },
            "access-key",
            "secret-key");

        var result = await transport.TestAsync(request, CancellationToken.None);

        Assert.False(result);
    }

    public sealed class FakeFactory : IS3SyncClientFactory
    {
        public bool ThrowOnList { get; set; }

        public string? LastPrefix { get; set; }

        public IAmazonS3 Create(S3SyncRequest request)
        {
            var proxy = DispatchProxy.Create<IAmazonS3, S3FakeProxy>();
            ((S3FakeProxy)(object)proxy).Factory = this;
            return proxy;
        }
    }

    public class S3FakeProxy : DispatchProxy
    {
        public FakeFactory? Factory { get; set; }

        protected override object? Invoke(MethodInfo? targetMethod, object?[]? args)
        {
            if (targetMethod?.Name == "Dispose")
            {
                return null;
            }
            if (targetMethod?.Name == "ListObjectsV2Async"
                && args is { Length: 2 }
                && args[0] is ListObjectsV2Request listRequest)
            {
                Factory!.LastPrefix = listRequest.Prefix;
                if (Factory.ThrowOnList)
                {
                    throw new AmazonS3Exception("denied");
                }

                return Task.FromResult(new ListObjectsV2Response
                {
                    HttpStatusCode = HttpStatusCode.OK,
                    KeyCount = 0
                });
            }

            throw new NotImplementedException($"{targetMethod?.Name} is not faked.");
        }
    }
}