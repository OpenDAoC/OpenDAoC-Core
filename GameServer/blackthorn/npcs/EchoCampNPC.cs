using DOL.AI.Brain;
using DOL.Database;
using DOL.GS;
using DOL.GS.API;
using DOL.GS.PacketHandler;
using DOL.GS.Spells;
using log4net;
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

        public override bool Interact(GamePlayer player)
        {
            if (!base.Interact(player))
                return false;

            // SAFETY CHECK
            if (Camp == null || Camp.Members == null)
            {
                player.Out.SendMessage(
                    "The lost soul seems confused and does not respond.",
                    eChatType.CT_System,
                    eChatLoc.CL_SystemWindow);
                return true;
            }

            //  Camp not yet cleared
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

            // Camp cleared — cast buff
            if (!IsCasting && Model == AliveModel)
            {
                TargetObject = player;

                switch (Camp.Type)
                {
                    case EchoCampType.PowerOverMana:
                        Say("Let my essence restore your vigor.");
                        CastSpell(PowerOverManaBuff(player), SkillBase.GetSpellLine(GlobalSpellsLines.Mob_Spells));
                        break;

                    case EchoCampType.DamageAdd:
                        Say("Let my gratitude guide your blade.");
                        CastSpell(DamageAddBuff(player), SkillBase.GetSpellLine(GlobalSpellsLines.Mob_Spells));
                        break;

                    case EchoCampType.HealOverTime:
                        Say("Let my blessing mend your wounds.");
                        CastSpell(HealOverTimeBuff(player), SkillBase.GetSpellLine(GlobalSpellsLines.Mob_Spells));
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

        // ================= SPELLS =================

        private readonly Dictionary<byte, Spell> m_PowerOverManaBuffs = new();
        private Spell PowerOverManaBuff(GamePlayer player)
        {
            if (m_PowerOverManaBuffs.TryGetValue(player.LevelToUse, out var s))
                return s;

            DbSpell spell = new()
            {
                AllowAdd = false,
                CastTime = 3,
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
            return m_PowerOverManaBuffs[player.LevelToUse] = pom;
        }

        private readonly Dictionary<byte, Spell> m_damageAddBuffs = new();
        private Spell DamageAddBuff(GamePlayer player)
        {
            if (m_damageAddBuffs.TryGetValue(player.LevelToUse, out var s))
                return s;

            DbSpell spell = new()
            {
                AllowAdd = false,
                CastTime = 3,
                Duration = 60 * 30,
                Damage = Math.Max(2, player.LevelToUse / 5),
                ClientEffect = 18,
                Icon = 18,
                Name = "Echo's Fury",
                Range = 1500,
                SpellID = 99001,
                Target = eSpellTarget.REALM.ToString(),
                Type = eSpellType.DamageAdd.ToString(),
                DamageType = (int)eDamageType.Energy,
                Uninterruptible = true,
                MoveCast = true
            };

            Spell dab = new(spell, 50);
            SkillBase.AddScriptedSpell(GlobalSpellsLines.Mob_Spells, dab);
            return m_damageAddBuffs[player.LevelToUse] = dab;
        }

        private readonly Dictionary<byte, Spell> m_HealOverTimeBuffs = new();
        private Spell HealOverTimeBuff(GamePlayer player)
        {
            if (m_HealOverTimeBuffs.TryGetValue(player.LevelToUse, out var s))
                return s;

            DbSpell spell = new()
            {
                AllowAdd = false,
                CastTime = 3,
                Duration = 60 * 30,
                Value = Math.Max(2, player.LevelToUse / 3),
                Frequency = 20,
                ClientEffect = 4413,
                Icon = 4413,
                Name = "Echo's Regeneration",
                Range = 1500,
                SpellID = 99003,
                Target = eSpellTarget.REALM.ToString(),
                Type = eSpellType.HealOverTime.ToString(),
                Uninterruptible = true,
                MoveCast = true
            };

            Spell hot = new(spell, 50);
            SkillBase.AddScriptedSpell(GlobalSpellsLines.Mob_Spells, hot);
            return m_HealOverTimeBuffs[player.LevelToUse] = hot;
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