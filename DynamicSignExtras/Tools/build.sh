#!/usr/bin/env bash
# Builds the demo's models (Blender, the Mod SDK's MwmBuilder) and textures (texconv) into Content.
# The Windows tools run through wine. usage: Tools/build.sh [models [sign key...]|textures|icons]
# HIGHWAY_ART=1: sample highway wording on the faces instead of the vanilla "this side up" mark.
# The icons are rendered from Content by the Mod SDK's SE Icon Studio, whose window opens meanwhile.
set -euo pipefail

HERE="$(cd -- "$(dirname -- "${BASH_SOURCE[0]}")" && pwd -P)"
TEXCONV="${TEXCONV_CMD:-$HERE/../../../Arthur-s-LCD-Mod/Assets/Textures/texconv.exe}"
BUILD="$HERE/build"
STEAM_COMMON="${STEAM_COMMON:-$HOME/.local/share/Steam/steamapps/common}"
MOD_SDK="${MOD_SDK:-$STEAM_COMMON/SpaceEngineersModSDK}"
SE_CONTENT="${SE_CONTENT:-$STEAM_COMMON/SpaceEngineers/Content}"
WHAT="${1:-all}"
KEYS="${*:2}"
export WINEDEBUG=-all
mkdir -p "$BUILD"

models() {
  local pids=() keys=() failed=0
  for key in ${KEYS:-$(cd "$HERE" && python3 -c "import signs; print(*[s.key for s in signs.SIGNS + signs.SMALL_SIGNS])")}; do
    blender -b --factory-startup --python-exit-code 1 -P "$HERE/build_models.py" -- --only "$key" >"$BUILD/$key.log" 2>&1 &
    pids+=($!); keys+=("$key")
  done
  for i in "${!pids[@]}"; do
    if wait "${pids[$i]}"; then
      grep -E '^(BUILT|DONE)' "$BUILD/${keys[$i]}.log"
    else
      failed=1; echo "FAILED ${keys[$i]}: see $BUILD/${keys[$i]}.log" >&2
    fi
  done
  return $failed
}

textures() {
  local out="$HERE/../Content/Textures/DynamicSigns"
  mkdir -p "$out"
  python3 "$HERE/make_textures.py" ${HIGHWAY_ART:+--highway} "$BUILD/textures"
  cd "$BUILD/textures"
  # The PNGs are sRGB already: -srgb keeps their values.
  wine "$TEXCONV" DynamicSign_*_cm.png -nologo -y -f BC7_UNORM_SRGB -srgb -sepalpha >/dev/null 2>&1
  wine "$TEXCONV" DynamicSign_ng.png -nologo -y -f BC7_UNORM >/dev/null 2>&1
  for png in *.png; do
    dds="$(find . -maxdepth 1 -iname "${png%.png}.dds" | head -1)"
    [[ -n "$dds" ]] || { echo "texconv wrote nothing for $png" >&2; return 1; }
    mv -f "$dds" "$out/${png%.png}.dds"
  done
  ls -l "$out"
}

icons() {
  local out="$HERE/../Content/Textures/DynamicSigns/Icons" studio="$BUILD/icon_studio" mod="$BUILD/icon_mod/DynamicSignExtras"
  rm -rf "$studio" "$BUILD/icon_mod"
  mkdir -p "$out" "$studio" "$mod"
  # The studio writes next to its program, and into the mod it renders: both are copies.
  cp --reflink=auto "$MOD_SDK"/Tools/SEIconStudio/SEIconStudio.{exe,pck} "$studio/"
  cp --reflink=auto -r "$HERE"/../Content/{Data,Models,Textures} "$mod/"
  rm -rf "$mod/Textures/DynamicSigns/Icons"
  cp "$HERE/icon_studio/icon_render_overrides.json" "$studio/default_icon_render_overrides.json"
  cat >"$studio/override.cfg" <<CFG
[application]

config/use_custom_user_dir=true
config/custom_user_dir_name="DynamicSignExtrasIcons"

[autoload]

Driver="*Z:$HERE/icon_studio/driver.gd"
CFG
  (cd "$studio" && ICON_SE_CONTENT="Z:$SE_CONTENT/" ICON_MOD_SDK="Z:$MOD_SDK/" ICON_MOD="Z:$mod" \
    timeout "${ICON_TIMEOUT:-300}" wine ./SEIconStudio.exe --rendering-driver vulkan) >"$BUILD/icons.log" 2>&1 ||
    { echo "SE Icon Studio failed: see $BUILD/icons.log" >&2; return 1; }
  for key in $(cd "$HERE" && python3 -c "import signs; print(*[s.key for s in signs.SIGNS])"); do
    cp "$mod/Textures/DynamicSigns/Icons/DynamicSign_$key.dds" "$out/"
  done
  ls -l "$out"
}

case "$WHAT" in
  models) models ;;
  textures) (textures) ;;
  icons) (icons) ;;
  all) models; (textures); (icons) ;;
  *) echo "unknown step: $WHAT" >&2; exit 2 ;;
esac
