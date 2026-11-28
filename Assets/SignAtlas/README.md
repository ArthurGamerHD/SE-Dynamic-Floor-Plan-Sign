# Sign atlas

Everything the sign editor draws comes from one texture: sign bases, icons and the sign font.

| File | What it holds |
|---|---|
| `SignAtlas.png` | The texture. Color sprites (plates, sign bases) keep their colors. Mask sprites (icons, band shapes, font glyphs) are white, with their coverage in alpha, and get tinted when drawn. |
| `SignAtlas.xml` | The map. Each `<Sprite>` has a name, a kind (`Color` or `Mask`) and a box. Each `<Font>` lists its glyphs: box, advance and bearing. Every glyph cell is `lineHeight` tall. |
| `Recipes/*.xml` | One recipe per vanilla warning sign. It rebuilds the sign from atlas sprites, solid boxes and text (see `Tools/compose_sign.py`). |
| `OFL-NunitoSans.txt` | The license of Nunito Sans, the font the glyphs are rendered from. |

## Source folder (local, not in git)

`Source/` holds the inputs and the intermediate files. It is ignored by git and can be rebuilt with the steps below.

| Folder | What it holds |
|---|---|
| `WarningSigns/`, `WarningSignsEaster/` | The vanilla signs, split out of the game's atlases. |
| `Bases/` | The shared bases and band masks. |
| `Bases/Signs/` | Per-sign bases, with the text and icons erased. |
| `Icons/` | The pictograms. |
| `Fonts/SignBold/` | `NunitoSans.ttf`, the font, and its rendered page. |
| `FloorPlan/` | The floor plan sign's marker pieces (chevron, arrow, brackets), cut from `WarningSignsEaster`. |
| `Catalog/` | The former floor plan icon catalog's symbols, cut from the vanilla atlases (`names.json`: their English names). |
| `Compare/` | Vanilla-versus-ours comparison sheets. |

## Rebuilding

All commands run from the repository root. Python needs Pillow, numpy and scipy.

1. Split the vanilla signs out of the game:

   ```sh
   python3 Tools/split_sign_atlas.py --content <SpaceEngineers/Content> --atlas WarningSigns_cm \
       --out Assets/SignAtlas/Source/WarningSigns
   ```

   Run it again with `--atlas WarningSignsEaster_cm` and `--out Assets/SignAtlas/Source/WarningSignsEaster`.
2. Make the shared bases. The exact commands are in the `usage` lines of each script.
   - `Tools/extract_sign_base.py` builds the yellow bases.
   - `Tools/make_chamfer_mask.py` builds the band and panel masks.
   - The white plates come from the same scripts.
3. Extract the yellow signs' icons:

   ```sh
   python3 Tools/extract_sign_icon.py --out Assets/SignAtlas/Source/Icons \
       Assets/SignAtlas/Source/WarningSigns/LargeWarningSign{8..13}.png \
       Assets/SignAtlas/Source/WarningSignsEaster/LargeWarningSign{14,15,Easter9,Easter10,Easter13}.png
   ```

4. Render the font:

   ```sh
   python3 Tools/make_font_atlas.py --font Assets/SignAtlas/Source/Fonts/SignBold/NunitoSans.ttf \
       --weight 900 --name SignBold --out Assets/SignAtlas/Source/Fonts/SignBold
   ```

5. Write the recipes. This also cuts the remaining icons and the per-sign bases.

   ```sh
   python3 Tools/make_sign_recipes.py --source Assets/SignAtlas/Source --out Assets/SignAtlas/Recipes
   ```

6. Cut the floor plan marker pieces and the catalog symbols. The first also checks the pieces against the template's
   own geometry; `Tools/measure_floor_plan.py` prints the floor plan face's measurements (`Common/Warning/FloorPlanFace.cs`).

   ```sh
   python3 -I Tools/extract_floor_plan.py --content <SpaceEngineers/Content> --out Assets/SignAtlas/Source/FloorPlan
   python3 -I Tools/extract_catalog_icons.py --content <SpaceEngineers/Content> --out Assets/SignAtlas/Source/Catalog
   ```

7. Pack the atlas:

   ```sh
   python3 Tools/pack_sign_atlas.py --source Assets/SignAtlas/Source --out Assets/SignAtlas
   ```

8. Bake the textures (texconv, through wine on Linux) and copy the map and templates into the mod: `Tools/bake_sign_atlas.sh`.
9. Check the result against vanilla. This renders from the atlas only.

   ```sh
   python3 Tools/compare_recipes.py --atlas Assets/SignAtlas/SignAtlas.xml \
       --source Assets/SignAtlas/Source --out Assets/SignAtlas/Source/Compare
   ```
