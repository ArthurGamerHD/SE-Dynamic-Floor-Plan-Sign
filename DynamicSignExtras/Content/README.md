# Making your signs work with Dynamic Sign Mod

Add a file called `Data/DynamicSigns.xml` to your mod, with one line for each sign block:

```xml
<?xml version="1.0" encoding="utf-8"?>
<DynamicSigns>
  <Sign subtype="MySign3x2" texture="MySign3x2_cm" width="900" height="600" />
</DynamicSigns>
```

You don't need any scripts, and your blocks still work for players who don't have Dynamic Sign Mod.

All four values are required:

- `subtype` is the block's SubtypeId.
- `texture` is the sign background's ColorMetal texture. Write only the file name, without the folder or `.dds`.
- `width` and `height` set the size of the canvas players draw on, from 16 to 4096. Keep the proportions of the sign's face, or designs will look stretched.

## What the model needs

Dynamic Sign Mod finds the sign's face by looking for your texture in the model, then takes the largest flat area that uses it. The face can be any shape, as long as:

- it is flat
- its UVs are one piece and not mirrored
- no other material in the model has a texture whose name contains yours (`Sign` also matches `Sign_Big_cm`)

Build the `.mwm` with the current Mod SDK.

## Optional settings

Add `uv="left top right bottom"` if the face covers only part of the texture. The values go from 0 to 1, so the left half is `uv="0 0 0.5 1"`.

Add `turn="90"` if the artwork lies on its side in the texture. It counts counter-clockwise, and can also be `180` or `270`.

To give players a design they can edit, put a `<SignRecipe>` inside `<Sign>`. Without one, the editor starts empty on top of your background. `Data/DynamicSigns.xml` in this mod has an example for every sign.

## If a sign doesn't work

Search the game log for `DynamicSigns.xml`. If a line in the file has a mistake, that sign is skipped and the log says why.
