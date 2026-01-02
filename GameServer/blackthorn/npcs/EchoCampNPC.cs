using DOL.AI.Brain;
using DOL.Database;
using DOL.GS;
using DOL.GS.PacketHandler;
using DOL.GS.Spells;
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

        // Track players who already received a blessing
        private readonly HashSet<string> m_BlessedPlayers = new();

        public override bool Interact(GamePlayer player)
        {
            if (!base.Interact(player))
                return false;

            TurnTo(player.X, player.Y);

            // SAFETY CHECK
            if (Camp == null || Camp.Members == null)
            {
                player.Out.SendMessage(
                    "The lost soul seems confused and does not respond.",
                    eChatType.CT_System,
                    eChatLoc.CL_SystemWindow);
                return true;
            }

            // CAMP NOT CLEARED YET
            if (Model != AliveModel)
            {
                int aliveCount = 0;
                int size = Camp.Members.Count;

                foreach (GameNPC onpc in Camp.Members)
                {
                    if (onpc.IsAlive)
                        aliveCount++;
                }

                if (aliveCount == 0)
                {
                    NotifyItsOver();
                }
                else
                {
                    player.Out.SendMessage(
                        $"The haunting power of the camp continues to have a hold over me: {(size - aliveCount)}/{size}",
                        eChatType.CT_ScreenCenter_And_CT_System,
                        eChatLoc.CL_SystemWindow);
                }

                if (aliveCount < 3)
                {
                    foreach (GameNPC onpc in Camp.Members)
                    {
                        if (onpc.IsAlive)
                            onpc.WalkTo(this, onpc.MaxSpeedBase);
                    }
                }

                return true;
            }

            // CAMP CLEARED — OFFER BLESSING OPTIONS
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
                "[Echo's Fury] Additional Melee Damage.\n",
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

            TargetObject = player;

            Spell chosenSpell = null;

            switch (text)
            {
                case "Echo's Serenity":
                    SayTo(player, "May your power never wane.");
                    chosenSpell = PowerRegenBuff(player);
                    break;

                case "Echo's Fury":
                    SayTo(player, "Strike true, with my gratitude.");
                    chosenSpell = DamageAddBuff(player);
                    break;

                case "Echo's Emendation":
                    SayTo(player, "May your wounds fade like my sorrow.");
                    chosenSpell = HealthRegenBuff(player);
                    break;

                default:
                    return false;
            }

            // Cast on player
            CastSpell(chosenSpell, SkillBase.GetSpellLine(GlobalSpellsLines.Mob_Spells));

            // Cast on pet if one exists
            ApplyBuffToPet(player, chosenSpell);

            // Lock player out after choice
            m_BlessedPlayers.Add(player.InternalID);
            return true;
        }

        private void ApplyBuffToPet(GamePlayer player, Spell spell)
        {
            if (player.ControlledBrain?.Body is GameLiving pet && pet.IsAlive)
            {
                TargetObject = pet;
                CastSpell(spell, SkillBase.GetSpellLine(GlobalSpellsLines.Mob_Spells));
            }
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

        // ================= SPELLS =================

        private readonly Dictionary<byte, Spell> m_PowerRegenBuffs = new();
        private Spell PowerRegenBuff(GamePlayer player)
        {
            if (m_PowerRegenBuffs.TryGetValue(player.LevelToUse, out var s))
                return s;

            DbSpell spell = new()
            {
                AllowAdd = false,
                CastTime = 1,
                Duration = 60 * 30,
                Value = Math.Max(1, player.LevelToUse / 10),
                ClientEffect = 980,
                Icon = 980,
                Name = "Echo's Vigor",
                Range = 1500,
                SpellID = 99002,
                Target = eSpellTarget.REALM.ToString(),
                Type = eSpellType.PowerOverTime.ToString(),
                Uninterruptible = true,
                MoveCast = true
            };

            Spell pom = new(spell, 50);
            SkillBase.AddScriptedSpell(GlobalSpellsLines.Mob_Spells, pom);
            return m_PowerRegenBuffs[player.LevelToUse] = pom;
        }

        private readonly Dictionary<byte, Spell> m_damageAddBuffs = new();
        private Spell DamageAddBuff(GamePlayer player)
        {
            if (m_damageAddBuffs.TryGetValue(player.LevelToUse, out var s))
                return s;

            DbSpell spell = new()
            {
                AllowAdd = false,
                CastTime = 1,
                Duration = 60 * 30,
                Damage = Math.Max(2, player.LevelToUse / 5),
                ClientEffect = 18,
                Icon = 18,
                Name = "Echo's Fury",
                Range = 1500,
                SpellID = 99001,
                Target = eSpellTarget.REALM.ToString(),
                Type = eSpellType.DamageAdd.ToString(),
                DamageType = (int)eDamageType.Spirit,
                Uninterruptible = true,
                MoveCast = true
            };

            Spell dab = new(spell, 50);
            SkillBase.AddScriptedSpell(GlobalSpellsLines.Mob_Spells, dab);
            return m_damageAddBuffs[player.LevelToUse] = dab;
        }

        private readonly Dictionary<byte, Spell> m_HealthRegenBuffs = new();
        private Spell HealthRegenBuff(GamePlayer player)
        {
            if (m_HealthRegenBuffs.TryGetValue(player.LevelToUse, out var s))
                return s;

            DbSpell spell = new()
            {
                AllowAdd = false,
                CastTime = 1,
                Duration = 60 * 30,
                Value = Math.Max(2, player.LevelToUse / 3),
                Frequency = 20,
                ClientEffect = 4915,
                Icon = 4915,
                Name = "Echo's Emendation",
                Range = 1500,
                SpellID = 99003,
                Target = eSpellTarget.REALM.ToString(),
                Type = eSpellType.HealthRegenBuff.ToString(),
                Uninterruptible = true,
                MoveCast = true
            };

            Spell hot = new(spell, 50);
            SkillBase.AddScriptedSpell(GlobalSpellsLines.Mob_Spells, hot);
            return m_HealthRegenBuffs[player.LevelToUse] = hot;
        }

        // ================= CAMP END =================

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

            // Remove visual corpse immediately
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
