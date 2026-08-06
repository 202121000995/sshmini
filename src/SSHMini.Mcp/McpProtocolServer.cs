using System.Text.Json;
using System.Text.Json.Serialization;

namespace SSHMini.Mcp;

/// <summary>Line-oriented JSON-RPC endpoint for the MCP tools exposed by SSHMini.</summary>
public sealed class McpProtocolServer
{
    private const string LatestProtocolVersion = "2025-11-25";
    private static readonly HashSet<string> SupportedProtocolVersions =
    [
        "2024-11-05",
        "2025-03-26",
        "2025-06-18",
        LatestProtocolVersion
    ];

    private static readonly JsonSerializerOptions SerializerOptions = new(JsonSerializerDefaults.Web);
    private readonly SshMiniMcpTools _tools;
    private bool _initializeReceived;

    public McpProtocolServer(SshMiniMcpTools tools)
    {
        _tools = tools ?? throw new ArgumentNullException(nameof(tools));
    }

    /// <summary>Handles exactly one JSON-RPC message line and returns one response line when required.</summary>
    public async Task<string?> HandleLineAsync(string line, CancellationToken cancellationToken)
    {
        if (line is null)
        {
            throw new ArgumentNullException(nameof(line));
        }

        JsonDocument document;
        try
        {
            document = JsonDocument.Parse(line);
        }
        catch (JsonException)
        {
            return SerializeError(null, -32700, "Parse error.");
        }

        using (document)
        {
            var request = document.RootElement;
            if (request.ValueKind != JsonValueKind.Object)
            {
                return SerializeError(null, -32600, "Invalid Request.");
            }

            var hasId = request.TryGetProperty("id", out var requestId);
            var hasValidId = HasValidRequestId(requestId, hasId);
            var responseId = hasValidId && hasId ? requestId.Clone() : (JsonElement?)null;
            if (!hasValidId
                || !request.TryGetProperty("jsonrpc", out var version)
                || version.ValueKind != JsonValueKind.String
                || !string.Equals(version.GetString(), "2.0", StringComparison.Ordinal)
                || !request.TryGetProperty("method", out var method)
                || method.ValueKind != JsonValueKind.String
                || string.IsNullOrWhiteSpace(method.GetString()))
            {
                return SerializeError(responseId, -32600, "Invalid Request.");
            }

            var methodName = method.GetString()!;
            if (methodName == "tools/call" && (!hasId || requestId.ValueKind == JsonValueKind.Null))
            {
                return hasId
                    ? SerializeError(null, -32600, "tools/call requires a string or number request id.")
                    : null;
            }

            var parameters = request.TryGetProperty("params", out var suppliedParameters)
                ? suppliedParameters
                : default;

            try
            {
                object? result = methodName switch
                {
                    "initialize" => Initialize(parameters),
                    "notifications/initialized" => Initialized(parameters),
                    "tools/list" => ListTools(parameters),
                    "tools/call" => await CallToolAsync(parameters, cancellationToken).ConfigureAwait(false),
                    _ => throw new JsonRpcException(-32601, "Method not found.")
                };

                return hasId ? SerializeResult(responseId, result) : null;
            }
            catch (JsonRpcException exception)
            {
                return hasId ? SerializeError(responseId, exception.Code, exception.Message) : null;
            }
            catch (OperationCanceledException)
            {
                throw;
            }
            catch (Exception exception)
            {
                await Console.Error.WriteLineAsync($"SSHMini MCP request failed: {exception.GetType().Name}.").ConfigureAwait(false);
                return hasId ? SerializeError(responseId, -32603, "Internal error.") : null;
            }
        }
    }

    private object Initialize(JsonElement parameters)
    {
        EnsureObjectOrMissing(parameters);
        var requestedVersion = GetOptionalString(parameters, "protocolVersion");
        var protocolVersion = requestedVersion is not null && SupportedProtocolVersions.Contains(requestedVersion)
            ? requestedVersion
            : LatestProtocolVersion;
        _initializeReceived = true;

