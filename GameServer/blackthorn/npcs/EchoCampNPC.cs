using DOL.AI.Brain;
using DOL.Database;
using DOL.Events;
using DOL.GS;
using DOL.GS.Commands;
using DOL.GS.PacketHandler;
using DOL.GS.Spells;
using System;
using System.Collections.Generic;
using System.Linq;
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
        public bool DebugMode { get; set; } = false;
        public byte? DebugCampLevel { get; set; }

        private byte ScalingLevel => DebugCampLevel ?? Level;

        private static EchoService.EchoCamp CreateDebugCamp(byte level)
        {
            return new EchoService.EchoCamp(
                name: "[DEBUG CAMP]",
                members: new List<GameNPC>(),
                type: EchoCampType.PowerOverMana
            );
        }

        [CmdAttribute(
            "&echospawn",
            ePrivLevel.GM,
            "Spawn a debug Echo NPC",
            "/echospawn <level>")]
        public class EchoSpawnCommand : ICommandHandler
        {
            public void OnCommand(GameClient client, string[] args)
            {
                var player = client.Player;

                byte level = player.Level;
                if (args.Length > 1 && byte.TryParse(args[1], out var parsed))
                    level = parsed;

                var npc = new EchoCampNPC
                {
                    Name = "[DEBUG] Lost Soul",
                    Model = 822,
                    AliveModel = 48,
                    Level = level,
                    DebugMode = true,
                    DebugCampLevel = level,
                    Camp = CreateDebugCamp(level),

                    CurrentRegionID = player.CurrentRegionID,
                    X = player.X,
                    Y = player.Y,
                    Z = player.Z,
                    Heading = player.Heading,
                    Realm = player.Realm,
                    Flags = GameNPC.eFlags.PEACE
                };

                npc.SetOwnBrain(new EchoCampNPC.EchoCampNPCBrain());
                npc.AddToWorld();

                player.Out.SendMessage(
                    $"Spawned debug Echo NPC at camp level {level}.",
                    eChatType.CT_System,
                    eChatLoc.CL_SystemWindow);
            }
        }

        public override bool Interact(GamePlayer player)
        {
            if (Camp != null)
            {
                Camp.UpdateActivityTime();
            }

            if (DebugMode)
            {
                Model = AliveModel; // force "cleared" state
            }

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
                int killCount = Camp.GetKillProgress();
                int size = Camp.Members.Count;

                if (Camp.IsCleared())
                {
                    NotifyItsOver();
                }
                else
                {
                    string mobName = Camp.Name;

                    player.Out.SendMessage(
                        $"The haunting power of the curse continues to have a hold over me: {mobName} ({killCount} / {size})",
                        eChatType.CT_ScreenCenter_And_CT_System,
                        eChatLoc.CL_SystemWindow);
                }

                // Count remaining alive mobs for the walk behavior
                int aliveCount = Camp.Members.Count(m => m.IsAlive);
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

            // CAMP CLEARED � OFFER BLESSING OPTIONS
            if (!DebugMode && m_BlessedPlayers.Contains(player.InternalID))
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
                "[Echo's Thorn] Damage Shield\n"+
                "[Echo's Siphon] Lifetap Proc.\n" +
                "[Echo's Ruin] Direct Damage Proc.\n\n",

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

            if (Camp != null)
            {
                Camp.UpdateActivityTime();
            }

            if (!DebugMode && m_BlessedPlayers.Contains(player.InternalID))
            {
                SayTo(player, "I have already given you my blessing.");
                return true;
            }

            if (text == "jump" && player.Client.Account.PrivLevel >= (uint)ePrivLevel.GM)
            {
                var alive = Camp.Members.Where(a => a.IsAlive).ToList();
                SayTo(player, $"There are {Camp.Members.Count} monsters inside this camp, {alive.Count} are alive. Cporting you to a random one");
                if (alive.Count == 0)
                {
                    SayTo(player, $"There are none alive!");
                } else
                {
                    var rnd = alive[Util.Random(0, alive.Count - 1)];
                    player.MoveTo(rnd.CurrentRegionID, rnd.X, rnd.Y, rnd.Z, rnd.Heading);
                }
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

                case "Echo's Thorn":
                    SayTo(player, "Let your enemies cruelty turn upon them.");
                    chosenSpell = DamageShieldBuff(player);
                    break;

                case "Echo's Siphon":
                    SayTo(player, "May your enemies life sustain you.");
                    chosenSpell = LifetapProcBuff(player);
                    break;

                case "Echo's Ruin":
                    SayTo(player, "All things must end.");
                    chosenSpell = DirectDamageProcBuff(player);
                    break;

                default:
                    return false;
            }

            // Cast on player
            CastSpell(chosenSpell, SkillBase.GetSpellLine(GlobalSpellsLines.Lost_Soul));

            // Cast on pet if one exists
            ApplyBuffToPet(player, chosenSpell);

            // Lock player out after choice
            if (!DebugMode)
            {
                m_BlessedPlayers.Add(player.InternalID);
            }
            return true;
        }

        private void ApplyBuffToPet(GamePlayer player, Spell spell)
        {
            if (player.ControlledBrain?.Body is GameLiving pet && pet.IsAlive)
            {
                TargetObject = pet;
                CastSpell(spell, SkillBase.GetSpellLine(GlobalSpellsLines.Lost_Soul));
            }
        }

        public override void Delete()
        {
            if (VisualMob != null && VisualMob.ObjectState == eObjectState.Active)
            {
                VisualMob.RemoveFromWorld();
                VisualMob = null;
            }

            //Clean up event handlers
            if (Camp != null)
            {
                foreach (var mob in Camp.Members)
                {
                    GameEventMgr.RemoveHandler(mob, GameLivingEvent.Dying, new DOLEventHandler(EchoService.Instance.OnCampMobDying));
                }
            }

            Camp = null;
            base.Delete();
        }

        // ================= SPELLS =================

        private readonly Dictionary<byte, Spell> m_PowerRegenBuffs = new();
        private Spell PowerRegenBuff(GamePlayer player)

        {
            byte camplevel = ScalingLevel;

            if (m_PowerRegenBuffs.TryGetValue(camplevel, out var s))
                return s;

            DbSpell spell = new()
            {
                AllowAdd = false,
                CastTime = 1,
                Duration = 60 * 30,
                Value = Math.Max(1, camplevel / 10),
                ClientEffect = 980,
                Icon = 980,
                Name = "Echo's Vigor",
                Range = 1500,
                SpellID = 99002,
                Target = eSpellTarget.REALM.ToString(),
                Type = eSpellType.PowerRegenBuff.ToString(),
                Uninterruptible = true,
                MoveCast = true
            };

            Spell pom = new(spell, 50);
            SkillBase.AddScriptedSpell(GlobalSpellsLines.Lost_Soul, pom);
            return m_PowerRegenBuffs[camplevel] = pom;
        }

        private readonly Dictionary<byte, Spell> m_damageAddBuffs = new();
        private Spell DamageAddBuff(GamePlayer player)
        {
            byte camplevel = ScalingLevel;
            if (m_damageAddBuffs.TryGetValue(camplevel, out var s))
                return s;

            DbSpell spell = new()
            {
                AllowAdd = false,
                CastTime = 1,
                Duration = 60 * 30,
                Damage = Math.Max(2, camplevel / 5),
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
            SkillBase.AddScriptedSpell(GlobalSpellsLines.Lost_Soul, dab);
            return m_damageAddBuffs[camplevel] = dab;
        }

        private readonly Dictionary<byte, Spell> m_HealthRegenBuffs = new();
        private Spell HealthRegenBuff(GamePlayer player)
        {
            byte camplevel = ScalingLevel;
            if (m_HealthRegenBuffs.TryGetValue(camplevel, out var s))
                return s;

            DbSpell spell = new()
            {
                AllowAdd = false,
                CastTime = 1,
                Duration = 60 * 30,
                Value = Math.Max(2, camplevel / 3),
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
            SkillBase.AddScriptedSpell(GlobalSpellsLines.Lost_Soul, hot);
            return m_HealthRegenBuffs[camplevel] = hot;
        }

        private readonly Dictionary<byte, Spell> m_lifetapProcBuff = new();
        private Spell LifetapProcBuff(GamePlayer player)
        {
            byte camplevel = ScalingLevel;
            if (m_lifetapProcBuff.TryGetValue(camplevel, out var s))
                return s;
            Spell procSpell = LifetapProcSpell(player);
            DbSpell spell = new()
            {
                AllowAdd = false,
                CastTime = 1,
                Duration = 60 * 30,
                Frequency = 30,             //proc chance %
                Value = procSpell.ID,       //hook to proc spell
                ClientEffect = 9626,
                Icon = 9626,
                Name = "Echo's Siphon",
                Range = 1500,
                SpellID = 99004,
                Target = eSpellTarget.REALM.ToString(),
                Type = eSpellType.OffensiveProc.ToString(),
                DamageType = (int)eDamageType.Spirit,
                Uninterruptible = true,
                MoveCast = true
            };

            Spell ltb = new(spell, 50);
            SkillBase.AddScriptedSpell(GlobalSpellsLines.Lost_Soul, ltb);
            return m_damageAddBuffs[camplevel] = ltb;
        }

        private readonly Dictionary<byte, Spell> m_lifetapProcSpell = new();
        private Spell LifetapProcSpell(GamePlayer player)
        {
            byte camplevel = ScalingLevel;
            if (m_lifetapProcSpell.TryGetValue(camplevel, out var s))
                return s;

            DbSpell spell = new()
            {
                AllowAdd = false,
                CastTime = 0,
                Damage = Math.Max(5, (camplevel - 5) / 45) * 41,
                Value = -100,
                ClientEffect = 10081,
                Icon = 10081,
                Name = "Echo's Siphon Proc",
                Range = 300,
                SpellID = 99005,
                LifeDrainReturn = 50,
                Target = eSpellTarget.ENEMY.ToString(),
                Type = eSpellType.Lifedrain.ToString(),
                DamageType = (int)eDamageType.Spirit,
                Uninterruptible = true,
                MoveCast = true
            };
          
            Spell ltp = new(spell, 50);
            SkillBase.AddScriptedSpell(GlobalSpellsLines.Lost_Soul, ltp);
            return m_lifetapProcSpell[camplevel] = ltp;
        }

        private readonly Dictionary<byte, Spell> m_damageShieldBuffs = new();
        private Spell DamageShieldBuff(GamePlayer player)
        {
            byte camplevel = ScalingLevel;
            if (m_damageShieldBuffs.TryGetValue(camplevel, out var s))
                return s;

            DbSpell spell = new()
            {
                AllowAdd = false,
                CastTime = 1,
                Duration = 60 * 30,
                Damage = Math.Max(0.1, (camplevel - 5) / 45.0) * 12.8,
                ClientEffect = 5277,
                Icon = 5277,
                Name = "Echo's Thorn",
                SpellID = 99006,
                Target = eSpellTarget.REALM.ToString(),
                Type = eSpellType.DamageShield.ToString(),
                DamageType = (int)eDamageType.Spirit,
                Uninterruptible = true,
                MoveCast = true
            };

            Spell dsb = new(spell, 50);
            SkillBase.AddScriptedSpell(GlobalSpellsLines.Lost_Soul, dsb);
            return m_damageAddBuffs[camplevel] = dsb;
        }

        private readonly Dictionary<byte, Spell> m_DirectDamageProcBuff = new();
        private Spell DirectDamageProcBuff(GamePlayer player)
        {
            byte camplevel = ScalingLevel;
            if (m_DirectDamageProcBuff.TryGetValue(camplevel, out var s))
                return s;
            Spell procSpellDD = DirectDamageProcSpell(player);
            DbSpell spell = new()
            {
                AllowAdd = false,
                CastTime = 1,
                Duration = 60 * 30,
                Frequency = 25,             //proc chance %
                Value = procSpellDD.ID,       //hook to proc spell
                ClientEffect = 1568,
                Icon = 14877,
                Name = "Echo's Ruin",
                Range = 1500,
                SpellID = 99007,
                Target = eSpellTarget.REALM.ToString(),
                Type = eSpellType.OffensiveProc.ToString(),
                DamageType = (int)eDamageType.Spirit,
                Uninterruptible = true,
                MoveCast = true
            };

            Spell dds = new(spell, 50);
            SkillBase.AddScriptedSpell(GlobalSpellsLines.Lost_Soul, dds);
            return m_damageAddBuffs[camplevel] = dds;
        }

        private readonly Dictionary<byte, Spell> m_DirectDamageProcSpell = new();
        private Spell DirectDamageProcSpell(GamePlayer player)
        {
            byte camplevel = ScalingLevel;
            if (m_DirectDamageProcSpell.TryGetValue(camplevel, out var s))
                return s;

            DbSpell spell = new()
            {
                AllowAdd = false,
                CastTime = 3,
                Duration = 0,
                Damage = Math.Max(5, 5 + (camplevel - 5) * (115.0 / 45.0)),
                Range = 300,    
                ClientEffect = 7509,
                Icon = 7509,
                Name = "Echo's Ruin Proc",
                SpellID = 99008,
                Target = eSpellTarget.ENEMY.ToString(),
                Type = eSpellType.DirectDamage.ToString(),
                DamageType = (int)eDamageType.Spirit,
                Uninterruptible = true,
                MoveCast = true
            };

            Spell ddp = new(spell, 50);
            SkillBase.AddScriptedSpell(GlobalSpellsLines.Lost_Soul, ddp);
            return m_DirectDamageProcSpell[camplevel] = ddp;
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
