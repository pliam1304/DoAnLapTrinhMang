#!/usr/bin/env bash
set -euo pipefail
cd "$(dirname "$0")/.."
mkdir -p out
stage=$(mktemp -d "$PWD/out/agent.XXXXXX")
trap 'rm -rf "$stage"' EXIT
dotnet publish src/QuanLyPhongMay.Agent/QuanLyPhongMay.Agent.csproj \
  -c Release --no-self-contained -p:UseAppHost=false -p:DebugType=None \
  -o "$stage/client"
cp scripts/lan-agent-windows.ps1 "$stage/client/"
(cd "$stage/client" && zip -9 ../Agent-Windows.zip QuanLyPhongMay.Agent.{dll,deps.json,runtimeconfig.json} QuanLyPhongMay.Common.dll lan-agent-windows.ps1)
mv "$stage/Agent-Windows.zip" out/Agent-Windows.zip
echo "Created $PWD/out/Agent-Windows.zip"
