#!/usr/bin/env bash
# Fast compile check of Unity/Assets/Scripts (no Unity launch): Unity's Roslyn against the editor's UnityEngine modules,
# Library/ScriptAssemblies (UGUI, TextMeshPro) and the Core sources. Output goes to a temp dll; exit code = csc's.
# Needs one earlier Unity build (Library/ScriptAssemblies). Usage: Tools/check-unity-scripts.sh
set -euo pipefail
cd "$(dirname "$0")/.."
E="/c/Program Files/Unity/Hub/Editor/6000.3.28f1/Editor/Data"
DOTNET="${DOTNET:-/c/Program Files/dotnet/dotnet.exe}"
CSC="$E/DotNetSdkRoslyn/csc.dll"
REFS=(-r:"$(cygpath -w "$E/NetStandard/ref/2.1.0/netstandard.dll")")
for f in "$E"/Managed/UnityEngine/*.dll; do REFS+=(-r:"$(cygpath -w "$f")"); done
for f in Unity/Library/ScriptAssemblies/UnityEngine.UI.dll Unity/Library/ScriptAssemblies/Unity.TextMeshPro.dll; do REFS+=(-r:"$(cygpath -w "$f")"); done
OUT="${TMPDIR:-/tmp}/cc-unity-check.dll"
"$DOTNET" "$CSC" -nologo -noconfig -nostdlib+ -target:library -langversion:9 -nowarn:0618,0414,0219,0168,0649 -define:UNITY_WEBGL \
  -out:"$(cygpath -w "$OUT")" "${REFS[@]}" Core/*.cs Unity/Assets/Scripts/*.cs
echo "unity scripts: compile OK"
