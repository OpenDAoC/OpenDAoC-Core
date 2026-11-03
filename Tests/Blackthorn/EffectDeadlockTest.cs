using DOL.GS.PlayerClass;
using NLog;
using NUnit.Framework;
using System.Threading;

namespace DOL.GS
{
    internal class EffectDeadlockTest : TestBase
    {
        private static readonly Logger log = LogManager.GetCurrentClassLogger();

        [TestCase]
        public void EffectCancellationWillNotDeadlock()
        {
            GamePlayer simulatedHealer = GamePlayer.CreateTestableGamePlayer(new ClassHealer());
            simulatedHealer.Name = "Healer";
            GamePlayer simulatedShaman = GamePlayer.CreateTestableGamePlayer(new ClassShaman());
            simulatedShaman.Name = "Shaman";

            const int DURATION = 200 * 60 * 60 * 1000;
            var healerBolster = 
                ECSGameEffectFactory.Create(new(simulatedHealer, DURATION, 1), static (in ECSGameEffectInitParams i) => new Blackthorn_BGBolsterECSEffect(i));
            ECSGameEffectFactory.Create(new(simulatedShaman, DURATION, 1), static (in ECSGameEffectInitParams i) => new Blackthorn_BGBolsterECSEffect(i));

            log.Info($"Healer bolster effect: {healerBolster.OwnerName} - {healerBolster.Name}");

            log.Info($"Found {simulatedHealer.effectListComponent.GetEffects().Count} effects on simulated healer");
            foreach(var effect in simulatedHealer.effectListComponent.GetEffects())
            {
                log.Info($"{effect.Name}");
            }
            log.Info($"Found {simulatedShaman.effectListComponent.GetEffects().Count} effects on simulated shaman");
            foreach (var effect in simulatedShaman.effectListComponent.GetEffects())
            {
                log.Info($"{effect.Name}");
            }
        }
    }
}
