#!/bin/sh
set -eu
cd "$(dirname "$0")"
dotnet build Course26.Server.csproj -c Release
project_root="$(dirname "$(dirname "$PWD")")"
export DATA_DIR="${DATA_DIR:-$project_root/data}"
exec dotnet bin/Release/net10.0/Course26.Server.dll
