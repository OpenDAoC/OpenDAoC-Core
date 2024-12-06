using DOL.AI.Brain;
using DOL.Database;
using DOL.GS;
using DOL.GS.API;
using DOL.GS.PacketHandler;
using DOL.Language;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using System.Text;
using System.Threading.Tasks;

namespace Blackthorn.GS
{
    public class NPCArea_ZonePoint : NPCArea
    {
        public override string DisplayMessage => string.Empty;

        GameNPC jumpToNPC = null;


        public override bool AddToWorld()
        {
            if (!Flags.HasFlag(eFlags.INVISIBLETOPLAYERS))
            {
                Flags = eFlags.INVISIBLETOPLAYERS;
            }
            return base.AddToWorld();
        }

        public override bool Interact(GamePlayer player)
        {
            if (player.Client.Account.PrivLevel >= (uint)ePrivLevel.GM)
            {
                SayTo(player, $"Do you want to [relink] the target this point will jump players to?");
            }
            return base.Interact(player);
        }
        public override bool WhisperReceive(GameLiving source, string text)
        {
            if (source is GamePlayer player && player.Client.Account.PrivLevel >= (uint)ePrivLevel.GM && text == "relink")
            {
                RelinkJumpTo();
            }
            return base.WhisperReceive(source, text);
        }
        public override void OnEnterArea(BTPlayer player)
        {
            base.OnEnterArea(player);

            if (jumpToNPC == null)
            {
                RelinkJumpTo();
            }
            if (jumpToNPC != null)
            {
                player.MoveTo(jumpToNPC.CurrentRegionID, jumpToNPC.X, jumpToNPC.Y, jumpToNPC.Z, jumpToNPC.Heading);
            }

        }
        public void RelinkJumpTo()
        {
            jumpToNPC = WorldMgr.GetNPCsByName($"target:{this.Name}", eRealm.None).FirstOrDefault(a => a is ZonePointTarget);
        }
    }
    public class ZonePointTarget : GameNPC
    {
        public override bool AddToWorld()
        {
            if (!Flags.HasFlag(eFlags.INVISIBLETOPLAYERS))
            {
                Flags = eFlags.INVISIBLETOPLAYERS;
            }
            return base.AddToWorld();
        }
    }
}