using System;
using DOL.AI;
using DOL.AI.Brain;
using DOL.GS;

namespace DOL.GS
{
    public abstract class TimeDependentSpawnNpc : GameNPC
    {
        private const eFlags INACTIVE_FLAGS = eFlags.CANTTARGET | eFlags.DONTSHOWNAME | eFlags.PEACE;
        private const int VISIBILITY_DELAY_AFTER_CHARM = 120000; // 2 minutes

        private TimeDependentSpawnBrain _cachedBrain;
        private long _cachedBrainTick;
        private bool _cachedIsControlled;
        private long _cachedIsControlledTick;

        // Store visibility state in the NPC, not the brain
        public bool IsVisible { get; set; }
        private long _lastControlledTick;
        private bool _wasControlled;

        public new TimeDependentSpawnBrain Brain
        {
            get
            {
                long currentTick = GameLoop.GameLoopTime;
                if (_cachedBrain == null || _cachedBrainTick != currentTick)
                {
                    _cachedBrain = base.Brain as TimeDependentSpawnBrain;
                    _cachedBrainTick = currentTick;
                }
                return _cachedBrain;
            }
        }

        private bool IsControlled
        {
            get
            {
                long currentTick = GameLoop.GameLoopTime;
                if (_cachedIsControlledTick != currentTick)
                {
                    _cachedIsControlled = base.Brain is IControlledBrain;
                    _cachedIsControlledTick = currentTick;
                }
                return _cachedIsControlled;
            }
        }

        public override eFlags Flags
        {
            get
            {
                if (IsControlled || IsVisible)
                    return base.Flags;
                return base.Flags | INACTIVE_FLAGS;
            }
        }

        public override ushort Model
        {
            get
            {
                if (IsControlled || IsVisible)
                    return base.Model;
                return (ushort)1;
            }
        }

        public override bool AddToWorld()
        {
            SetOwnBrain(CreateBrain());

            // Initialize visibility based on time of day when first added to world
            // Default to visible if time system isn't initialized yet
            TimeDependentSpawnBrain brain = Brain;
            if (brain != null)
            {
                try
                {
                    IsVisible = brain.ShouldBeVisibleNow();
                }
                catch
                {
                    // If time system isn't ready during initialization, default to visible
                    IsVisible = true;
                }
            }

            return base.AddToWorld();
        }

        public override ABrain SetOwnBrain(ABrain brain)
        {
            ABrain oldBrain = base.SetOwnBrain(brain);

            // If a controlled brain is added, start the 2-minute delay
            if (brain is TimeDependentSpawnBrain && oldBrain is IControlledBrain)
            {
                _wasControlled = true;
                _lastControlledTick = GameLoop.GameLoopTime;
                IsVisible = true;
            }

            return oldBrain;
        }

        public override bool RemoveBrain(ABrain removeBrain)
        {
            // Detect when a controlled brain is being removed
            if (removeBrain is IControlledBrain)
            {
                _wasControlled = true;
                _lastControlledTick = GameLoop.GameLoopTime;
                IsVisible = true;
            }

            return base.RemoveBrain(removeBrain);
        }

        protected virtual ABrain CreateBrain()
        {
            throw new NotImplementedException();
        }

        public void UpdateVisibility()
        {
            if (IsControlled)
            {
                _wasControlled = true;
                _lastControlledTick = GameLoop.GameLoopTime;

                if (!IsVisible)
                {
                    IsVisible = true;
                    ClientService.CreateObjectForPlayers(this);
                }
            }
            else if (!InCombat)
            {
                bool delayActive = _wasControlled && (GameLoop.GameLoopTime - _lastControlledTick) < VISIBILITY_DELAY_AFTER_CHARM;

                if (!delayActive)
                {
                    _wasControlled = false; // Reset after delay expires
                    TimeDependentSpawnBrain brain = Brain;
                    if (brain != null)
                    {
                        bool previousVisibility = IsVisible;
                        IsVisible = brain.ShouldBeVisibleNow();

                        if (previousVisibility != IsVisible)
                            ClientService.CreateObjectForPlayers(this);
                    }
                }
                else if (!IsVisible)
                {
                    IsVisible = true;
                    ClientService.CreateObjectForPlayers(this);
                }
            }
        }
    }

    public class DaySpawn : TimeDependentSpawnNpc
    {
        protected override ABrain CreateBrain()
        {
            return new DaySpawnBrain();
        }
    }

    public class NightSpawn : TimeDependentSpawnNpc
    {
        protected override ABrain CreateBrain()
        {
            return new NightSpawnBrain();
        }
    }
}

namespace DOL.AI.Brain
{
    public abstract class TimeDependentSpawnBrain : StandardMobBrain
    {
        public override void Think()
        {
            if (Body is TimeDependentSpawnNpc timeDependent)
            {
                timeDependent.UpdateVisibility();
            }

            base.Think();
        }

        public bool ShouldBeVisibleNow()
        {
            return ShouldBeVisible();
        }

        protected virtual bool ShouldBeVisible()
        {
            throw new NotImplementedException();
        }
    }

    public class DaySpawnBrain : TimeDependentSpawnBrain
    {
        protected override bool ShouldBeVisible()
        {
            return !Body.CurrentRegion.IsNightTime;
        }
    }

    public class NightSpawnBrain : TimeDependentSpawnBrain
    {
        protected override bool ShouldBeVisible()
        {
            try
            {
                return Body.CurrentRegion.IsNightTime;
            }
            catch
            {
                // If time system isn't initialized, default to visible
                return true;
            }
        }
    }
}
