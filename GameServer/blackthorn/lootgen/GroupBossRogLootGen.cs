using System;
using System.Collections.Generic;
using DOL.AI.Brain;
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
                if (mob is not GameGroupBoss)
                    return loot;

                if (Util.RandomDouble() * 100 >= Properties.GROUP_BOSS_ROG_CHANCE)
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
                EndgameRogResult result = EndgameRog.Generate(EndgameRogSource.EpicBossLoop, player.Realm, classForLoot, player);

                if (result?.Item != null)
                    loot.AddFixed(result.Item, 1);
            }
            catch (Exception e)
            {
                log.Error("Error generating group boss ROG loot", e);
            }

            return loot;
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
