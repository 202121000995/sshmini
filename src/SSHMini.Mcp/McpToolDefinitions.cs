using System.Text.Json;

namespace SSHMini.Mcp;

internal static class McpToolDefinitions
{
    public static readonly object[] All =
    [
        new
        {
            name = "list_servers",
            description = "List saved SSHMini servers. Passwords are always redacted.",
            inputSchema = Schema("""{"type":"object","additionalProperties":false}""")
        },
        new
        {
            name = "upsert_server",
            description = "Create a server or update the server identified by id. Omit optional fields to preserve their existing values; pass null to clear them.",
            inputSchema = Schema("""{"type":"object","additionalProperties":false,"required":["name","host","port","username","auth_type"],"properties":{"id":{"type":"string"},"name":{"type":"string"},"host":{"type":"string"},"port":{"type":"integer","minimum":1,"maximum":65535},"username":{"type":"string"},"auth_type":{"type":"string","enum":["private_key","ssh_agent","password"]},"private_key_path":{"type":["string","null"]},"group":{"type":["string","null"]},"remarks":{"type":["string","null"]},"password":{"type":["string","null"],"description":"Stored locally. Never returned by this service."},"proxy_mode":{"type":["string","null"],"enum":["none","system","managed","jump_host",null]},"managed_proxy_id":{"type":["string","null"]},"jump_host_server_id":{"type":["string","null"]}}}""")
        },
        new
        {
            name = "delete_server",
            description = "Delete a saved server by id.",
            inputSchema = Schema("""{"type":"object","additionalProperties":false,"required":["id"],"properties":{"id":{"type":"string"}}}""")
        },
        new
        {
            name = "list_proxies",
            description = "List saved HTTP CONNECT and SOCKS5 proxy endpoints.",
            inputSchema = Schema("""{"type":"object","additionalProperties":false}""")
        },
        new
        {
            name = "upsert_proxy",
            description = "Create a proxy or update the proxy identified by id.",
            inputSchema = Schema("""{"type":"object","additionalProperties":false,"required":["name","type","host","port"],"properties":{"id":{"type":"string"},"name":{"type":"string"},"type":{"type":"string","enum":["http","socks5"]},"host":{"type":"string"},"port":{"type":"integer","minimum":1,"maximum":65535}}}""")
        },
        new
        {
            name = "delete_proxy",
            description = "Delete a saved proxy by id.",
            inputSchema = Schema("""{"type":"object","additionalProperties":false,"required":["id"],"properties":{"id":{"type":"string"}}}""")
        },
        new
        {
            name = "list_quick_commands",
            description = "List global SSHMini quick commands.",
            inputSchema = Schema("""{"type":"object","additionalProperties":false}""")
        },
        new
        {
            name = "upsert_quick_command",
            description = "Create a quick command or update the command identified by id.",
            inputSchema = Schema("""{"type":"object","additionalProperties":false,"required":["name","command"],"properties":{"id":{"type":"string"},"name":{"type":"string"},"command":{"type":"string"},"sort_order":{"type":"integer"}}}""")
        },
        new
        {
            name = "delete_quick_command",
            description = "Delete a quick command by id.",
            inputSchema = Schema("""{"type":"object","additionalProperties":false,"required":["id"],"properties":{"id":{"type":"string"}}}""")
        },
        new
        {
            name = "list_private_keys",
            description = "List private-key file references without reading or returning key material.",
            inputSchema = Schema("""{"type":"object","additionalProperties":false}""")
        },
        new
        {
            name = "add_private_key_file",
            description = "Add a named existing private-key file reference without copying or reading its contents.",
            inputSchema = Schema("""{"type":"object","additionalProperties":false,"required":["name","private_key_path"],"properties":{"name":{"type":"string"},"private_key_path":{"type":"string"}}}""")
        },
        new
        {
            name = "execute_ssh_command",
            description = "Run a non-interactive command on a saved SSH profile. Requires explicit command-execution enablement when starting SSHMini MCP. Password authentication, authenticated proxies, and Shadowsocks are not supported.",
            inputSchema = Schema("""{"type":"object","additionalProperties":false,"required":["server_id","command"],"properties":{"server_id":{"type":"string"},"command":{"type":"string","minLength":1,"maxLength":32768},"timeout_seconds":{"type":"integer","minimum":1,"maximum":300}}}""")
        },
        new
        {
            name = "upload_file",
            description = "Upload one local file through a saved SSH profile. Requires explicit command-execution enablement when starting SSHMini MCP. Password authentication, authenticated proxies, and Shadowsocks are not supported.",
            inputSchema = Schema("""{"type":"object","additionalProperties":false,"required":["server_id","local_path","remote_path"],"properties":{"server_id":{"type":"string"},"local_path":{"type":"string","minLength":1,"maxLength":32768},"remote_path":{"type":"string","minLength":1,"maxLength":32768},"timeout_seconds":{"type":"integer","minimum":1,"maximum":300}}}""")
        },
        new
        {
            name = "download_file",
            description = "Download one remote file through a saved SSH profile. Existing local paths require overwrite=true. Requires explicit command-execution enablement when starting SSHMini MCP. Password authentication, authenticated proxies, and Shadowsocks are not supported.",
            inputSchema = Schema("""{"type":"object","additionalProperties":false,"required":["server_id","local_path","remote_path"],"properties":{"server_id":{"type":"string"},"local_path":{"type":"string","minLength":1,"maxLength":32768},"remote_path":{"type":"string","minLength":1,"maxLength":32768},"overwrite":{"type":"boolean"},"timeout_seconds":{"type":"integer","minimum":1,"maximum":300}}}""")
        }
    ];

    private static JsonElement Schema(string json)
    {
        using var document = JsonDocument.Parse(json);
        return document.RootElement.Clone();
    }
}
