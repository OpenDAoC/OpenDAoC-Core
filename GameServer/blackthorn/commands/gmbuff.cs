using DOL.GS;
using DOL.AI.Brain;
using DOL.GS.PacketHandler;
using DOL.Database;
using DOL.GS.Commands;
using DOL.GS.Spells;

namespace DOL.GS.Commands
{
    [Cmd(
        "&gmbuff",
        ePrivLevel.GM, // priv 8+
        "Casts all stat buffs on targeted player",
        "/gmbuff")]
    public class GmBuffCommand : ICommandHandler
    {
        public void OnCommand(GameClient client, string[] args)
        {
            // PRIV CHECK
            if (client.Account.PrivLevel < 8)
            {
                client.Out.SendMessage(
                    "You do not have permission to use this command.",
                    eChatType.CT_System,
                    eChatLoc.CL_SystemWindow);
                return;
            }

            GamePlayer player = client.Player;
            if (player == null)
                return;

            GameLiving target = player.TargetObject as GameLiving;

            if (target == null || !(target is GamePlayer))
            {
                client.Out.SendMessage(
                    "You must target a player to buff.",
                    eChatType.CT_System,
                    eChatLoc.CL_SystemWindow);
                return;
            }

            GamePlayer t = target as GamePlayer;

            // Spell IDs for buffs
            int[] buffSpellIDs =
            {
                991408, // GM AF buff
                991405, // GM STR buff
                991406, // GM DEX buff
                991407, // GM CON buff
                991409, // GM ACU buff
                991410, // GM STR/CON
                991411, // GM DEX/QUI
                991412,  // GM SAF buff
                991413,  // GM HASTE buff
                991414,  // GM END buff

            };

            foreach (int spellID in buffSpellIDs)
            {
                Spell spell = SkillBase.GetSpellByID(spellID);
                if (spell != null)
                {
                    var handler = ScriptMgr.CreateSpellHandler(player, spell, SkillBase.GetSpellLine(GlobalSpellsLines.Mob_Spells));
                    handler.StartSpell(player);
                }
            }
        }
    }
}