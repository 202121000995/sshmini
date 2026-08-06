using Amazon;
using Amazon.Runtime;
using Amazon.S3;
using Amazon.S3.Model;
using SSHMini.Core.Models;

namespace SSHMini.Core.Services;

/// <summary>Creates S3 clients from runtime credentials so transport behavior can be tested independently.</summary>
public interface IS3SyncClientFactory
{
    IAmazonS3 Create(S3SyncRequest request);
}

/// <summary>Creates AWS SDK S3 clients for standard S3 and S3-compatible endpoints.</summary>
public sealed class AwsS3SyncClientFactory : IS3SyncClientFactory
{
    public IAmazonS3 Create(S3SyncRequest request)
    {
        ValidateRequest(request);
        var connection = request.Connection;
        var configuration = new AmazonS3Config
        {
            ForcePathStyle = connection.S3UsePathStyleAddressing
        };

        if (string.IsNullOrWhiteSpace(connection.RemoteEndpoint))
        {
            configuration.RegionEndpoint = RegionEndpoint.GetBySystemName(connection.S3Region);
        }
        else
        {
            configuration.ServiceURL = connection.RemoteEndpoint;
            configuration.AuthenticationRegion = connection.S3Region;
        }

        AWSCredentials credentials = string.IsNullOrWhiteSpace(request.SessionToken)
            ? new BasicAWSCredentials(request.AccessKeyId, request.SecretAccessKey)
            : new SessionAWSCredentials(request.AccessKeyId, request.SecretAccessKey, request.SessionToken);
        return new AmazonS3Client(credentials, configuration);
    }

    internal static void ValidateRequest(S3SyncRequest request)
    {
        ArgumentNullException.ThrowIfNull(request);
        var connection = request.Connection;
        if (connection is null
            || connection.Provider != SyncProvider.S3
            || string.IsNullOrWhiteSpace(connection.S3Bucket)
            || string.IsNullOrWhiteSpace(connection.S3Region)
            || string.IsNullOrWhiteSpace(connection.ObjectKey)
            || (!string.IsNullOrWhiteSpace(connection.RemoteEndpoint) && !IsHttpUrl(connection.RemoteEndpoint))
            || string.IsNullOrWhiteSpace(request.AccessKeyId)
            || string.IsNullOrWhiteSpace(request.SecretAccessKey))
        {
            throw new ArgumentException("An S3 sync request is incomplete or invalid.", nameof(request));
        }
    }

    private static bool IsHttpUrl(string value) =>
        Uri.TryCreate(value, UriKind.Absolute, out var url)
        && (url.Scheme == Uri.UriSchemeHttp || url.Scheme == Uri.UriSchemeHttps);
}

/// <summary>Transfers encrypted sync payloads to S3 without retaining runtime credentials.</summary>
public sealed class S3SyncTransport
{
    private readonly IS3SyncClientFactory _clientFactory;
    private readonly int _maximumDownloadBytes;

    public S3SyncTransport(
        IS3SyncClientFactory clientFactory,
        int maximumDownloadBytes = SyncPayloadReader.DefaultMaximumDownloadBytes)
    {
        _clientFactory = clientFactory ?? throw new ArgumentNullException(nameof(clientFactory));
        SyncPayloadReader.ValidateMaximumLength(maximumDownloadBytes);
        _maximumDownloadBytes = maximumDownloadBytes;
    }

    public async Task UploadAsync(S3SyncRequest request, byte[] encryptedPayload, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(encryptedPayload);
        AwsS3SyncClientFactory.ValidateRequest(request);
        using var client = _clientFactory.Create(request);
        await using var stream = new MemoryStream(encryptedPayload, writable: false);
        var putRequest = new PutObjectRequest
        {
            BucketName = request.Connection.S3Bucket,
            Key = GetObjectKey(request.Connection),
            InputStream = stream,
            ContentType = "application/octet-stream"
        };
        await client.PutObjectAsync(putRequest, cancellationToken).ConfigureAwait(false);
    }

    public async Task<byte[]> DownloadAsync(S3SyncRequest request, CancellationToken cancellationToken)
    {
        AwsS3SyncClientFactory.ValidateRequest(request);
        using var client = _clientFactory.Create(request);
        using var response = await client.GetObjectAsync(
            request.Connection.S3Bucket,
            GetObjectKey(request.Connection),
            cancellationToken).ConfigureAwait(false);
        return await SyncPayloadReader.ReadAllAsync(
            response.ResponseStream,
            response.ContentLength,
            _maximumDownloadBytes,
            cancellationToken).ConfigureAwait(false);
    }

    public async Task<bool> TestAsync(S3SyncRequest request, CancellationToken cancellationToken)
    {
        AwsS3SyncClientFactory.ValidateRequest(request);
        try
        {
            using var client = _clientFactory.Create(request);
            var prefix = GetObjectKeyPrefix(request.Connection);
            var response = await client.ListObjectsV2Async(new ListObjectsV2Request
            {
                BucketName = request.Connection.S3Bucket,
                Prefix = prefix,
                MaxKeys = 1
            }, cancellationToken).ConfigureAwait(false);
            return response.HttpStatusCode is System.Net.HttpStatusCode.OK;
        }
        catch (Exception)
        {
            return false;
        }
    }

    private static string GetObjectKey(SyncRemoteConnection connection)
    {
        var prefix = GetObjectKeyPrefix(connection);
        return string.IsNullOrEmpty(prefix)
            ? connection.ObjectKey
            : $"{prefix.TrimEnd('/')}/{connection.ObjectKey.TrimStart('/')}";
    }

    private static string GetObjectKeyPrefix(SyncRemoteConnection connection) =>
        string.IsNullOrWhiteSpace(connection.RemoteDirectory) ? string.Empty : connection.RemoteDirectory.Trim('/');
}
