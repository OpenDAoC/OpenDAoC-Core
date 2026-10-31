namespace DOL.GS.Bots
{
    public sealed partial class BotParty
    {
        private long _workshopAt;
        private bool _workshopStarted;
        private long _economyVisitAfter;
        private WorldPoint? _workshopTown;
        internal WorldPoint TownDestination => _workshopTown ?? Town;
        public bool EconomyEnabled { get; set; } = true;

        internal void ReleaseEconomyAfterDespawn()
        {
            _workshopTown = null;
            _workshopStarted = false;
            _workshopAt = 0;
            _economyVisitAfter = 0;
        }

        private bool WantsEconomyVisit(long now)
        {
            if (!EconomyEnabled || now < _economyVisitAfter || Paused) return false;
            foreach (BotPlayer member in _members) if (member.Economy.WantsVisit(now)) return true;
            return false;
        }
        private void UpdateEconomy(long now)
        {
            bool workshop = EconomyEnabled && !Paused && Planner.Activity == BotActivity.InTown && _townStep == 2 && !AnyFighting;
            foreach (BotPlayer member in _members)
            {
                member.QuestClient.Tick(member, now, Planner.Activity == BotActivity.Questing, allowPolling: false);
                member.Economy.Tick(now, workshop, EconomyEnabled && !Paused);
            }
            bool restingInTown = Planner.Activity == BotActivity.Resting && Planner.ResumeAfterRest == BotActivity.InTown;
            if (Planner.Activity != BotActivity.InTown && !restingInTown && _workshopStarted)
            {
                foreach (BotPlayer member in _members) member.Economy.StopVisit(now);
                _workshopStarted = false;
            }
        }
        private bool DoWorkshop(BotBrain brain, long elapsed, long now)
        {
            if (!EconomyEnabled) return false;
            if (!_workshopStarted)
            {
                _workshopStarted = true; _workshopAt = now;
                _economyVisitAfter = now + BotEconomyPolicy.VisitInterval;
                foreach (BotPlayer member in _members) member.Economy.Begin(now);
            }
            if (now - _workshopAt > BotEconomyPolicy.VisitDuration + 15_000)
            {
                foreach (BotPlayer member in _members) member.Economy.StopVisit(now);
                return false;
            }
            bool busy = false;
            foreach (BotPlayer member in _members) if (member.Economy.Busy) { busy = true; break; }
            if (!busy) return false;
            if (!Leader.Economy.HandleMovement(brain, elapsed, now))
            {
                // Finished shoppers wait at their party's existing town home, rather
                // than blocking the merchant while a specialist works independently.
                WorldPoint town = TownDestination;
                if (!Leader.Economy.Busy && Leader.CurrentRegionID == town.Region
                    && System.Numerics.Vector3.Distance(new(Leader.X, Leader.Y, Leader.Z), town.Position) > TownArriveRadius)
                    brain.WalkTo(town.Position, TownArriveRadius, elapsed);
                else brain.Halt();
            }
            return true;
        }
        internal bool EconomyMovement(BotPlayer member, BotBrain brain, long elapsed, long now)
        {
            if (!EconomyEnabled || Paused) return false;
            if (member.Economy.WaitingForEnhancement) { brain.Halt(); return true; }
            return Planner.Activity == BotActivity.InTown && _townStep == 2 && member.Economy.HandleMovement(brain, elapsed, now);
        }
    }
}
