using System;
using System.Collections.Generic;
using DynamicFloorPlanSign.Common;
using DynamicFloorPlanSign.Common.Warning;
using Sandbox.Game.Entities;
using Sandbox.Game.EntityComponents;
using Sandbox.ModAPI;
using VRage.Game;
using VRage.Game.ModAPI;
using VRage.ModAPI;
using VRageMath;

namespace DynamicFloorPlanSign
{
    public partial class DynamicFloorPlanSignSession
    {
        /// <summary>The sign's design (SignRecipe XML): the only key this version writes.</summary>
        static readonly Guid TextStorageKey = new Guid("651d5fd6-3db8-49f7-a48b-a63a2620c5c5");

        /// <summary>
        /// The live Workshop version's key (its classic labels), kept as bookkeeping: read when a sign holds nothing
        /// under <see cref="TextStorageKey"/>, never written or removed here, so the older mod still finds its labels.
        /// </summary>
        static readonly Guid LegacyTextStorageKey = new Guid("4383a2b9-cc56-4f7f-a8b9-8cd9e084f63f");

        bool ApplySignTextLocal(long gridId, Vector3I position, string text)
        {
            MyCubeBlock block;
            if (!TryResolveSign(gridId, position, out block))
                return false;

            if (text == null)
            {
                ClearStoredText(block);
                if (!Headless)
                    ApplyInteractiveVanillaModel(block);
                return true;
            }

            if (text.Length == 0)
                return false;

            WarningSignInfo face = FaceInfo(block);
            if (face == null)
                return false;
            if (!face.IsFloorPlan)
                return ApplyWarningDesignLocal(block, text);
            
            if (string.Equals(GetCurrentLabel(block), text, StringComparison.Ordinal))
            {
                RestoreBlockModel(block);
                return true;
            }

            string vanillaSubtype;
            if (VanillaSignCatalog.TryGetBestSubtype(ClassicLabels.PlainText(ParseFor(face, text)), out vanillaSubtype))
            {
                // Exactly the vanilla sign: the design its label converts to, so no custom text is stored at all.
                string vanillaLabel;
                bool exactMatch = VanillaSignCatalog.TryGetLabel(vanillaSubtype, out vanillaLabel) &&
                                  string.Equals(text, NormalizeFor(face, vanillaLabel), StringComparison.Ordinal);
                
                // this will try to follow vanilla signs, so removing the mod still leaves a useful sign (PORT HANGAR becomes vanilla HANGAR).
                bool replaced = string.Equals(block.BlockDefinition.Id.SubtypeName, vanillaSubtype, StringComparison.Ordinal);
                if (!replaced)
                    replaced = ReplaceWithVanillaBlock(block, vanillaSubtype);

                if (replaced && exactMatch)
                {
                    if (!TryResolveSign(gridId, position, out block))
                        return false;
                    ClearStoredText(block);
                    RestoreBlockModel(block);
                    return true;
                }
                
                if (!TryResolveSign(gridId, position, out block))
                    return false;
            }

            StoreText(block, text);

            if (!Headless)
                ApplyCustomTextModel(block, text);

            return true;
        }

        /// <summary>
        /// A warning sign takes any design; its own vanilla design is stored as nothing, so the block stays vanilla
        /// (also without the mod).
        /// </summary>
        bool ApplyWarningDesignLocal(MyCubeBlock block, string text)
        {
            if (string.Equals(text, WarningTemplateDesign(FaceInfo(block)), StringComparison.Ordinal))
                ClearStoredText(block);
            else
                StoreText(block, text);
            if (!Headless)
                RestoreBlockModel(block);
            return true;
        }

        bool ReplaceWithVanillaBlock(MyCubeBlock block, string targetSubtype)
        {
            if (block == null || block.SlimBlock == null || block.CubeGrid == null)
                return false;

            IMySlimBlock slim = block.SlimBlock;
            IMyCubeGrid grid = block.CubeGrid;
            string oldSubtype = block.BlockDefinition.Id.SubtypeName;
            string oldText;
            bool hadCustomText = TryGetStoredText(block, out oldText);

            ClearStoredText(block);
            MyObjectBuilder_CubeBlock builder = slim.GetObjectBuilder(true);
            builder.SubtypeName = targetSubtype;
            builder.EntityId = 0L;

            block.CubeGrid.RazeBlocksClient(new List<Vector3I> { slim.Min });
            IMySlimBlock replacement = grid.AddBlock(builder, false);
            if (replacement != null)
                return true;
            
            builder.SubtypeName = oldSubtype;
            builder.EntityId = 0L;
            IMySlimBlock restored = grid.AddBlock(builder, false);
            if (restored != null && hadCustomText && restored.FatBlock is MyCubeBlock)
            {
                MyCubeBlock restoredFat = restored.FatBlock as MyCubeBlock;
                StoreText(restoredFat, oldText);
                if (!Headless)
                    ApplyCustomTextModel(restoredFat, oldText);
            }
            return false;
        }

        static void StoreText(MyCubeBlock block, string text)
        {
            if (block == null)
                return;

            if (block.Storage == null)
                block.Storage = new MyModStorageComponent();
            block.Storage.SetValue(TextStorageKey, text);
        }

        /// <summary>
        /// The sign back to vanilla. A sign still holding a legacy label gets an empty design (the legacy label stays, as
        /// it is not ours to remove, and must not come back as the design); any other drops the key.
        /// </summary>
        static void ClearStoredText(MyCubeBlock block)
        {
            if (block == null || block.Storage == null)
                return;
            string legacy;
            if (block.Storage.TryGetValue(LegacyTextStorageKey, out legacy) && !string.IsNullOrWhiteSpace(legacy))
                block.Storage.SetValue(TextStorageKey, string.Empty);
            else
                block.Storage.RemoveValue(TextStorageKey);
        }

        /// <summary>
        /// The block's stored design, canonical. A sign with nothing under our key but a classic label under the live
        /// mod's (legacy) key reads as the design the label converts to; the legacy label itself is never changed.
        /// </summary>
        static bool TryGetStoredText(MyCubeBlock block, out string text)
        {
            text = null;
            string stored;
            if (block == null || block.Storage == null)
                return false;
            // Ours first (an empty one: cleared on purpose); else a legacy label, converted on read.
            if (!block.Storage.TryGetValue(TextStorageKey, out stored) &&
                !block.Storage.TryGetValue(LegacyTextStorageKey, out stored))
                return false;
            if (string.IsNullOrWhiteSpace(stored))
                return false;

            string normalized = NormalizeFor(block, stored);
            if (normalized.Length == 0)
                return false;

            text = normalized;
            return true;
        }

        static bool IsAuthority
        {
            get { return MyAPIGateway.Multiplayer == null || MyAPIGateway.Multiplayer.IsServer; }
        }

        public static string GetCurrentLabel(MyCubeBlock block)
        {
            string text;
            if (TryGetStoredText(block, out text))
                return text;

            return WarningTemplateDesign(FaceInfo(block));
        }
    }
}
