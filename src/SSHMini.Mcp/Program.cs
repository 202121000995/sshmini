using System.Text;

namespace SSHMini.Mcp;

internal static class Program
{
    public static async Task<int> Main(string[] args)
    {
        Console.InputEncoding = Encoding.UTF8;
        Console.OutputEncoding = new UTF8Encoding(encoderShouldEmitUTF8Identifier: false);

        try
        {
            var configurationDirectory = ConfigurationDirectoryResolver.Resolve(args);
            var server = new McpProtocolServer(new SshMiniMcpTools(configurationDirectory));
            using var cancellationSource = new CancellationTokenSource();
            Console.CancelKeyPress += (_, eventArgs) =>
            {
                eventArgs.Cancel = true;
                cancellationSource.Cancel();
            };

            while (!cancellationSource.IsCancellationRequested)
            {
                var line = await Console.In.ReadLineAsync(cancellationSource.Token).ConfigureAwait(false);
                if (line is null)
                {
                    break;
                }

                var response = await server.HandleLineAsync(line, cancellationSource.Token).ConfigureAwait(false);
                if (response is not null)
                {
                    await Console.Out.WriteLineAsync(response).ConfigureAwait(false);
                    await Console.Out.FlushAsync(cancellationSource.Token).ConfigureAwait(false);
                }
            }

            return 0;
        }
        catch (OperationCanceledException)
        {
            return 0;
        }
        catch (Exception exception)
        {
            await Console.Error.WriteLineAsync($"SSHMini MCP stopped: {exception.GetType().Name}.").ConfigureAwait(false);
            return 1;
        }
    }
}
