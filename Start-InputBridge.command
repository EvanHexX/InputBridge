#!/bin/sh
cd -- "$(dirname -- "$0")" || exit 1
if [ -x ./InputBridge ]; then
    exec ./InputBridge "$@"
fi
if command -v dotnet >/dev/null 2>&1; then
    exec dotnet InputBridge.dll "$@"
fi
for dotnet_path in /usr/local/share/dotnet/dotnet /opt/homebrew/bin/dotnet /usr/local/bin/dotnet; do
    if [ -x "$dotnet_path" ]; then
        exec "$dotnet_path" InputBridge.dll "$@"
    fi
done
echo 'InputBridge requires the .NET 10 SDK on macOS.' >&2
exit 1
