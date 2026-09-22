using System;
using DOL.AI.Brain;
using DOL.Events;
using DOL.GS;
using DOL.GS.API;
using Blackthorn.GS.QuestDirector;

namespace Blackthorn.GS
{
    /// <summary>
    /// Quest-visible area controllers for the Director version of Arc of Ages.
    /// These replace the deleted legacy quest script's area implementations.
    /// </summary>
    public static class ArcOfAgesQuestAreas
    {
        private static ArcOfAgesDirectorArea[] _areas = Array.Empty<ArcOfAgesDirectorArea>();

        public static bool TryGetQuestAreaAnchor(string description, out GameNPC anchor)
        {
            foreach (ArcOfAgesDirectorArea area in _areas)
            {
                if (!string.Equals(area.Name, description, StringComparison.OrdinalIgnoreCase))
                    continue;

                anchor = area;
                return true;
            }

            anchor = null;
            return false;
        }

        [ScriptLoadedEvent]
        public static void CreateSpecialAreas(DOLEvent e, object sender, EventArgs args)
        {
            _areas = new[]
            {
                new ArcOfAgesDirectorArea(
                    "Lethantis North Platform",
                    "Lethantis Association",
                    239,
                    497457,
                    586384,
                    2484,
                    2048,
                    250),
                new ArcOfAgesDirectorArea(
                    "Ancient Teleport Platform",
                    "Forest Sauvage",
                    239,
                    585976,
                    477180,
                    2623,
                    3016,
                    250),
                new ArcOfAgesDirectorArea(
                    "Arc of Ages",
                    "Ancient Ruins",
                    239,
                    634103,
                    334977,
                    3388,
                    2599,
                    200)
            };

            foreach (ArcOfAgesDirectorArea area in _areas)
                area.AddToWorld();
        }

        [ScriptUnloadedEvent]
        public static void RemoveSpecialAreas(DOLEvent e, object sender, EventArgs args)
        {
            foreach (ArcOfAgesDirectorArea area in _areas)
                area.RemoveFromWorld();

            _areas = Array.Empty<ArcOfAgesDirectorArea>();
        }
    }

    internal sealed class ArcOfAgesDirectorArea : NPCArea
    {
        public ArcOfAgesDirectorArea(
            string name,
            string guildName,
            int regionId,
            int x,
            int y,
            int z,
            ushort heading,
            byte size)
            : base(new NPCAreaBrain { AggroRange = size })
        {
            Name = name;
            GuildName = guildName;
            Model = 1923;
            Size = size;
            Level = 50;
            Realm = eRealm.None;
            Flags = GameNPC.eFlags.PEACE;
            X = x;
            Y = y;
            Z = z;
            Heading = heading;
            CurrentRegionID = (ushort)regionId;
        }

        public override bool IsVisibleTo(GameObject checkObject)
        {
            if (checkObject is not BTPlayer player)
                return false;

            if (player.Client.Account.PrivLevel >= (uint)ePrivLevel.GM)
                return true;

            return QuestDirectorNpcBehaviorService.IsTrackingArea(player, DisplayMessage);
        }

        public override bool CanEnterArea(BTPlayer player)
        {
            if (player == null)
                return false;

            if (player.Client.Account.PrivLevel >= (uint)ePrivLevel.GM)
                return true;

            return QuestDirectorNpcBehaviorService.IsTrackingArea(player, DisplayMessage);
        }
    }
}
