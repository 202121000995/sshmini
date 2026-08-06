using System.Text.Json;
using System.Text.Json.Serialization;

namespace SSHMini.Core.Services;

/// <summary>Persists JSON files using a flushed temporary file and atomic replacement.</summary>
public sealed class JsonConfigurationStore
{
    private readonly string _configurationDirectory;
    private readonly JsonSerializerOptions _serializerOptions = new()
    {
        WriteIndented = true,
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        Converters = { new JsonStringEnumConverter() }
    };

    public JsonConfigurationStore(string configurationDirectory)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(configurationDirectory);
        _configurationDirectory = configurationDirectory;
    }

    public async Task<ConfigurationReadResult<T>> LoadAsync<T>(
        string fileName,
        Func<T> defaultFactory,
        CancellationToken cancellationToken)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(fileName);
        ArgumentNullException.ThrowIfNull(defaultFactory);

        var path = GetConfigurationPath(fileName);
        if (!File.Exists(path))
        {
            return new ConfigurationReadResult<T>(defaultFactory(), false, null);
        }

        try
        {
            var value = await ReadFileAsync<T>(path, cancellationToken).ConfigureAwait(false);
            return new ConfigurationReadResult<T>(value, false, null);
        }
        catch (JsonException)
        {
            var corruptCopyPath = await PreserveCorruptFileAsync(path, cancellationToken).ConfigureAwait(false);
            var backupPath = path + ".bak";

            if (!File.Exists(backupPath))
            {
                return new ConfigurationReadResult<T>(
                    defaultFactory(),
                    false,
                    $"{fileName} 已损坏，已在 {corruptCopyPath} 保留副本。");
            }

            try
            {
                var backupValue = await ReadFileAsync<T>(backupPath, cancellationToken).ConfigureAwait(false);
                return new ConfigurationReadResult<T>(
                    backupValue,
                    true,
                    $"{fileName} 已损坏，已从备份恢复数据；原文件已保留在 {corruptCopyPath}。");
            }
            catch (JsonException)
            {
                return new ConfigurationReadResult<T>(
                    defaultFactory(),
                    false,
                    $"{fileName} 及其备份均已损坏，原文件已保留在 {corruptCopyPath}。");
            }
        }
    }

    public async Task SaveAsync<T>(string fileName, T value, CancellationToken cancellationToken)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(fileName);
        ArgumentNullException.ThrowIfNull(value);

        var path = GetConfigurationPath(fileName);
        await SaveToPathAsync(path, value, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>
    /// Replaces a set of configuration files as one recoverable operation. Every new file is fully staged
    /// before replacement starts, and any already-replaced files are restored if a later replacement fails.
    /// </summary>
    public async Task SaveManyAsync(IEnumerable<ConfigurationFileWrite> writes, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(writes);
        var transactionId = Guid.NewGuid().ToString("N");
        var pendingWrites = writes.Select(write => CreatePendingWrite(write, transactionId)).ToList();
        if (pendingWrites.Count == 0)
        {
            throw new ArgumentException("At least one configuration file is required.", nameof(writes));
        }

        if (pendingWrites.Select(static write => write.FileName).Distinct(StringComparer.Ordinal).Count() != pendingWrites.Count)
        {
            throw new ArgumentException("A configuration batch cannot contain duplicate file names.", nameof(writes));
        }

        try
        {
            foreach (var write in pendingWrites.Where(static write => write.Existed))
            {
                File.Copy(write.Path, write.OriginalPath, overwrite: false);
            }

            foreach (var write in pendingWrites)
            {
                await WriteFileAsync(write.TemporaryPath, write.Content, cancellationToken).ConfigureAwait(false);
            }

            foreach (var write in pendingWrites)
            {
                ReplaceTemporaryFile(write.TemporaryPath, write.Path, write.Path + ".bak");
                write.Applied = true;
            }
        }
        catch
        {
            var rollbackFailures = new List<Exception>();
            foreach (var write in pendingWrites.Where(static write => write.Applied).Reverse())
            {
                try
                {
                    if (write.Existed)
                    {
                        File.Move(write.OriginalPath, write.Path, overwrite: true);
                    }
                    else if (File.Exists(write.Path))
                    {
                        File.Delete(write.Path);
                    }
                }
                catch (Exception exception)
                {
                    rollbackFailures.Add(exception);
                }
            }

            if (rollbackFailures.Count > 0)
            {
                throw new IOException(
                    "Configuration update failed and one or more files could not be rolled back.",
                    new AggregateException(rollbackFailures));
            }

            throw;
        }
        finally
        {
            foreach (var write in pendingWrites)
            {
                DeleteIfPresent(write.TemporaryPath);
                DeleteIfPresent(write.OriginalPath);
            }
        }
    }

    /// <summary>Writes a JSON file atomically using the store's serializer and replacement policy.</summary>
    public async Task SaveToPathAsync<T>(string path, T value, CancellationToken cancellationToken)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(path);
        ArgumentNullException.ThrowIfNull(value);

        var directory = Path.GetDirectoryName(Path.GetFullPath(path));
        Directory.CreateDirectory(directory!);
        var temporaryPath = path + ".tmp";
        var backupPath = path + ".bak";
        var json = JsonSerializer.SerializeToUtf8Bytes(value, _serializerOptions);

        try
        {
            await WriteFileAsync(temporaryPath, json, cancellationToken).ConfigureAwait(false);
            ReplaceTemporaryFile(temporaryPath, path, backupPath);
        }
        finally
        {
            if (File.Exists(temporaryPath))
            {
                File.Delete(temporaryPath);
            }
        }
    }

    private async Task<T> ReadFileAsync<T>(string path, CancellationToken cancellationToken)
    {
        await using var stream = new FileStream(
            path,
            FileMode.Open,
            FileAccess.Read,
            FileShare.Read,
            bufferSize: 16 * 1024,
            FileOptions.Asynchronous | FileOptions.SequentialScan);

        var value = await JsonSerializer.DeserializeAsync<T>(stream, _serializerOptions, cancellationToken)
            .ConfigureAwait(false);
        return value ?? throw new JsonException($"Configuration file '{Path.GetFileName(path)}' contains null.");
    }

    private PendingWrite CreatePendingWrite(ConfigurationFileWrite write, string transactionId)
    {
        ArgumentNullException.ThrowIfNull(write);
        ArgumentException.ThrowIfNullOrWhiteSpace(write.FileName);
        ArgumentNullException.ThrowIfNull(write.Value);

        var path = GetConfigurationPath(write.FileName);
        var directory = Path.GetDirectoryName(path)!;
        Directory.CreateDirectory(directory);
        return new PendingWrite(
            write.FileName,
            path,
            path + $".{transactionId}.tmp",
            path + $".{transactionId}.original",
            JsonSerializer.SerializeToUtf8Bytes(write.Value, write.Value.GetType(), _serializerOptions),
            File.Exists(path));
    }

    private static async Task WriteFileAsync(string path, byte[] content, CancellationToken cancellationToken)
    {
        await using var stream = new FileStream(
            path,
            FileMode.Create,
            FileAccess.Write,
            FileShare.None,
            bufferSize: 16 * 1024,
            FileOptions.WriteThrough | FileOptions.Asynchronous);
        await stream.WriteAsync(content, cancellationToken).ConfigureAwait(false);
        await stream.FlushAsync(cancellationToken).ConfigureAwait(false);
        stream.Flush(flushToDisk: true);
    }

    private static void ReplaceTemporaryFile(string temporaryPath, string path, string backupPath)
    {
        if (File.Exists(path))
        {
            try
            {
                File.Replace(temporaryPath, path, backupPath, ignoreMetadataErrors: true);
            }
            catch (PlatformNotSupportedException)
            {
                File.Copy(path, backupPath, overwrite: true);
                File.Move(temporaryPath, path, overwrite: true);
            }

            return;
        }

        File.Move(temporaryPath, path);
    }

    private static void DeleteIfPresent(string path)
    {
        if (File.Exists(path))
        {
            File.Delete(path);
        }
    }

    private async Task<string> PreserveCorruptFileAsync(string path, CancellationToken cancellationToken)
    {
        var corruptCopyPath = $"{path}.corrupt.{DateTimeOffset.UtcNow:yyyyMMddHHmmss}.json";
        await using var source = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read);
        await using var destination = new FileStream(corruptCopyPath, FileMode.CreateNew, FileAccess.Write, FileShare.None);
        await source.CopyToAsync(destination, cancellationToken).ConfigureAwait(false);
        await destination.FlushAsync(cancellationToken).ConfigureAwait(false);
        destination.Flush(flushToDisk: true);
        return corruptCopyPath;
    }

    private string GetConfigurationPath(string fileName)
    {
        if (!string.Equals(Path.GetFileName(fileName), fileName, StringComparison.Ordinal))
        {
            throw new ArgumentException("Configuration file names must not include a directory.", nameof(fileName));
        }

        return Path.Combine(_configurationDirectory, fileName);
    }

    private sealed class PendingWrite(
        string fileName,
        string path,
        string temporaryPath,
        string originalPath,
        byte[] content,
        bool existed)
    {
        public string FileName { get; } = fileName;

        public string Path { get; } = path;

        public string TemporaryPath { get; } = temporaryPath;

        public string OriginalPath { get; } = originalPath;

        public byte[] Content { get; } = content;

        public bool Existed { get; } = existed;

        public bool Applied { get; set; }
    }
}

/// <summary>Describes one serialized configuration value in a multi-file write operation.</summary>
public sealed record ConfigurationFileWrite(string FileName, object Value);
