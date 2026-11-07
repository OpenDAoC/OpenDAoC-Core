using System.Numerics;

namespace DOL.GS.Bots
{
    /// <summary>
    /// A cast the server would refuse for line of sight makes the bot path towards its target for a second
    /// before trying again, instead of standing and failing. Costs one LoS check per attempt (at most one a second).
    /// </summary>
    public sealed partial class BotBrain
    {
        private const int LosWalkMilliseconds = 1000;
        private const int LosWalkStopDistance = 100;

        private GameObject _losWalkTarget;
        private long _losWalkUntil;

        private bool WalkingForLineOfSight(Spell spell, GameLiving target)
        {
            if (target == null || target == _bot || !spell.RequiresLosCheck())
                return false;

            long now = GameLoop.GameLoopTime;
            if (target != _losWalkTarget || now >= _losWalkUntil)
            {
                if (!ServerLineOfSight.IsAuthoritative(_bot, target) || ServerLineOfSight.HasLineOfSight(_bot, target))
                {
                    _losWalkTarget = null;
                    return false;
                }

                _losWalkTarget = target;
                _losWalkUntil = now + LosWalkMilliseconds;
                StandUp();
                if (_bot.attackComponent.AttackState)
                    _bot.attackComponent.StopAttack();
            }

            MoveTowards(new Vector3(target.X, target.Y, target.Z), LosWalkStopDistance, ThinkInterval);
            return true;
        }
    }
}
