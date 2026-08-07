using System.Text.Json;
using SSHMini.Mcp;

namespace SSHMini.Mcp.Tests;

public sealed class McpProtocolServerTests
{
    [Fact]
    public async Task ProtocolSmokeTest_InitializesListsToolsAndRedactsPasswords()
    {
        var directory = Path.Combine(Path.GetTempPath(), "SSHMini.Mcp.Tests", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(directory);
        try
        {
            var server = new McpProtocolServer(new SshMiniMcpTools(directory));

            using var initialize = JsonDocument.Parse(await SendAsync(server, """{"jsonrpc":"2.0","id":1,"method":"initialize","params":{"protocolVersion":"2025-03-26","capabilities":{},"clientInfo":{"name":"test","version":"1.0"}}}"""));
            Assert.Equal("2.0", initialize.RootElement.GetProperty("jsonrpc").GetString());
            Assert.Equal("2025-03-26", initialize.RootElement.GetProperty("result").GetProperty("protocolVersion").GetString());

            Assert.Null(await server.HandleLineAsync("""{"jsonrpc":"2.0","method":"notifications/initialized"}""", CancellationToken.None));

            using var tools = JsonDocument.Parse(await SendAsync(server, """{"jsonrpc":"2.0","id":2,"method":"tools/list"}"""));
            var toolNames = tools.RootElement.GetProperty("result").GetProperty("tools").EnumerateArray().Select(tool => tool.GetProperty("name").GetString()).ToList();
            Assert.Contains("upsert_server", toolNames);
            Assert.Contains("list_proxies", toolNames);
            Assert.Contains("upsert_proxy", toolNames);
            Assert.Contains("delete_proxy", toolNames);
            Assert.Contains("add_private_key_file", toolNames);
            Assert.Contains("execute_ssh_command", toolNames);
            Assert.Contains("upload_file", toolNames);
            Assert.Contains("download_file", toolNames);

            using var upsertProxy = JsonDocument.Parse(await SendAsync(server, """{"jsonrpc":"2.0","id":3,"method":"tools/call","params":{"name":"upsert_proxy","arguments":{"name":"Build proxy","type":"socks5","host":"proxy.example.test","port":1080}}}"""));
            var proxy = ReadToolContent(upsertProxy).GetProperty("proxy");
            var proxyId = proxy.GetProperty("id").GetString();
            Assert.NotNull(proxyId);
            Assert.Equal("socks5", proxy.GetProperty("type").GetString());

            using var listedProxies = JsonDocument.Parse(await SendAsync(server, """{"jsonrpc":"2.0","id":4,"method":"tools/call","params":{"name":"list_proxies","arguments":{}}}"""));
            var listedProxy = ReadToolContent(listedProxies).GetProperty("proxies")[0];
            Assert.Equal(["id", "name", "type", "host", "port"], listedProxy.EnumerateObject().Select(property => property.Name).ToArray());
            Assert.Equal("Build proxy", listedProxy.GetProperty("name").GetString());
            Assert.Equal("socks5", listedProxy.GetProperty("type").GetString());

            var proxyIdJson = JsonSerializer.Serialize(proxyId);
            var upsertServerRequest = """{"jsonrpc":"2.0","id":5,"method":"tools/call","params":{"name":"upsert_server","arguments":{"name":"Production","host":"ssh.example.test","port":22,"username":"root","auth_type":"password","password":"not-a-secret-to-return","proxy_mode":"managed","managed_proxy_id": """ + proxyIdJson + """}}}""";
            using var upsert = JsonDocument.Parse(await SendAsync(server, upsertServerRequest));
            var serverId = ReadToolContent(upsert).GetProperty("server").GetProperty("id").GetString();
            Assert.NotNull(serverId);
            Assert.Equal("managed", ReadToolContent(upsert).GetProperty("server").GetProperty("proxyMode").GetString());
            Assert.Equal(proxyId, ReadToolContent(upsert).GetProperty("server").GetProperty("managedProxyId").GetString());
            Assert.Equal(JsonValueKind.Null, ReadToolContent(upsert).GetProperty("server").GetProperty("jumpHostServerId").ValueKind);

            using var listed = JsonDocument.Parse(await SendAsync(server, """{"jsonrpc":"2.0","id":6,"method":"tools/call","params":{"name":"list_servers","arguments":{}}}"""));
            var content = ReadToolContent(listed);
            var listedServer = content.GetProperty("servers")[0];
            Assert.Equal("[redacted]", listedServer.GetProperty("password").GetString());
            Assert.Equal("managed", listedServer.GetProperty("proxyMode").GetString());
            Assert.Equal(proxyId, listedServer.GetProperty("managedProxyId").GetString());
            Assert.DoesNotContain("not-a-secret-to-return", listed.RootElement.GetRawText(), StringComparison.Ordinal);

            var persisted = await File.ReadAllTextAsync(Path.Combine(directory, "servers.json"));
            Assert.Contains("not-a-secret-to-return", persisted, StringComparison.Ordinal);
            Assert.Contains("managedProxyId", persisted, StringComparison.Ordinal);
            Assert.Contains(proxyId, persisted, StringComparison.Ordinal);

            using var unknown = JsonDocument.Parse(await SendAsync(server, """{"jsonrpc":"2.0","id":7,"method":"not/a/method"}"""));
            Assert.Equal(-32601, unknown.RootElement.GetProperty("error").GetProperty("code").GetInt32());
            Assert.False(unknown.RootElement.TryGetProperty("result", out _));

            using var malformed = JsonDocument.Parse(await SendAsync(server, "{"));
            Assert.Equal(-32700, malformed.RootElement.GetProperty("error").GetProperty("code").GetInt32());
            Assert.False(malformed.RootElement.TryGetProperty("result", out _));
        }
        finally
        {
            Directory.Delete(directory, recursive: true);
        }
    }

    [Fact]
    public async Task AddPrivateKeyFile_DoesNotReadOrReturnKeyMaterial()
    {
        var directory = Path.Combine(Path.GetTempPath(), "SSHMini.Mcp.Tests", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(directory);
        var keyPath = Path.Combine(directory, "id_test");
        await File.WriteAllTextAsync(keyPath, "private-key-material");
        try
        {
            var server = new McpProtocolServer(new SshMiniMcpTools(directory));
            await SendAsync(server, """{"jsonrpc":"2.0","id":1,"method":"initialize","params":{}}""");

            var keyPathJson = JsonSerializer.Serialize(keyPath);
            var request = """{"jsonrpc":"2.0","id":2,"method":"tools/call","params":{"name":"add_private_key_file","arguments":{"name":"test key","private_key_path": """ + keyPathJson + """}}}""";
            using var added = JsonDocument.Parse(await SendAsync(server, request));
            Assert.DoesNotContain("private-key-material", added.RootElement.GetRawText(), StringComparison.Ordinal);

            var upsertServerRequest = """{"jsonrpc":"2.0","id":3,"method":"tools/call","params":{"name":"upsert_server","arguments":{"name":"Key server","host":"key.example.test","port":22,"username":"root","auth_type":"private_key","private_key_path": """ + keyPathJson + """}}}""";
            using var upsertServer = JsonDocument.Parse(await SendAsync(server, upsertServerRequest));
            Assert.DoesNotContain("private-key-material", upsertServer.RootElement.GetRawText(), StringComparison.Ordinal);

            using var listed = JsonDocument.Parse(await SendAsync(server, """{"jsonrpc":"2.0","id":4,"method":"tools/call","params":{"name":"list_private_keys","arguments":{}}}"""));
            Assert.DoesNotContain("private-key-material", listed.RootElement.GetRawText(), StringComparison.Ordinal);
            Assert.Equal("file", ReadToolContent(listed).GetProperty("privateKeys")[0].GetProperty("sourceType").GetString());

            using var listedServers = JsonDocument.Parse(await SendAsync(server, """{"jsonrpc":"2.0","id":5,"method":"tools/call","params":{"name":"list_servers","arguments":{}}}"""));
            Assert.DoesNotContain("private-key-material", listedServers.RootElement.GetRawText(), StringComparison.Ordinal);
        }
        finally
        {
            Directory.Delete(directory, recursive: true);
        }
    }

    [Fact]
    public async Task ToolsCallWithoutRequestId_DoesNotExecuteTheTool()
    {
        var directory = Path.Combine(Path.GetTempPath(), "SSHMini.Mcp.Tests", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(directory);
        try
        {
            var server = new McpProtocolServer(new SshMiniMcpTools(directory));
            await SendAsync(server, """{"jsonrpc":"2.0","id":1,"method":"initialize","params":{}}""");

            var notification = """{"jsonrpc":"2.0","method":"tools/call","params":{"name":"upsert_server","arguments":{"name":"Production","host":"ssh.example.test","port":22,"username":"root","auth_type":"ssh_agent"}}}""";
            Assert.Null(await server.HandleLineAsync(notification, CancellationToken.None));
            Assert.False(File.Exists(Path.Combine(directory, "servers.json")));

            using var nullId = JsonDocument.Parse(await SendAsync(server, notification.Replace("\"method\"", "\"id\":null,\"method\"", StringComparison.Ordinal)));
            Assert.Equal(-32600, nullId.RootElement.GetProperty("error").GetProperty("code").GetInt32());
            Assert.False(File.Exists(Path.Combine(directory, "servers.json")));
        }
        finally
        {
            Directory.Delete(directory, recursive: true);
        }
    }

    [Fact]
    public async Task ExecuteSshCommand_UsesSavedPrivateKeyAndReturnsBoundedProcessResult()
    {
        var directory = Path.Combine(Path.GetTempPath(), "SSHMini.Mcp.Tests", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(directory);
        var keyPath = Path.Combine(directory, "id_test");
        await File.WriteAllTextAsync(keyPath, "private-key-material");
        try
        {
            var executor = new RecordingRemoteSshExecutor(new RemoteSshExecutionResult(0, false, "Linux\n", string.Empty, false, false));
            var server = new McpProtocolServer(new SshMiniMcpTools(directory, executor, commandExecutionEnabled: true));
            await SendAsync(server, """{"jsonrpc":"2.0","id":1,"method":"initialize","params":{}}""");

            var keyPathJson = JsonSerializer.Serialize(keyPath);
            var upsertRequest = """{"jsonrpc":"2.0","id":2,"method":"tools/call","params":{"name":"upsert_server","arguments":{"name":"Key server","host":"key.example.test","port":22,"username":"root","auth_type":"private_key","private_key_path": """ + keyPathJson + """}}}""";
            using var upsert = JsonDocument.Parse(await SendAsync(server, upsertRequest));
            var serverId = ReadToolContent(upsert).GetProperty("server").GetProperty("id").GetString();
            Assert.NotNull(serverId);

            var request = """{"jsonrpc":"2.0","id":3,"method":"tools/call","params":{"name":"execute_ssh_command","arguments":{"server_id": """ + JsonSerializer.Serialize(serverId) + """, "command":"uname -s","timeout_seconds":4}}}""";
            using var executed = JsonDocument.Parse(await SendAsync(server, request));
            var result = ReadToolContent(executed);

            Assert.False(executed.RootElement.GetProperty("result").GetProperty("isError").GetBoolean());
            Assert.Equal(serverId, result.GetProperty("serverId").GetString());
            Assert.Equal(0, result.GetProperty("exitCode").GetInt32());
            Assert.Equal("Linux\n", result.GetProperty("stdout").GetString());
            var invocation = Assert.Single(executor.Invocations);
            Assert.Equal(TimeSpan.FromSeconds(4), invocation.Timeout);
            Assert.Equal("uname -s", invocation.Command.Arguments[^1]);
            Assert.Contains("BatchMode=yes", invocation.Command.Arguments);
            Assert.Contains("IdentitiesOnly=yes", invocation.Command.Arguments);
            Assert.Contains(keyPath, invocation.Command.Arguments);
        }
        finally
        {
            Directory.Delete(directory, recursive: true);
        }
    }

    [Fact]
    public async Task ExecuteSshCommand_RejectsPasswordProfilesAndDoesNotStartAProcess()
    {
        var directory = Path.Combine(Path.GetTempPath(), "SSHMini.Mcp.Tests", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(directory);
        try
        {
            var executor = new RecordingRemoteSshExecutor(new RemoteSshExecutionResult(0, false, string.Empty, string.Empty, false, false));
            var server = new McpProtocolServer(new SshMiniMcpTools(directory, executor, commandExecutionEnabled: true));
            await SendAsync(server, """{"jsonrpc":"2.0","id":1,"method":"initialize","params":{}}""");
            using var upsert = JsonDocument.Parse(await SendAsync(server, """{"jsonrpc":"2.0","id":2,"method":"tools/call","params":{"name":"upsert_server","arguments":{"name":"Password server","host":"password.example.test","port":22,"username":"root","auth_type":"password","password":"stored-only"}}}"""));
            var serverId = ReadToolContent(upsert).GetProperty("server").GetProperty("id").GetString();
            Assert.NotNull(serverId);

            var request = """{"jsonrpc":"2.0","id":3,"method":"tools/call","params":{"name":"execute_ssh_command","arguments":{"server_id": """ + JsonSerializer.Serialize(serverId) + """, "command":"hostname"}}}""";
            using var executed = JsonDocument.Parse(await SendAsync(server, request));

            Assert.True(executed.RootElement.GetProperty("result").GetProperty("isError").GetBoolean());
            Assert.Contains("Password-authenticated", ReadToolContent(executed).GetProperty("error").GetString());
            Assert.Empty(executor.Invocations);
        }
        finally
        {
            Directory.Delete(directory, recursive: true);
        }
    }

    [Fact]
    public async Task ExecuteSshCommand_UsesConfiguredManagedSocks5Proxy()
    {
        var directory = Path.Combine(Path.GetTempPath(), "SSHMini.Mcp.Tests", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(directory);
        var keyPath = Path.Combine(directory, "id_test");
        await File.WriteAllTextAsync(keyPath, "private-key-material");
        try
        {
            var executor = new RecordingRemoteSshExecutor(new RemoteSshExecutionResult(0, false, string.Empty, string.Empty, false, false));
            var server = new McpProtocolServer(new SshMiniMcpTools(directory, executor, commandExecutionEnabled: true));
            await SendAsync(server, """{"jsonrpc":"2.0","id":1,"method":"initialize","params":{}}""");

            using var proxyResponse = JsonDocument.Parse(await SendAsync(server, """{"jsonrpc":"2.0","id":2,"method":"tools/call","params":{"name":"upsert_proxy","arguments":{"name":"Local SOCKS","type":"socks5","host":"127.0.0.1","port":7890}}}"""));
            var proxyId = ReadToolContent(proxyResponse).GetProperty("proxy").GetProperty("id").GetString();
            Assert.NotNull(proxyId);
            var serverRequest = """{"jsonrpc":"2.0","id":3,"method":"tools/call","params":{"name":"upsert_server","arguments":{"name":"Proxy server","host":"target.example.test","port":22,"username":"root","auth_type":"private_key","private_key_path": """ + JsonSerializer.Serialize(keyPath) + """, "proxy_mode":"managed","managed_proxy_id": """ + JsonSerializer.Serialize(proxyId) + """}}}""";
            using var serverResponse = JsonDocument.Parse(await SendAsync(server, serverRequest));
            var serverId = ReadToolContent(serverResponse).GetProperty("server").GetProperty("id").GetString();
            Assert.NotNull(serverId);

            var request = """{"jsonrpc":"2.0","id":4,"method":"tools/call","params":{"name":"execute_ssh_command","arguments":{"server_id": """ + JsonSerializer.Serialize(serverId) + """, "command":"hostname"}}}""";
            using var executed = JsonDocument.Parse(await SendAsync(server, request));

            Assert.False(executed.RootElement.GetProperty("result").GetProperty("isError").GetBoolean());
            var invocation = Assert.Single(executor.Invocations);
            Assert.Contains("ProxyCommand=nc -X 5 -x 127.0.0.1:7890 %h %p", invocation.Command.Arguments);
        }
        finally
        {
            Directory.Delete(directory, recursive: true);
        }
    }

    [Fact]
    public async Task ExecuteSshCommand_IsDisabledUnlessExplicitlyEnabled()
    {
        var directory = Path.Combine(Path.GetTempPath(), "SSHMini.Mcp.Tests", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(directory);
        try
        {
            var server = new McpProtocolServer(new SshMiniMcpTools(directory));
            await SendAsync(server, """{"jsonrpc":"2.0","id":1,"method":"initialize","params":{}}""");

            using var executed = JsonDocument.Parse(await SendAsync(server, """{"jsonrpc":"2.0","id":2,"method":"tools/call","params":{"name":"execute_ssh_command","arguments":{"server_id":"unknown","command":"hostname"}}}"""));

            Assert.True(executed.RootElement.GetProperty("result").GetProperty("isError").GetBoolean());
            Assert.Contains("disabled", ReadToolContent(executed).GetProperty("error").GetString(), StringComparison.OrdinalIgnoreCase);
        }
        finally
        {
            Directory.Delete(directory, recursive: true);
        }
    }

    [Fact]
    public async Task UploadFile_UsesSavedPrivateKeyAndReturnsTransferResult()
    {
        var directory = Path.Combine(Path.GetTempPath(), "SSHMini.Mcp.Tests", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(directory);
        var keyPath = Path.Combine(directory, "id_test");
        var localPath = Path.Combine(directory, "upload.txt");
        await File.WriteAllTextAsync(keyPath, "private-key-material");
        await File.WriteAllTextAsync(localPath, "upload-content");
        try
        {
            var executor = new RecordingRemoteSshExecutor(new RemoteSshExecutionResult(0, false, string.Empty, string.Empty, false, false));
            var server = new McpProtocolServer(new SshMiniMcpTools(directory, executor, commandExecutionEnabled: true));
            await SendAsync(server, """{"jsonrpc":"2.0","id":1,"method":"initialize","params":{}}""");

            var upsertRequest = """{"jsonrpc":"2.0","id":2,"method":"tools/call","params":{"name":"upsert_server","arguments":{"name":"Key server","host":"files.example.test","port":22,"username":"root","auth_type":"private_key","private_key_path": """ + JsonSerializer.Serialize(keyPath) + """}}}""";
            using var upsert = JsonDocument.Parse(await SendAsync(server, upsertRequest));
            var serverId = ReadToolContent(upsert).GetProperty("server").GetProperty("id").GetString();
            Assert.NotNull(serverId);

            var request = """{"jsonrpc":"2.0","id":3,"method":"tools/call","params":{"name":"upload_file","arguments":{"server_id": """ + JsonSerializer.Serialize(serverId) + """, "local_path": """ + JsonSerializer.Serialize(localPath) + """, "remote_path":"/tmp/upload.txt","timeout_seconds":4}}}""";
            using var uploaded = JsonDocument.Parse(await SendAsync(server, request));
            var result = ReadToolContent(uploaded);

            Assert.False(uploaded.RootElement.GetProperty("result").GetProperty("isError").GetBoolean());
            Assert.Equal("upload", result.GetProperty("direction").GetString());
            Assert.Equal(Path.GetFullPath(localPath), result.GetProperty("localPath").GetString());
            var invocation = Assert.Single(executor.Invocations);
            Assert.Equal(TimeSpan.FromSeconds(4), invocation.Timeout);
            Assert.Equal(Path.GetFullPath(localPath), invocation.Command.Arguments[^2]);
            Assert.Equal("root@files.example.test:/tmp/upload.txt", invocation.Command.Arguments[^1]);
            Assert.Contains("StrictHostKeyChecking=yes", invocation.Command.Arguments);
            Assert.Contains("IdentitiesOnly=yes", invocation.Command.Arguments);
        }
        finally
        {
            Directory.Delete(directory, recursive: true);
        }
    }

    [Fact]
    public async Task DownloadFile_RequiresExplicitOverwrite()
    {
        var directory = Path.Combine(Path.GetTempPath(), "SSHMini.Mcp.Tests", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(directory);
        var keyPath = Path.Combine(directory, "id_test");
        var localPath = Path.Combine(directory, "download.txt");
        await File.WriteAllTextAsync(keyPath, "private-key-material");
        await File.WriteAllTextAsync(localPath, "existing-content");
        try
        {
            var executor = new RecordingRemoteSshExecutor(new RemoteSshExecutionResult(0, false, string.Empty, string.Empty, false, false));
            var server = new McpProtocolServer(new SshMiniMcpTools(directory, executor, commandExecutionEnabled: true));
            await SendAsync(server, """{"jsonrpc":"2.0","id":1,"method":"initialize","params":{}}""");

            var upsertRequest = """{"jsonrpc":"2.0","id":2,"method":"tools/call","params":{"name":"upsert_server","arguments":{"name":"Key server","host":"files.example.test","port":22,"username":"root","auth_type":"private_key","private_key_path": """ + JsonSerializer.Serialize(keyPath) + """}}}""";
            using var upsert = JsonDocument.Parse(await SendAsync(server, upsertRequest));
            var serverId = ReadToolContent(upsert).GetProperty("server").GetProperty("id").GetString();
            Assert.NotNull(serverId);

            var request = """{"jsonrpc":"2.0","id":3,"method":"tools/call","params":{"name":"download_file","arguments":{"server_id": """ + JsonSerializer.Serialize(serverId) + """, "local_path": """ + JsonSerializer.Serialize(localPath) + """, "remote_path":"/tmp/download.txt"}}}""";
            using var downloaded = JsonDocument.Parse(await SendAsync(server, request));

            Assert.True(downloaded.RootElement.GetProperty("result").GetProperty("isError").GetBoolean());
            Assert.Contains("overwrite=true", ReadToolContent(downloaded).GetProperty("error").GetString());
            Assert.Empty(executor.Invocations);
        }
        finally
        {
            Directory.Delete(directory, recursive: true);
        }
    }

    private static async Task<string> SendAsync(McpProtocolServer server, string message)
    {
        var response = await server.HandleLineAsync(message, CancellationToken.None);
        return Assert.IsType<string>(response);
    }

    private static JsonElement ReadToolContent(JsonDocument response)
    {
        var text = response.RootElement.GetProperty("result").GetProperty("content")[0].GetProperty("text").GetString();
        using var content = JsonDocument.Parse(Assert.IsType<string>(text));
        return content.RootElement.Clone();
    }

    private sealed class RecordingRemoteSshExecutor(RemoteSshExecutionResult result) : IRemoteSshExecutor
    {
        public List<(SSHMini.Core.Services.SshLaunchCommand Command, TimeSpan Timeout)> Invocations { get; } = [];

        public Task<RemoteSshExecutionResult> ExecuteAsync(
            SSHMini.Core.Services.SshLaunchCommand command,
            TimeSpan timeout,
            CancellationToken cancellationToken)
        {
            Invocations.Add((command, timeout));
            return Task.FromResult(result);
        }
    }
}
