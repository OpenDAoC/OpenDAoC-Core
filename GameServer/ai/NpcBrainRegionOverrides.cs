using System.Collections.Concurrent;
using DOL.GS;

namespace DOL.AI
{
    public enum NpcBrainRegionMode
    {
        Default,
        ForcedOn,
        ForcedOff
    }

    public static class NpcBrainRegionOverrides
    {
        private static readonly ConcurrentDictionary<ushort, NpcBrainRegionMode> _regionModes = new();

        public static NpcBrainRegionMode GetMode(ushort regionId)
        {
            return _regionModes.TryGetValue(regionId, out NpcBrainRegionMode mode)
                ? mode
                : NpcBrainRegionMode.Default;
        }

        public static NpcBrainRegionMode GetMode(GameNPC npc)
        {
            return npc == null ? NpcBrainRegionMode.Default : GetMode(npc.CurrentRegionID);
        }

        public static void SetMode(ushort regionId, NpcBrainRegionMode mode)
        {
            if (mode == NpcBrainRegionMode.Default)
            {
                _regionModes.TryRemove(regionId, out _);
                return;
            }

            _regionModes[regionId] = mode;
        }

        public static bool IsForcedOn(GameNPC npc)
        {
            return GetMode(npc) == NpcBrainRegionMode.ForcedOn;
        }

        public static bool IsForcedOff(GameNPC npc)
        {
            return GetMode(npc) == NpcBrainRegionMode.ForcedOff;
        }
    }
}
