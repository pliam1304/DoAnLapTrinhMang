#!/usr/bin/env bash
set -euo pipefail
cd "$(dirname "$0")/.."
mkdir -p out
dotnet publish src/QuanLyPhongMay.Client.Wpf -c Release -r win-x64 --self-contained true \
  -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true \
  -p:EnableCompressionInSingleFile=true -p:DebugType=None -p:UseSharedCompilation=false \
  -o out/student-win-x64
(cd out/student-win-x64 && zip -j -0 -FS ../PhongMay-Student-Windows-x64.zip PhongMay.Student.exe)
