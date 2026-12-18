# Agent notes

If `Agents.local.md` exists in the repository root, read and follow it too. It holds machine-specific instructions
(local paths and workflows) and is not checked in; where it is more specific than this file, it wins.

## Building

The MDK build (`dotnet build`) does not work inside a sandbox. Run it with the sandbox disabled.

## Localization

Text keys (`DynamicFloorPlanSign_*`) live in `DynamicFloorPlanSign/Content/Data/Localization/MyTexts.resx`. When
adding or changing a key, update **every** `MyTexts*.resx` locale file in that folder.

Rules:

1. Do not add keys to only some of the languages, and keep key names identical across all locale files.
2. Translate in each language's **native idiom**, not literal word-by-word translation.
3. Preserve placeholders and format tokens exactly (`{0}`, `{1}`, `%`, units, punctuation needed by format strings).
4. If a high-quality translation is uncertain, use the English text in that locale file and mark it with
   `TODO_TRANSLATION` in a comment next to the value.
5. Before finishing, verify every new key exists in every `MyTexts*.resx` file.

## Space Engineers Source

Decompiled Space Engineers sources are in `{binarypath}/../SE.Source`, where `{binarypath}` is the Space Engineers
`Bin64` directory from the `[mdk]` `binarypath=` entry in `DynamicFloorPlanSign/mdk.local.ini`. If that entry is
`auto` or the folder is missing, ask the user where the sources are.

## Acrux UI

This mod does not compile Acrux itself. Its editor UI runs inside the separate **Acrux UI** mod, developed in its own
checkout (the path is in the machine-local, untracked `acrux-ui.local`; if that file is missing, ask the user and save
the path there). This mod references the signed `Acrux.Sdk` package from `packages/`: its generators emit ClientApi
(thin wrappers with the same `Acrux.*` names, every member forwarding to the toolkit) into the build, plus the Acrux
and ADK generators.

Rules:

1. Do not edit ClientApi; change Acrux (`Framework/` in the Acrux checkout) or its generator
   (`Framework/Acrux.Generator/AcruxUiToolkitMirrorGenerator.cs`), then in the Acrux checkout run `Tools/Acrux.Sdk/pack.sh`
   and install the package here (`ACRUX_SDK_URL=file://<checkout>/Tools/Acrux.Sdk/out ./update-acrux.sh <version>`).
   Re-packing a version that is already installed needs `~/.nuget/packages/acrux.sdk/<version>` deleted first.
2. The client starts in `SignEditorUi.Connect` (called from `DynamicFloorPlanSignSession`) through
   `AcruxUiToolkitClient.Connect`; no UI type may be touched before its ready callback runs.
3. Base theme styles (`/Data/Gui/Styles/Acrux/...`) come from the toolkit; sign-editor styles stay in this mod
   (`Content/Data/Gui/Styles/DynamicFloorPlanSign/`).
4. Do not use Acrux members marked `[Obsolete]`; use the replacement their message names.
5. Mod scripts may use only Space Engineers-whitelisted language elements and members (no `#pragma`, `GC`,
   reflection, ...), including generated code. MDK's analyzer alone is not sufficient: after packing a changed SDK, run
   `Tests/check-whitelist.sh` from the Acrux checkout.

## Acrux / Avalonia Compatibility

Acrux implements a **subset of Avalonia-compatible XAML**. Avalonia's XAML parser and source are the reference for
supported syntax and behavior.

Rules:

1. Do not add features, syntax, properties or functions to Acrux unless Avalonia supports them and, for XAML-facing
   features, Avalonia's XAML parser accepts them. Verify this in the Avalonia source first.
2. Prefer composing existing compatible controls, templates, styles and bindings. Do not add convenience functions or
   app-specific shortcuts to Acrux to simplify this mod's code.
3. The only exceptions are explicitly identified extensions (such as `Markdown` controls, `LocalizedStrings` or
   `Acrux.Extensions.SpaceEngineers`), kept in their own extension types/namespaces.
4. Resolve the Avalonia checkout from the repository-root `avalonia-source.local` file if it holds a valid path;
   otherwise check `<repo-root>/../Avalonia-main/`. If neither works, ask the user and save the verified absolute path
   as a single line in `avalonia-source.local` (machine-local, untracked).
5. When the proper solution needs an Avalonia feature missing from Acrux, implement that compatible feature in Acrux
   (verified against Avalonia, with focused coverage) instead of duplicating framework work in this mod.

## MVVM

When a control is backed by a view model, do not recreate that view model every frame.

1. Keep view models stable across frames and mutate their fields when data changes.
2. Rebuild them only when the parent layout changes (screen size, parent bounds, localization/layout invalidation, or a
   different control composition).
3. Lists and grids reuse existing item view models keyed by stable model identity whenever possible.

## ADK and Acrux.Sdk

`External/Adk` (git submodule) provides the ADK runtime libraries (Utils, Compression, Image, ...) as source. Its
generators (`Adk.Analyzer`) and `Adk.Mvvm` types come from the `Acrux.Sdk` package instead. Never reference
`Adk.Analyzer` or `Adk.Mvvm` a second time in the mod project, or every generator runs twice.

## Comments and Documentation

Applies to this repository, its submodules (`External/Adk`) and the Acrux UI repository.

1. Do not write comments that explain what the code does; the reader can read the code.
2. Comment only when it adds something the code cannot say: non-obvious game behavior or conventions, or the reason
   code looks unusual (a workaround, an ordering constraint, a whitelist limitation, a deliberate choice that would
   otherwise look like a bug).
3. XML `/// <summary>` docs: always on API members exposed to other mods or clients; optional on other `public`
   members; never on non-public members (use a short `//` comment only if rule 2 applies).
4. Do not leave commented-out code or debug-only code in commits.
5. Comments use only plain ASCII typed on a regular keyboard. No typographic dashes or quotes (`—`, `–`, `“”`, `’`),
   ellipsis (`…`), arrows (`→`), math or Greek symbols (`≈`, `×`, `°`, `π`), bullets or emoji. Write `-`, `"`, `'`,
   `...`, `->`, `~=`, `x`, `deg`, `pi` instead.
