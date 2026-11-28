#!/usr/bin/env bash
# Bakes the sign atlas into the textures the mod ships, with texconv (BC7, full mip chain):
#   SignAtlas_cm.dds         colors (sRGB), metalness 0 in alpha
#   SignAtlas_alphamask.dds  coverage (BC4, coverage-preserving mips: bake_alphamask.py)
# from the inputs pack_sign_atlas.py writes to the source folder. On Linux texconv.exe runs through wine.
# Then copies the atlas map and the vanilla templates (the recipes) to the mod's Data/SignAtlas.
#
# usage: Tools/bake_sign_atlas.sh [source folder] [output folder]
#   defaults: Assets/SignAtlas/Source  DynamicFloorPlanSign/Content/Textures/SignAtlas
# texconv: $TEXCONV_CMD, texconv(.exe) on PATH, or the copy in the LCD mod beside this repository.
set -euo pipefail

ROOT="$(cd -- "$(dirname -- "${BASH_SOURCE[0]}")/.." && pwd -P)"
SOURCE="$(cd -- "${1:-$ROOT/Assets/SignAtlas/Source}" && pwd -P)"
OUT="${2:-$ROOT/DynamicFloorPlanSign/Content/Textures/SignAtlas}"
mkdir -p "$OUT"
OUT="$(cd -- "$OUT" && pwd -P)"

if [[ -n "${TEXCONV_CMD:-}" ]]; then
  TEXCONV=("$TEXCONV_CMD")
elif command -v texconv.exe >/dev/null 2>&1; then
  TEXCONV=("$(command -v texconv.exe)")
elif command -v texconv >/dev/null 2>&1; then
  TEXCONV=("$(command -v texconv)")
elif [[ -f "$ROOT/../Arthur-s-LCD-Mod/Assets/Textures/texconv.exe" ]]; then
  TEXCONV=("$ROOT/../Arthur-s-LCD-Mod/Assets/Textures/texconv.exe")
else
  echo "texconv was not found: set TEXCONV_CMD, or put texconv(.exe) on PATH" >&2
  exit 1
fi
if [[ "${TEXCONV[0]}" == *.exe && "$(uname -s)" != MINGW* && "$(uname -s)" != CYGWIN* ]]; then
  TEXCONV=(wine "${TEXCONV[@]}")
  # Wine's own diagnostics (driver probing) are noise here; texconv reports its errors on stdout.
  export WINEDEBUG=-all
  QUIET_STDERR=1
fi

bake() {
  local name="$1" format="$2"
  shift 2
  [[ -f "$SOURCE/$name.png" ]] || { echo "missing $SOURCE/$name.png: run pack_sign_atlas.py first" >&2; exit 1; }
  # texconv gets only a file name (no Unix paths for the Windows parser) and writes next to the input.
  if [[ -n "${QUIET_STDERR:-}" ]]; then
    (cd -- "$SOURCE" && "${TEXCONV[@]}" "$name.png" -nologo -y -f "$format" "$@" >/dev/null 2>/dev/null)
  else
    (cd -- "$SOURCE" && "${TEXCONV[@]}" "$name.png" -nologo -y -f "$format" "$@" >/dev/null)
  fi
  local made
  made="$(ls "$SOURCE/$name".[dD][dD][sS] 2>/dev/null | head -1)"
  [[ -n "$made" ]] || { echo "texconv produced no DDS for $name" >&2; exit 1; }
  mv -f -- "$made" "$OUT/$name.dds"
  echo "baked $OUT/$name.dds ($format)"
}

# The color PNG is already sRGB: -srgb keeps its values (without it texconv converts it as if it were linear).
bake SignAtlas_cm BC7_UNORM_SRGB -srgb
# The alphamask is baked by bake_alphamask.py: BC4 with coverage-preserving mipmaps (texconv's -keepcoverage works on
# alpha only, and the alphamask's coverage is gray).
python3 -I "$ROOT/Tools/bake_alphamask.py" --source "$SOURCE" --map "$ROOT/Assets/SignAtlas/SignAtlas.xml" \
  --out "$OUT/SignAtlas_alphamask.dds"

DATA="$ROOT/DynamicFloorPlanSign/Content/Data/SignAtlas"
mkdir -p "$DATA/Templates"
cp -f "$ROOT/Assets/SignAtlas/SignAtlas.xml" "$DATA/SignAtlas.xml"
rm -f "$DATA/Templates/"*.xml
cp -f "$ROOT/Assets/SignAtlas/Recipes/"*.xml "$DATA/Templates/"
echo "copied the atlas map and $(ls "$DATA/Templates" | wc -l) templates to $DATA"
