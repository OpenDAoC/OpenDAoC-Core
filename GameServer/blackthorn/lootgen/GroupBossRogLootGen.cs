using System;
using System.Collections.Generic;
using DOL.AI.Brain;
using DOL.GS.Quests;
using DOL.GS.Scripts;
using DOL.GS.ServerProperties;

namespace DOL.GS
{
    public class GroupBossRogLootGen : LootGeneratorBase
    {
        private static readonly Logging.Logger log = Logging.LoggerManager.Create(System.Reflection.MethodBase.GetCurrentMethod().DeclaringType);

        public override LootList GenerateLoot(GameNPC mob, GameObject killer)
        {
            LootList loot = base.GenerateLoot(mob, killer);

            try
            {
                EndgameRogSource? source = GetSource(mob);

                if (source == null)
                    return loot;

                if (Util.RandomDouble() * 100 >= GetChance(source.Value))
                    return loot;

                GamePlayer player = killer as GamePlayer;

                if (killer is GameNPC npc && npc.Brain is IControlledBrain)
                    player = ((ControlledMobBrain)npc.Brain).GetPlayerOwner();

                if (player == null)
                    return loot;

                if (player.Group != null)
                {
                    GamePlayer member = GetRandomMemberFromGroup(player.Group);

                    if (member != null)
                        player = member;
                }

                eCharacterClass classForLoot = (eCharacterClass)player.CharacterClass.ID;
                EndgameRogResult result = EndgameRog.Generate(source.Value, player.Realm, classForLoot, player);

                if (result?.Item != null)
                    loot.AddFixed(result.Item, 1);
            }
            catch (Exception e)
            {
                log.Error("Error generating group boss ROG loot", e);
            }

            return loot;
        }

        private static EndgameRogSource? GetSource(GameNPC mob)
        {
            if (mob is Legion or GameDragon)
                return EndgameRogSource.LegionDragon;

            if (mob is PrinceBaalorien or PrinceAsmoien or PrinceAbdin or PrincessNahemah)
                return EndgameRogSource.DfPrinces;

            if (mob is GameGroupBoss)
                return EndgameRogSource.EpicBossLoop;

            if (!NamedKillGoalRule.IsFrontierZone(mob.CurrentZone))
                return null;

            if (mob is GameEpicBoss)
                return EndgameRogSource.FzBoss;

            if (mob.Level < EndgameRog.FrontierMobMinimumLevel)
                return null;

            return mob.IsNamed ? EndgameRogSource.Fz50Named : EndgameRogSource.Fz50Unnamed;
        }

        private static double GetChance(EndgameRogSource source)
        {
            return source switch
            {
                EndgameRogSource.Fz50Unnamed => Properties.FZ50_UNNAMED_ROG_CHANCE,
                EndgameRogSource.Fz50Named => Properties.FZ50_NAMED_ROG_CHANCE,
                EndgameRogSource.EpicBossLoop => Properties.GROUP_BOSS_ROG_CHANCE,
                EndgameRogSource.FzBoss => Properties.FZ_BOSS_ROG_CHANCE,
                EndgameRogSource.DfPrinces => Properties.DF_PRINCE_ROG_CHANCE,
                EndgameRogSource.LegionDragon => Properties.LEGION_DRAGON_ROG_CHANCE,
                EndgameRogSource.KingsOrder => Properties.KINGS_ORDER_ROG_CHANCE,
                _ => 0
            };
        }

        private static GamePlayer GetRandomMemberFromGroup(Group group)
        {
            List<GamePlayer> members = new List<GamePlayer>();

            foreach (GamePlayer member in group.GetMembersInTheGroup())
                members.Add(member);

            if (members.Count == 0)
                return null;

            return members[Util.Random(members.Count - 1)];
        }
    }
}
