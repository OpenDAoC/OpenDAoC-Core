using DOL.AI.Brain;
using DOL.Database;
using DOL.GS;
using DOL.GS.PacketHandler;
using System;
using System.Collections.Generic;
using static DOL.GS.EchoService;

namespace Blackthorn.GS
{
    public class EchoCampNPC : GameNPC
    {
        public ushort AliveModel { get; set; }
        public EchoCamp Camp { get; set; }
        public GameNPC VisualMob { get; set; }

        private readonly HashSet<string> m_BlessedPlayers = new();

        public override bool Interact(GamePlayer player)
        {
            if (!base.Interact(player))
                return false;

            TurnTo(player.X, player.Y);

            if (Camp == null || Camp.Members == null)
            {
                player.Out.SendMessage(
                    "The Lost Soul seems confused and does not respond.",
                    eChatType.CT_System,
                    eChatLoc.CL_SystemWindow);
                return true;
            }

            // Check if camp is cleared
            if (Model != AliveModel)
            {
                int aliveCount = 0;
                int size = Camp.Members.Count;

                foreach (GameNPC onpc in Camp.Members)
                    if (onpc.IsAlive) aliveCount++;

                if (aliveCount == 0)
                {
                    NotifyItsOver();
                }
                else
                {
                    player.Out.SendMessage(
                        $"The haunting power of the curse continues to have a hold over me: {(size - aliveCount)}/{size}",
                        eChatType.CT_ScreenCenter_And_CT_System,
                        eChatLoc.CL_SystemWindow);
                }

                if (aliveCount < 3)
                {
                    foreach (GameNPC onpc in Camp.Members)
                        if (onpc.IsAlive)
                            onpc.WalkTo(this, onpc.MaxSpeedBase);
                }

                return true;
            }

            // Camp cleared — offer blessings
            if (m_BlessedPlayers.Contains(player.InternalID))
            {
                SayTo(player, "I have already given you my blessing. May it serve you well.");
                return true;
            }

            player.Out.SendMessage(
                "My soul is free, thanks to you.\n" +
                "Please, take one of my blessings:\n\n" +
                "[Echo's Serenity] Power Regeneration.\n" +
                "[Echo's Emendation] Health Regeneration.\n" +
                "[Echo's Fury] Additional Melee Damage.\n" +
                "[Echo's Siphon] Chance to steal life on melee hit.\n" +
                "[Echo's Thorn] Reflects damage back to attacker.\n",
                eChatType.CT_Say,
                eChatLoc.CL_PopupWindow);

            return true;
        }

        public override bool WhisperReceive(GameLiving source, string text)
        {
            if (!base.WhisperReceive(source, text))
                return false;

            if (source is not GamePlayer player)
                return false;

            TurnTo(player.X, player.Y);

            if (m_BlessedPlayers.Contains(player.InternalID))
            {
                SayTo(player, "I have already given you my blessing.");
                return true;
            }

            // Mark player as blessed
            m_BlessedPlayers.Add(player.InternalID);

            // Give the appropriate buff via EchoBuffManager
            switch (text)
            {
                case "Echo's Serenity":
                    SayTo(player, "May your power never wane.");
                    EchoBuffManager.GivePowerRegenBuff(this, player);
                    break;

                case "Echo's Emendation":
                    SayTo(player, "May your wounds fade like my sorrow.");
                    EchoBuffManager.GiveHealthRegenBuff(this, player);
                    break;

                case "Echo's Fury":
                    SayTo(player, "Strike true, with my gratitude.");
                    EchoBuffManager.GiveDamageAddBuff(this, player);
                    break;

                case "Echo's Siphon":
                    SayTo(player, "May your weapon steal thy essence.");
                    EchoBuffManager.GiveLifetapBuff(this, player);
                    break;

                case "Echo's Thorn":
                    SayTo(player, "Let pain be returned to those who inflict it.");
                    EchoBuffManager.GiveDamageShield(this, player);
                    break;

                default:
                    return false;
            }

            // Apply the buff to pet if player has one
            if (player.ControlledBrain?.Body is GameLiving pet && pet.IsAlive)
            {
                TurnTo(pet.X, pet.Y);
                switch (text)
                {
                    case "Echo's Serenity":
                        EchoBuffManager.GivePowerRegenBuff(this, pet as GamePlayer ?? player);
                        break;
                    case "Echo's Emendation":
                        EchoBuffManager.GiveHealthRegenBuff(this, pet as GamePlayer ?? player);
                        break;
                    case "Echo's Fury":
                        EchoBuffManager.GiveDamageAddBuff(this, pet as GamePlayer ?? player);
                        break;
                    case "Echo's Siphon":
                        EchoBuffManager.GiveLifetapBuff(this, pet as GamePlayer ?? player);
                        break;
                    case "Echo's Thorn":
                        EchoBuffManager.GiveDamageShield(this, pet as GamePlayer ?? player);
                        break;
                }
            }

            return true;
        }

        public override void Delete()
        {
            if (VisualMob != null && VisualMob.ObjectState == eObjectState.Active)
            {
                VisualMob.RemoveFromWorld();
                VisualMob = null;
            }

            Camp = null;
            base.Delete();
        }

        public void NotifyItsOver()
        {
            foreach (GamePlayer pl in GetPlayersInRadius(WorldMgr.VISIBILITY_DISTANCE))
            {
                pl.Out.SendSpellEffectAnimation(this, this, 1315, 0, false, 1);
                pl.Out.SendMessage(
                    $"{Name} yells, The curse is lifted! My soul is my own again!",
                    eChatType.CT_System,
                    eChatLoc.CL_ChatWindow);
            }

            Model = AliveModel;

            if (VisualMob != null && VisualMob.ObjectState == eObjectState.Active)
            {
                VisualMob.RemoveFromWorld();
                VisualMob = null;
            }

            new ECSGameTimer(this, t => RemoveNPC(t), 180 * 1000);
        }

        private int RemoveNPC(ECSGameTimer timer)
        {
            if (ObjectState == eObjectState.Active)
            {
                RemoveFromWorld();
                Delete();
            }
            return 0;
        }

        public class EchoCampNPCBrain : StandardMobBrain { }
    }
}