        return new
        {
            protocolVersion,
            capabilities = new { tools = new { listChanged = false } },
            serverInfo = new { name = "sshmini-mcp", version = "1.0.0" }
        };
    }

    private object Initialized(JsonElement parameters)
    {
        EnsureObjectOrMissing(parameters);
        if (!_initializeReceived)
        {
            throw new JsonRpcException(-32600, "Initialize must be called first.");
        }

        return new { };
    }

    private object ListTools(JsonElement parameters)
    {
        EnsureInitialized();
        EnsureObjectOrMissing(parameters);
        return new { tools = McpToolDefinitions.All };
    }

    private async Task<object> CallToolAsync(JsonElement parameters, CancellationToken cancellationToken)
    {
        EnsureInitialized();
        if (parameters.ValueKind != JsonValueKind.Object)
        {
            throw new JsonRpcException(-32602, "Invalid params: tools/call requires an object.");
        }

        var name = GetRequiredString(parameters, "name");
        var arguments = parameters.TryGetProperty("arguments", out var suppliedArguments)
            ? suppliedArguments
            : EmptyObject;
        if (arguments.ValueKind != JsonValueKind.Object)
        {
            throw new JsonRpcException(-32602, "Invalid params: tool arguments must be an object.");
        }

        var result = await _tools.InvokeAsync(name, arguments, cancellationToken).ConfigureAwait(false);
        return new
        {
            content = new[] { new { type = "text", text = JsonSerializer.Serialize(result.Value, SerializerOptions) } },
            isError = result.IsError
        };
    }

    private void EnsureInitialized()
    {
        if (!_initializeReceived)
        {
            throw new JsonRpcException(-32600, "Initialize must be called first.");
        }
    }

    private static void EnsureObjectOrMissing(JsonElement value)
    {
        if (value.ValueKind is not (JsonValueKind.Undefined or JsonValueKind.Object or JsonValueKind.Null))
        {
            throw new JsonRpcException(-32602, "Invalid params: expected an object.");
        }
    }

    private static bool HasValidRequestId(JsonElement id, bool hasId) =>
        !hasId || id.ValueKind is JsonValueKind.String or JsonValueKind.Number or JsonValueKind.Null;

    private static string GetRequiredString(JsonElement value, string name)
    {
        var text = GetOptionalString(value, name);
        if (string.IsNullOrWhiteSpace(text))
        {
            throw new JsonRpcException(-32602, $"Invalid params: {name} is required.");
        }

        return text;
    }

    private static string? GetOptionalString(JsonElement value, string name)
    {
        if (value.ValueKind is JsonValueKind.Undefined or JsonValueKind.Null || !value.TryGetProperty(name, out var property))
        {
            return null;
        }

        if (property.ValueKind != JsonValueKind.String)
        {
            throw new JsonRpcException(-32602, $"Invalid params: {name} must be a string.");
        }

        return property.GetString();
    }

    private static string SerializeResult(JsonElement? id, object? result) =>
        JsonSerializer.Serialize(new JsonRpcResponse(id, result, null), SerializerOptions);

    private static string SerializeError(JsonElement? id, int code, string message) =>
        JsonSerializer.Serialize(new JsonRpcResponse(id, null, new JsonRpcError(code, message)), SerializerOptions);

    private static readonly JsonElement EmptyObject = CreateEmptyObject();

    private static JsonElement CreateEmptyObject()
    {
        using var document = JsonDocument.Parse("{}");
        return document.RootElement.Clone();
    }

    private sealed record JsonRpcResponse(
        JsonElement? Id,
        [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] object? Result,
        [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] JsonRpcError? Error)
    {
        public string Jsonrpc { get; } = "2.0";
    }

    private sealed record JsonRpcError(int Code, string Message);

    private sealed class JsonRpcException(int code, string message) : Exception(message)
    {
        public int Code { get; } = code;
    }
}
