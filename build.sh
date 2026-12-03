#!/usr/bin/env bash
# Build CoinChain without a .NET SDK: Unity's bundled Roslyn (csc.dll) run on the installed .NET runtime,
# referencing the runtime's own assemblies. Output: build/CoinChain.Core.dll, build/Sim.dll (+ runtimeconfig).
# Usage: ./build.sh            (env overrides: DOTNET, CSC, NETCORE_DIR)
set -euo pipefail
cd "$(dirname "$0")"

DOTNET="${DOTNET:-/c/Program Files/dotnet/dotnet.exe}"
if [ -z "${CSC:-}" ]; then
  for v in 6000.3.28f1 6000.6.8f1 6000.4.6f1; do
    c="/c/Program Files/Unity/Hub/Editor/$v/Editor/Data/DotNetSdkRoslyn/csc.dll"
    if [ -f "$c" ]; then CSC="$c"; break; fi
  done
fi
[ -f "${CSC:-}" ] || { echo "csc.dll not found; set CSC=path/to/csc.dll" >&2; exit 1; }

if [ -z "${NETCORE_DIR:-}" ]; then
  NETCORE_DIR="$(ls -d "/c/Program Files/dotnet/shared/Microsoft.NETCore.App/"8.* 2>/dev/null | sort -V | tail -1)"
fi
[ -d "$NETCORE_DIR" ] || { echo "Microsoft.NETCore.App runtime not found; set NETCORE_DIR" >&2; exit 1; }
RTVER="$(basename "$NETCORE_DIR")"

# Every managed assembly of the runtime, skipping the native ones.
REFS=()
for f in "$NETCORE_DIR"/*.dll; do
  b="$(basename "$f")"
  case "$b" in
    clretwrc.dll|clrgc*.dll|clrjit.dll|coreclr.dll|hostpolicy.dll|mscordaccore*.dll|mscordbi.dll|mscorrc.dll|msquic.dll|Microsoft.DiaSymReader.Native*.dll|*.Native.dll) continue ;;
  esac
  REFS+=("-r:$(cygpath -w "$f" 2>/dev/null || echo "$f")")
done

mkdir -p build
COMMON=(-nologo -nostdlib+ -noconfig -optimize+ -deterministic -nullable:disable -warn:4 "${REFS[@]}")

echo "csc: $CSC"
echo "runtime: $RTVER"

# Core: C# 9, no external packages, no UnityEngine - must drop straight into a Unity project.
"$DOTNET" "$CSC" "${COMMON[@]}" -langversion:9 -target:library -out:build/CoinChain.Core.dll Core/*.cs

"$DOTNET" "$CSC" "${COMMON[@]}" -langversion:latest -target:exe -out:build/Sim.dll -r:build/CoinChain.Core.dll Sim/*.cs

cat > build/Sim.runtimeconfig.json <<EOF
{
  "runtimeOptions": {
    "tfm": "net8.0",
    "framework": { "name": "Microsoft.NETCore.App", "version": "$RTVER" },
    "configProperties": {
      "System.GC.Server": true,
      "System.GC.Concurrent": false,
      "System.Runtime.TieredPGO": true
    }
  }
}
EOF
echo "built build/Sim.dll  (run: \"$DOTNET\" build/Sim.dll selftest)"
