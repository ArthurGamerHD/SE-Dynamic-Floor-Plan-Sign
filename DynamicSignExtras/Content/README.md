# Making your signs work with Dynamic Sign Mod

Add a file called `Data/DynamicSigns.xml` to your mod, with one line for each sign block:

```xml
<?xml version="1.0" encoding="utf-8"?>
<DynamicSigns>
  <Sign subtype="MySign3x2" texture="MySign3x2_cm" width="900" height="600" />
</DynamicSigns>
```

You don't need any scripts, and your blocks still work for players who don't have Dynamic Sign Mod.

All four values are required in a finished mod, but Dynamic Sign Mod can work out most of them for you, see [Let the mod write the file](#let-the-mod-write-the-file).

- `subtype` is the block's SubtypeId.
- `texture` is the sign background's ColorMetal texture. Write only the file name, without the folder or `.dds`.
- `width` and `height` set the size of the canvas players draw on, from 16 to 4096. Keep the proportions of the sign's face, or designs will look stretched.

## Let the mod write the file

While you work on your mod, `subtype` is enough:

```xml
<Sign subtype="MySign3x2" />
```

Load a world with your local copy of the mod. The sign works right away with values read from its model, and a chat message names the signs with missing fields and the report it wrote. The report is your whole file with the missing values filled in. Check it, then copy it to your mod as `Data/DynamicSigns.xml` before you publish. Players never see this message.

The mod picks the largest flat area facing away from the mount points, and assumes the block's Y+ is up. If it picks the wrong face or the design comes out sideways, use the chat command instead:

1. Load a world with your mod and Dynamic Sign Mod, and place your sign the right way up.
2. Stand in front of it, look at its face and type `/sign export` in chat.
3. Check the texture, size and turn it prints. If the artwork will be sideways or upside down, run it again with the right turn, for example `/sign export turn=90`.
4. Do the same for your other signs. They all go into the same file.
5. Copy the file it names in chat to your mod as `Data/DynamicSigns.xml`, then reload the world.

To give a sign a default design, draw it in the editor after that reload, run `/sign export` on it and copy the file again.

Signs already in your `Data/DynamicSigns.xml` keep the values you wrote. Comments in the file are lost. Copy the file before you leave the world, because the next session starts again from your mod's own file.

## What the model needs

Dynamic Sign Mod finds the sign's face by looking for your texture in the model, then takes the largest flat area that uses it. The face can be any shape, as long as:

- it is flat
- its UVs are one piece and not mirrored
- no other material in the model has a texture whose name contains yours (`Sign` also matches `Sign_Big_cm`)

Build the `.mwm` with the current Mod SDK.

## Optional settings

Add `uv="left top right bottom"` if the face covers only part of the texture. The values go from 0 to 1, so the left half is `uv="0 0 0.5 1"`.

Add `turn="90"` if the artwork lies on its side in the texture. It counts counter-clockwise, and can also be `180` or `270`.

To give players a design they can edit, put a `<SignRecipe>` inside `<Sign>`. Without one, the editor starts empty on top of your background. The recipe uses the sign's `width` and `height`. If you change those later, write the old ones on the recipe, as in `<SignRecipe width="900" height="600">`, so the design is stretched to fit. `Data/DynamicSigns.xml` in this mod has an example for every sign.

## Add icons and fonts

The same file can add icons and fonts to the editor. Players can use them on every sign, including the vanilla ones. A mod can have only icons or fonts and no signs at all.

```xml
<DynamicSigns>
  <Font path="Fonts/MyFont/FontData.xml" />
  <Sprite name="MyMod/Moose crossing" texture="Textures/Signs/Moose.png" />
  <Sprite name="MyMod/Company logo" texture="Textures/Signs/Logo.dds" kind="Color" />
</DynamicSigns>
```

### Icons

- `name` is saved in every design that uses the icon, so don't change it later. Start it with your mod's name to keep it unique. The editor shows the part after the last slash. Names can't start with `Bases/` or `FloorPlan/`.
- `texture` is a normal picture with a transparent background, as `.png` or `.dds` (BC1, BC3, BC7 or uncompressed). You don't need separate ColorMetal or alphamask textures.
- `kind="Color"` keeps the picture's own colors. Without it, only the shape is used and players pick the color.
- `uv="left top right bottom"` cuts the icon from part of the picture, with values from 0 to 1. Leave a few empty pixels between icons that share a picture. This mod's own `Data/DynamicSigns.xml` cuts four logos from one picture this way.

256 or 512 pixels per side is plenty. The limit is 2048, but a picture that size takes several seconds to prepare before the sign shows up.

The icon dialog lists your icons under your mod's name ("MyMod Icons"). To choose the heading yourself, add `group="Road Signs"` to each `<Sprite>`; it is shown exactly as you write it. Icons with the same `group` are listed together, even from different mods.

Edges are either drawn or not, so soft shadows and half-transparent areas won't show up as such.

### Fonts

`path` is a bitmap font XML in the game's own format, with its `.dds` pages in the same folder. These settings are optional:

- `characters="3130-318F,AC00-D7A3"` takes only these characters (hex codes and ranges).
- `maskDilation="1"` makes thin strokes thicker, up to 8 pixels, so they stay readable from far away.
- `priority="1"` decides which font is used when several have the same character. The lowest number wins, and the default is 0.
- `mod="1843839106"` reads the font from another Workshop mod, which must be in the world too.

Registering fonts from a script still works.

## If something doesn't work

Search the game log for `DynamicSigns.xml`. If a line in the file has a mistake, that sign, icon or font is skipped and the log says why. For icons and fonts in a local mod, the same message also appears in chat.
