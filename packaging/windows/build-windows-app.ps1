param(
    [string]$OutputDirectory = "artifacts/windows/SSHMini-win-x64-framework-single-file"
)

$ErrorActionPreference = "Stop"

dotnet publish "src/SSHMini.App/SSHMini.App.csproj" `
    --configuration Release `
    --runtime win-x64 `
    --self-contained false `
    --output $OutputDirectory `
    -p:PublishSingleFile=true `
    -p:IncludeNativeLibrariesForSelfExtract=true `
    -p:DebugType=None `
    -p:DebugSymbols=false
