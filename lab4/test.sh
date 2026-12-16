#!/bin/sh
set -eu
cd "$(dirname "$0")"
DOTNET_BIN="${DOTNET_BIN:-dotnet}"
"$DOTNET_BIN" build Tests/Lab4.Tests.csproj -c Release
"$DOTNET_BIN" Tests/bin/Release/net10.0/Lab4.Tests.dll
"$DOTNET_BIN" App/bin/Release/net10.0/Lab4.dll dh-demo all
