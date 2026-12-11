using Sandbox.Game.Entities;
using Sandbox.ModAPI;
using VRage.Game.ModAPI;

namespace DynamicFloorPlanSign
{
    public partial class DynamicFloorPlanSignSession
    {
        const string EDIT_DENIED = "Only a major grid owner or a member of their faction can edit this sign.";

        static bool CanEditSign(MyCubeBlock block, long identityId)
        {
            if (block == null || block.CubeGrid == null || identityId == 0L)
                return false;

            var owners = block.CubeGrid.BigOwners;
            if (owners == null || owners.Count == 0)
            {
                // Unowned grid (e.g. no terminal block): fall back to whoever placed the sign (its PCU owner).
                return block.BuiltBy != 0L && IsOwnerOrFactionMember(block.BuiltBy, identityId);
            }

            for (int i = 0; i < owners.Count; i++)
            {
                if (IsOwnerOrFactionMember(owners[i], identityId))
                    return true;
            }

            return false;
        }

        static bool IsOwnerOrFactionMember(long ownerId, long identityId)
        {
            if (ownerId == identityId)
                return true;

            if (MyAPIGateway.Session == null || MyAPIGateway.Session.Factions == null)
                return false;

            IMyFaction playerFaction = MyAPIGateway.Session.Factions.TryGetPlayerFaction(identityId);
            IMyFaction ownerFaction = MyAPIGateway.Session.Factions.TryGetPlayerFaction(ownerId);
            return playerFaction != null && ownerFaction != null && ownerFaction.FactionId == playerFaction.FactionId;
        }

        static long GetLocalIdentityId()
        {
            IMyPlayer player = MyAPIGateway.Session != null
                ? MyAPIGateway.Session.LocalHumanPlayer
                : null;
            return player != null ? player.IdentityId : 0L;
        }

        static long ResolveSenderIdentityId(ulong sender)
        {
            if (MyAPIGateway.Players != null && sender != 0UL)
            {
                long identityId = MyAPIGateway.Players.TryGetIdentityId(sender);
                if (identityId != 0L)
                    return identityId;
            }

            // Singleplayer/listen-server requests may be invoked locally.
            if (MyAPIGateway.Multiplayer == null ||
                !MyAPIGateway.Multiplayer.MultiplayerActive ||
                sender == 0UL ||
                sender == MyAPIGateway.Multiplayer.MyId)
                return GetLocalIdentityId();

            return 0L;
        }

        internal static bool CanLocalPlayerEditSign(MyCubeBlock block)
        {
            return CanEditSign(block, GetLocalIdentityId());
        }
    }
}
