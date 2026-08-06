using SSHMini.Core.Models;

namespace SSHMini.App;

internal sealed record ServerEditorResult(ServerProfile Profile, string? Password);
