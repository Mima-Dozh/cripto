#!/bin/sh
set -eu
case "${1:-}" in
 producer|consumer) ;;
 *) echo 'Usage: ./server/BrokerWorker/start.sh producer|consumer' >&2; exit 1 ;;
esac
cd "$(dirname "$0")"
dotnet build Course26.BrokerWorker.csproj -c Release
exec dotnet bin/Release/net10.0/Course26.BrokerWorker.dll "$1"
