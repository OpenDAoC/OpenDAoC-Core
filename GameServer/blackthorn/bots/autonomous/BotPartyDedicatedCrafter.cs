using System;
using System.Numerics;

namespace DOL.GS.Bots
{
    public sealed partial class BotParty
    {
        private long _nextDedicatedFacilityCheck;

        internal void ConfigureDedicatedCrafter()
        {
            QuestsEnabled = false;
            TrialsEnabled = false;
            foreach (BotPlayer member in _members)
            {
                member.RetireUnusedCrafterStarterWeapons();
                member.Economy.ConfigureDedicated((eCraftingSkill)Row.CrafterProfession);
            }
        }

        private bool ThinkDedicatedCrafter(BotBrain brain, long elapsed, long now)
        {
            BotPlayer bot = Leader;
            if (bot == null) return true;
            if (now >= _nextPlan)
            {
                _nextPlan = now + PlanIntervalMilliseconds;
                QuestsEnabled = false; TrialsEnabled = false;
                if (Planner.Activity != BotActivity.InTown) SetActivity(BotActivity.InTown, "dedicated crafting");
                bot.Economy.Tick(now, canWork: EconomyEnabled && !Paused, enabled: EconomyEnabled && !Paused);
                if (EconomyEnabled && !Paused && !bot.Economy.Busy && now >= bot.Economy.NextVisitAt)
                {
                    // Deleted/moved facilities can be replaced by another loaded workshop.
                    // The shared region index is consulted only when beginning a new cycle.
                    if (now >= _nextDedicatedFacilityCheck)
                    {
                        _nextDedicatedFacilityCheck = now + 60_000;
                        int required = BotWorkshopSites.StationMask(bot.Economy.Profession);
                        Region region = WorldMgr.GetRegion(Town.Region);
                        if (!BotWorkshopSites.Covers(region, Town.Position, required, Realm, now))
                        {
                            WorldPoint? site = BotWorkshopSites.Find(bot.CurrentRegion, new(bot.X, bot.Y, bot.Z), required, Realm, now);
                            if (site.HasValue)
                            {
                                Row.TownRegion = site.Value.Region; Row.TownX = (int)site.Value.Position.X;
                                Row.TownY = (int)site.Value.Position.Y; Row.TownZ = (int)site.Value.Position.Z;
                                AutoBotManager.SaveParty(this);
                            }
                        }
                    }
                    bot.Economy.Begin(now);
                }
            }
            if (Paused || !EconomyEnabled) { brain.Halt(); return true; }
            if (bot.Economy.HandleMovement(brain, elapsed, now)) return true;
            // Waiting for a retry, supplies or bag cleanup still keeps this specialist
            // at its station. It never enters the hunting/quest/trial planner.
            if (bot.CurrentRegionID != Town.Region || Vector3.Distance(new(bot.X, bot.Y, bot.Z), Town.Position) > AbstractCraftingSkill.CRAFT_DISTANCE - 10)
            {
                bool arrived = false;
                Travel(brain, bot, Town, AbstractCraftingSkill.CRAFT_DISTANCE - 10, elapsed, ref arrived);
            }
            else brain.Halt();
            return true;
        }
    }
}
