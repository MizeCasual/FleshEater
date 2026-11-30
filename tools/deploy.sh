#!/usr/bin/env bash
# 构建 + 部署 FleshEater 到 SPT 客户端插件目录。
# 用法：bash tools/deploy.sh [GAME_DIR]
set -euo pipefail

HERE="$(cd "$(dirname "${BASH_SOURCE[0]}")/.." && pwd)"
GAME_DIR="${1:-C:/baidunetdiskdownload/TAKEFU}"
DOTNET="C:/Users/Obito/dotnet-sdk/dotnet.exe"
TARGET="$GAME_DIR/BepInEx/plugins/FleshEater"

echo "[1/3] 构建"
"$DOTNET" build "$HERE/FleshEater.csproj" -c Release -p:GameDir="$GAME_DIR"

echo "[2/3] 部署到 $TARGET"
mkdir -p "$TARGET"
cp -f "$HERE/bin/Release/FleshEater.dll" "$TARGET/FleshEater.dll"
# 万一存在旧版 pdb 一并更新，便于看堆栈
if [ -f "$HERE/bin/Release/FleshEater.pdb" ]; then
  cp -f "$HERE/bin/Release/FleshEater.pdb" "$TARGET/FleshEater.pdb"
fi

echo "[3/3] 完成"
ls -l "$TARGET"
