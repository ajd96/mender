#!/usr/bin/env bash
# Runs the same checks as CI: strict build, tests and the Native AOT smoke test.
set -euo pipefail
cd "$(dirname "$0")"

dotnet restore
dotnet build --no-restore -c Release -p:Hl7StrictBuild=true
dotnet test --no-build -c Release
dotnet publish samples/AotSmoke -c Release -o artifacts/aot
./artifacts/aot/AotSmoke
