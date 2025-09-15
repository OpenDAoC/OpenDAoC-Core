using System;
using DOL.GS;

namespace DOL.GS
{
    /// <summary>
    /// Represents a player-created crafting station that decays over time
    /// </summary>
    public class CraftingStation : GameStaticItem
    {
        private ECSGameTimer _decayTimer;
        private int _currentHealthPercent = 100;
        private GamePlayer _creator;
        private readonly object _decayLock = new object();

        public GamePlayer Creator 
        { 
            get => _creator; 
            set => _creator = value; 
        }

        public int CurrentHealthPercent 
        { 
            get => _currentHealthPercent; 
            private set => _currentHealthPercent = value; 
        }

        public CraftingStation() : base()
        {
            Name = "Crafting Station";
            Model = 481; // Default to lathe model, can be overridden
        }

        public override bool AddToWorld()
        {
            if (!base.AddToWorld())
                return false;

            StartDecayTimer();
            return true;
        }

        public override bool RemoveFromWorld()
        {
            StopDecayTimer();
            return base.RemoveFromWorld();
        }

        public override void Delete()
        {
            StopDecayTimer();
            base.Delete();
        }

        private void StartDecayTimer()
        {
            lock (_decayLock)
            {
                if (_decayTimer == null)
                {
                    _decayTimer = new ECSGameTimer(this);
                    _decayTimer.Callback = new ECSGameTimer.ECSTimerCallback(DecayTimerCallback);
                    _decayTimer.Start(10000); // 10 seconds
                }
            }
        }

        private void StopDecayTimer()
        {
            lock (_decayLock)
            {
                if (_decayTimer != null)
                {
                    _decayTimer.Stop();
                    _decayTimer = null;
                }
            }
        }

        private int DecayTimerCallback(ECSGameTimer timer)
        {
            lock (_decayLock)
            {
                // Reduce HP by 1%
                _currentHealthPercent = Math.Max(0, _currentHealthPercent - 1);

                // Notify nearby players of the decay
                if (_currentHealthPercent > 0)
                {
                    // Continue the timer for another 10 seconds
                    return 10000;
                }
                else
                {
                    // HP reached 0%, destroy the crafting station
                    GameLoopService.Instance.Post(static state =>
                    {
                        var station = (CraftingStation)state;
                        
                        // Notify nearby players
                        foreach (GamePlayer player in station.GetPlayersInRadius(1000))
                        {
                            player.Out.SendMessage($"The {station.Name} crumbles to dust.", 
                                eChatType.CT_System, eChatLoc.CL_SystemWindow);
                        }
                        
                        station.Delete();
                    }, this);

                    return 0; // Stop the timer
                }
            }
        }

        /// <summary>
        /// Gets a description of the crafting station's current condition
        /// </summary>
        /// <returns>Description string</returns>
        public string GetConditionDescription()
        {
            if (_currentHealthPercent >= 80)
                return "pristine condition";
            else if (_currentHealthPercent >= 60)
                return "good condition";
            else if (_currentHealthPercent >= 40)
                return "fair condition";
            else if (_currentHealthPercent >= 20)
                return "poor condition";
            else if (_currentHealthPercent > 0)
                return "very poor condition";
            else
                return "about to collapse";
        }

        public override string GetExamineMessage(GamePlayer player)
        {
            return $"You examine the {Name}. It appears to be in {GetConditionDescription()}.";
        }
    }
}
