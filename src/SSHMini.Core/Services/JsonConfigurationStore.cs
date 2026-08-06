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
            await using (var stream = new FileStream(
                temporaryPath,
                FileMode.Create,
                FileAccess.Write,
                FileShare.None,
                bufferSize: 16 * 1024,
                FileOptions.WriteThrough | FileOptions.Asynchronous))
            {
                await stream.WriteAsync(json, cancellationToken).ConfigureAwait(false);
                await stream.FlushAsync(cancellationToken).ConfigureAwait(false);
                stream.Flush(flushToDisk: true);
            }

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
            }
            else
            {
                File.Move(temporaryPath, path);
            }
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
}
