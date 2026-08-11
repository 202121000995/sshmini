# SSHMini

SSHMini is a lightweight, native Avalonia SSH client for Windows and macOS. It uses system OpenSSH in later phases rather than implementing the SSH protocol itself.

## Current Progress

Phase one is implemented:

- Solution projects and Windows/macOS directory policies.
- Server, settings, and quick-command models.
- JSON configuration files with flushed temporary writes, atomic replacement, `.bak` backups, and corrupt-file recovery.
- Minimal Avalonia management workspace with separate server, quick-command, and private-key authentication pages.
- Focused Core tests for validation, search, atomic persistence, recovery, and quick-command safety reminders.
- V1 JSON configuration export/import with version validation, atomic file writes, and duplicate handling for matching host, port, and username.

The macOS PTY foundation is also implemented:

- `forkpty` local-process host with UTF-8 arguments and environment, PTY resize, asynchronous output delivery, and `waitpid` process reaping.
- A small, source-controlled native helper fixes macOS arm64 variadic `ioctl` interoperability. It is compiled locally as a universal `arm64` and `x86_64` dylib.
- A Debug-only `PTY test` window starts `/bin/zsh` for manual validation. The integration test verifies initial size, resize, input, output, child exit, and process cleanup.

The macOS terminal and system SSH startup path are implemented:

- Fixed-size screen buffers, bounded scrollback, primary/alternate screens, UTF-8, ANSI/VT cursor and erase operations, 256-color and basic True Color SGR, OSC titles, and application cursor modes.
- Avalonia direct terminal rendering with batched UI invalidation, resize synchronization, keyboard input, mouse selection, copy, and confirmed multi-line paste.
- System `ssh` lookup, IPv4/IPv6-safe argument arrays, keepalive settings, and one independent PTY-backed terminal window per connection. Passwords, first-host confirmation, and private-key passphrases remain interactive terminal prompts.
- Global quick commands can be assigned to a server, copied, or executed directly in its terminal window. Named private-key file references are managed separately without copying key contents.
- Separate unsigned `osx-arm64` and `osx-x64` `.app` bundles build successfully. Each bundle contains the matching self-contained executable and the universal PTY helper.

System `scp` transfer, settings UI, and unsigned macOS packaging are implemented. A live SSH server is still required for end-to-end login verification.

## Prerequisites

- .NET 10 SDK
- Xcode Command Line Tools on macOS, used only to compile the checked-in PTY helper source
- Windows 10 1809+ LTSC/Enterprise, Windows 11, or Windows Server 2019+ for the future ConPTY terminal implementation
- .NET 10 Desktop Runtime on Windows when using the framework-dependent single-file package. If it is missing, Windows displays the .NET host install prompt with a Microsoft download link.
- macOS Intel or Apple Silicon for macOS builds

## Build And Test

```sh
dotnet restore SSHMini.sln
dotnet build SSHMini.sln --configuration Debug
dotnet test SSHMini.sln --configuration Debug
```

## Run

```sh
dotnet run --project src/SSHMini.App/SSHMini.App.csproj
```

## MCP Service

`SSHMini.Mcp` is a local stdio MCP server for managing the same saved servers, quick commands, and private-key file references as the desktop application. It writes JSON-RPC protocol messages only to standard output; diagnostics go to standard error. Server passwords are persisted in SSHMini's existing `servers.json` format but are always returned as `[redacted]`. Private-key contents are never read or returned.

Remote operations are disabled by default. Add `--enable-command-execution` after `--` when launching with `dotnet run`, or set `SSHMINI_ENABLE_COMMAND_EXECUTION=1`, to expose `execute_ssh_command`, `upload_file`, and `download_file`. These non-interactive tools support saved `private_key` and `ssh_agent` profiles, including unauthenticated macOS system proxies, unauthenticated managed HTTP/SOCKS5 proxies, and jump hosts. Configure the proxy mode on the saved server in SSHMini; the MCP service resolves the same profile settings at call time. It rejects password-authenticated profiles, authenticated network proxies, and Shadowsocks because MCP cannot interactively unlock their credentials. The tools preserve strict host-key checking, bound captured output, and time out after at most 300 seconds. Downloads refuse to replace an existing local file unless `overwrite` is explicitly set to `true`.

