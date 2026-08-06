#!/usr/bin/env bash
set -euo pipefail

if [[ $# -ne 1 || ( "$1" != "arm64" && "$1" != "x64" ) ]]; then
  printf 'Usage: %s <arm64|x64>\n' "$0" >&2
  exit 64
fi

architecture="$1"
script_directory="$(cd -- "$(dirname -- "${BASH_SOURCE[0]}")" && pwd)"
root_directory="$(cd -- "$script_directory/../.." && pwd)"
publish_directory="$root_directory/artifacts/macos/publish-$architecture"
app_directory="$root_directory/artifacts/macos/SSHMini-$architecture.app"
contents_directory="$app_directory/Contents"
icon_source="$script_directory/SSHMini.png"
temporary_directory="$(mktemp -d "${TMPDIR:-/tmp}/sshmini-iconset.XXXXXX")"
iconset_directory="$temporary_directory/SSHMini.iconset"
signing_identity="${MACOS_SIGNING_IDENTITY:--}"
build_version="${MACOS_BUILD_VERSION:-$(date -u +%Y%m%d%H%M%S)}"

if [[ ! -f "$icon_source" ]]; then
  printf 'Missing app icon source: %s\n' "$icon_source" >&2
  exit 1
fi

trap 'rm -rf "$temporary_directory"' EXIT

create_icon() {
  local file_name="$1"
  local pixel_size="$2"
  sips -s format png -z "$pixel_size" "$pixel_size" "$icon_source" --out "$iconset_directory/$file_name" >/dev/null
}

dotnet publish "$root_directory/src/SSHMini.App/SSHMini.App.csproj" \
  --configuration Release \
  --runtime "osx-$architecture" \
  --self-contained true \
  --output "$publish_directory"

rm -rf "$app_directory"
mkdir -p "$contents_directory/MacOS" "$contents_directory/Resources"
mkdir "$iconset_directory"
cp -R "$publish_directory/." "$contents_directory/MacOS/"
cp "$root_directory/packaging/macos/Info.plist" "$contents_directory/Info.plist"
/usr/libexec/PlistBuddy -c "Set :CFBundleVersion $build_version" "$contents_directory/Info.plist"
rm -f "$contents_directory/Resources/Assets.car" "$contents_directory/Resources/SSHMini.icns"
create_icon 'icon_16x16.png' 16
create_icon 'icon_16x16@2x.png' 32
create_icon 'icon_32x32.png' 32
create_icon 'icon_32x32@2x.png' 64
create_icon 'icon_128x128.png' 128
create_icon 'icon_128x128@2x.png' 256
create_icon 'icon_256x256.png' 256
create_icon 'icon_256x256@2x.png' 512
create_icon 'icon_512x512.png' 512
create_icon 'icon_512x512@2x.png' 1024
iconutil --convert icns "$iconset_directory" --output "$contents_directory/Resources/AppIcon.icns"
plutil -lint "$contents_directory/Info.plist"
xattr -cr "$app_directory"
if [[ "$signing_identity" == "-" ]]; then
  codesign --force --deep --sign - "$app_directory"
else
  codesign --force --deep --options runtime --timestamp --sign "$signing_identity" "$app_directory"
fi
codesign --verify --deep --strict "$app_directory"
printf 'Created app: %s\n' "$app_directory"
