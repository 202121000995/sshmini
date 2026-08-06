namespace SSHMini.Core.Services;

/// <summary>Reads a bounded remote sync payload into memory after validating any declared length.</summary>
internal static class SyncPayloadReader
{
    internal const int DefaultMaximumDownloadBytes = 64 * 1024 * 1024;

    internal static void ValidateMaximumLength(int maximumDownloadBytes)
    {
        if (maximumDownloadBytes <= 0)
        {
            throw new ArgumentOutOfRangeException(nameof(maximumDownloadBytes));
        }
    }

    internal static async Task<byte[]> ReadAllAsync(
        Stream source,
        long? declaredLength,
        int maximumDownloadBytes,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(source);
        ValidateMaximumLength(maximumDownloadBytes);
        if (declaredLength is > 0 && declaredLength > maximumDownloadBytes)
        {
            throw new InvalidDataException("The remote sync payload exceeds the download size limit.");
        }

        var capacity = declaredLength is > 0
            ? (int)Math.Min(declaredLength.Value, maximumDownloadBytes)
            : 0;
        using var output = new MemoryStream(capacity);
        var bufferLength = maximumDownloadBytes >= 80 * 1024 ? 80 * 1024 : maximumDownloadBytes + 1;
        var buffer = new byte[bufferLength];
        var total = 0;
        while (true)
        {
            var remaining = maximumDownloadBytes - total;
            var readLength = remaining < buffer.Length ? remaining + 1 : buffer.Length;
            var read = await source.ReadAsync(buffer.AsMemory(0, readLength), cancellationToken).ConfigureAwait(false);
            if (read == 0)
            {
                return output.ToArray();
            }

            if (read > maximumDownloadBytes - total)
            {
                throw new InvalidDataException("The remote sync payload exceeds the download size limit.");
            }

            await output.WriteAsync(buffer.AsMemory(0, read), cancellationToken).ConfigureAwait(false);
            total += read;
        }
    }
}
