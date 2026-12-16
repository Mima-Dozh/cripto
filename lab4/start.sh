#!/bin/sh
set -eu
cd "$(dirname "$0")"
DOTNET_BIN="${DOTNET_BIN:-dotnet}"
"$DOTNET_BIN" build App/Lab4.csproj -c Release
exec "$DOTNET_BIN" App/bin/Release/net10.0/Lab4.dll "$@"