Build the MCP project before using a `dotnet run --no-build` development launcher:

```sh
dotnet build src/SSHMini.Mcp/SSHMini.Mcp.csproj
```

Codex `config.toml`:

```toml
[mcp_servers.sshmini]
command = "dotnet"
args = ["run", "--project", "/Users/xqc/Documents/codexx/onessh/src/SSHMini.Mcp/SSHMini.Mcp.csproj", "--no-build", "--no-launch-profile", "--", "--enable-command-execution"]
```

OpenCode `opencode.json`:

```json
{
  "$schema": "https://opencode.ai/config.json",
  "mcp": {
    "sshmini": {
      "type": "local",
      "command": ["dotnet", "run", "--project", "/Users/xqc/Documents/codexx/onessh/src/SSHMini.Mcp/SSHMini.Mcp.csproj", "--no-build", "--no-launch-profile", "--", "--enable-command-execution"]
    }
  }
}
```

After building, either launcher can instead invoke `dotnet /absolute/path/to/SSHMini.Mcp.dll`.

The default locations are the same as the desktop application: `%APPDATA%\SSHMini\` on Windows and `~/Library/Application Support/SSHMini/` on macOS. For a Windows portable installation, launch with `--application-directory <SSHMini application directory>` or set `SSHMINI_APPLICATION_DIRECTORY` so the MCP service sees that installation's `portable.flag`. `--configuration-directory <path>` or `SSHMINI_CONFIGURATION_DIRECTORY` explicitly selects a configuration directory.

## macOS App Bundle

Create separate unsigned applications for Apple Silicon and Intel:

```sh
bash packaging/macos/build-macos-app.sh arm64
bash packaging/macos/build-macos-app.sh x64
```

The resulting `.app` bundles are written to `artifacts/macos/`. Release signing, Hardened Runtime, notarization, and stapling remain release-process work and do not store Apple credentials in this repository.

## Windows Single-File Package

Create the compact `win-x64` package without bundling .NET:

```powershell
powershell -ExecutionPolicy Bypass -File packaging/windows/build-windows-app.ps1
```

The resulting `artifacts/windows/SSHMini-win-x64-framework-single-file/SSHMini.App.exe` is a single executable. It requires the .NET 10 Desktop Runtime, which the .NET host prompts users to install when absent. Windows SSH, SFTP, and SCP use the optional Windows OpenSSH Client feature; install it from Windows Settings if `ssh.exe`, `sftp.exe`, or `scp.exe` is unavailable.

## Configuration Locations

- Windows installed mode: `%APPDATA%\SSHMini\`
- Windows portable mode: `<application directory>\data\` when `portable.flag` is present
- macOS: `~/Library/Application Support/SSHMini/`

Password-authenticated servers store their password as local plaintext in `servers.json`, so it can be viewed and edited in SSHMini. Passwords are not written to macOS Keychain and are never included in configuration exports. File-based private keys remain external references. Text-based private keys are written to `keys/<identity>.key` beneath the application configuration directory with owner read/write permissions; `private-keys.json` stores only the name, source type, and key path.

## Import And Export

Use `导出配置` in the server workspace to create a versioned JSON document with `format` set to `SSHMiniExport`, `version` set to `1`, an `exportedAt` timestamp, servers, quick commands, and an explicit allow-list of non-sensitive settings. Export files are written atomically and retain the previous version as a `.bak` file when replacing an existing export.

Passwords and private-key contents are never exported or imported. Private-key paths may be included, so verify that a referenced key exists after moving a configuration to another machine. `导入配置` validates the document format and version, then lets you skip, overwrite, or keep both for servers with the same host, port, and username.

## Next Phase

Windows ConPTY, Windows credential integration, Windows system SSH/scp, and Windows packaging remain deferred until the macOS V1 workflow is complete.
