#!/usr/bin/env bash
# 需要 .NET 10 SDK，以及本机已安装的 StArray.ModManager（提供引用用的 dll）
set -e
MANAGER_DIR="${1:-/storage/emulated/0/ADOFAI/ModManager/manager}"
dotnet build src/LevelLoader.csproj -c Release -p:ManagerDir="$MANAGER_DIR"
cp src/bin/Release/net10.0/LevelLoader.dll ./LevelLoader.dll
echo "built: LevelLoader.dll"
