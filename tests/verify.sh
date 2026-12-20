#!/usr/bin/env bash
# 地理地图回归，执行 bash tests/verify.sh。
# 前置：Godot mono 控制台 exe（GODOT_EXE 覆盖）。
set -u
cd "$(dirname "$0")/.." || exit 1

GODOT="${GODOT_EXE:-/d/Godot_v4.7.1-stable_mono_win64/Godot_v4.7.1-stable_mono_win64_console.exe}"
DLL=".godot/mono/temp/bin/Debug/world.dll"

[ -x "$GODOT" ] || { echo "❌ Godot 不可执行: $GODOT（用 GODOT_EXE 指定）"; exit 2; }

echo "═══ [1/4] dotnet build -t:Rebuild ═══"
TS_BEFORE=$(stat -c '%Y' "$DLL" 2>/dev/null || echo 0)
if ! dotnet build world.csproj -t:Rebuild -m:1 -p:NuGetAudit=false; then
    echo "❌ 构建失败"; exit 1
fi
TS_AFTER=$(stat -c '%Y' "$DLL" 2>/dev/null || echo 0)
[ "$TS_AFTER" -gt "$TS_BEFORE" ] || { echo "❌ DLL 时间戳未更新（构建静默失败？）"; exit 1; }
echo "✓ DLL 已更新"

echo ""
echo "═══ [2/4] 世界生成：固定样本、不变量与确定性 ═══"
dotnet run --project tests/World.Tests.Local -- --world-regression 2 || exit 1

echo ""
echo "═══ [3/4] 生成、地图库与文明接入 ═══"
dotnet run --project tests/World.Tests.Local -- --suite production || exit 1

echo ""
echo "═══ [4/4] 无头检查 res4 地理地图生成 ═══"
OUT=$(timeout 300 "$GODOT" --headless --path . "res://tests/scenes/WorldGenerationLoadCheck.tscn" 2>&1)
RC=$?
if [ $RC -ne 0 ]; then
    echo "❌ 主世界：退出码 $RC"; echo "$OUT" | tail -20; exit 1
fi
if ! echo "$OUT" | grep -qF "[GEN-CHECK] ok=True"; then
    echo "❌ 主世界：缺少地图生成成功记录"; echo "$OUT" | tail -20; exit 1
fi
BAD=$(echo "$OUT" | grep -cE "Cannot load|SCRIPT ERROR|Invalid script|^  FAIL")
if [ "$BAD" -gt 0 ]; then
    echo "❌ 主世界：$BAD 项错误"; echo "$OUT" | grep -E "Cannot load|SCRIPT ERROR|Invalid script|FAIL" | tail -8; exit 1
fi
echo "✓ 主世界冒烟通过"
if [ "${WORLD_BUILD_PROFILE:-0}" = 1 ]; then
    echo "$OUT" | grep -E '^\[(WORLD-PROFILE|GEN-CHECK)\]'
fi
exit 0
