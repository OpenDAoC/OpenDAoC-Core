using System;
using System.Collections.Generic;
using System.Numerics;
using DOL.GS.PacketHandler.Client.v168;
using OpenDAoC.Pathing;

namespace DOL.GS.Bots
{
    /// <summary>
    /// Off-mesh links (ladders) on a bot's navmesh path. NPCs cross them by committing to the link end
    /// (<see cref="Pathfinder"/>); bots used to drop the link flags and then had their step off the mesh
    /// refused by <see cref="BotMovementSafety.TryConstrainStep"/>, so they stood at the ladder foot.
    /// A bot now climbs a link in a straight line in the client's climbing pose, as a player does.
    /// </summary>
    public sealed partial class BotBrain
    {
        /// <summary>The client climbs a ladder at 85 units a second at full speed.</summary>
        private const int ClimbSpeed = 85;
        private const float LinkStartReach = Pathfinder.NODE_REACHED_DISTANCE;
        private const PlayerPositionUpdateHandler.StateFlags ClimbingPose = PlayerPositionUpdateHandler.StateFlags.CLIMBING;

        internal readonly record struct OffMeshLink(Vector3 From, Vector3 To)
        {
            /// <summary>Mostly up or down: a ladder, climbed in the climbing pose. Otherwise a jump across.</summary>
            public bool IsLadder => Math.Abs(To.Z - From.Z) > Vector2.Distance(new(From.X, From.Y), new(To.X, To.Y));
        }

        // The off-mesh links on _path, in path order; set and cleared with it.
        private readonly List<OffMeshLink> _links = new();
        private OffMeshLink? _climb;
        private long _lastClimbStepAt;

        internal bool IsClimbing => _climb.HasValue;

        /// <summary>
        /// Off-mesh links in a straight path: a Jump-flagged node starts one, and it ends at the next node
        /// that is not flagged (as <see cref="Pathfinder"/> reads them). Null when the path has none.
        /// </summary>
        private static List<OffMeshLink> FindLinks(WrappedPathfindingNode[] nodes, int count)
        {
            List<OffMeshLink> links = null;
            for (int i = 0; i < count; i++)
            {
                if ((nodes[i].Flags & EDtPolyFlags.Jump) == 0)
                    continue;
                int end = i + 1;
                while (end < count && (nodes[end].Flags & EDtPolyFlags.Jump) != 0)
                    end++;
                if (end >= count)
                    break;
                (links ??= new()).Add(new OffMeshLink(nodes[i].Position, nodes[end].Position));
                i = end - 1;
            }
            return links;
        }

        /// <summary>
        /// At the start of a link on the path: commit to it. Drops the path up to the link end (the rest is
        /// walked on afterwards) and any replot still running, which started before the climb.
        /// </summary>
        private bool TryStartClimb(Vector3 position, long now)
        {
            for (int i = 0; i < _links.Count; i++)
            {
                OffMeshLink link = _links[i];
                if (Vector3.DistanceSquared(position, link.From) > LinkStartReach * LinkStartReach)
                    continue;
                int end = _path.FindIndex(point => Vector3.DistanceSquared(point, link.To) <= 1);
                if (end < 0)
                    continue;

                _path.RemoveRange(0, end + 1);
                _links.RemoveRange(0, i + 1);
                _pathGeneration++;
                _climb = link;
                _lastClimbStepAt = now;
                if (link.IsLadder)
                    _bot.StateFlags = (_bot.StateFlags & ~ClimbingPose) | ClimbingPose;
                if (Vector2.DistanceSquared(new(position.X, position.Y), new(link.To.X, link.To.Y)) > 1)
                    _bot.Heading = _bot.GetHeading((int) link.To.X, (int) link.To.Y);
                _bot.OnHeadingPacketReceived();
                return true;
            }
            return false;
        }

        /// <summary>One game tick along the committed link, whatever the brain wants meanwhile.</summary>
        private void ClimbStep(long now)
        {
            if (_climb is not OffMeshLink link)
                return;

            long elapsed = Math.Clamp(now - _lastClimbStepAt, 0, 500);
            _lastClimbStepAt = now;
            Vector3 position = _bot.movementComponent.PacketPosition;
            Vector3 delta = link.To - position;
            float distance = delta.Length();
            float speed = link.IsLadder ? ClimbSpeed : Math.Max(1, (int) _bot.MaxSpeed);
            float step = speed * elapsed / 1000f;
            Vector3 next = distance <= step ? link.To : position + delta / distance * step;

            if (_bot.CurrentRegion?.GetZone((int) next.X, (int) next.Y) == null)
            {
                EndClimb();
                return;
            }

            if (link.IsLadder)
            {
                // A climbing client reports no ground speed, only how fast it goes up or down.
                _bot.CurrentSpeed = 0;
                _bot.FallSpeed = (short) (Math.Sign(delta.Z) * ClimbSpeed);
            }
            else
                _bot.CurrentSpeed = (short) speed;
            _stuckCheckPosition = next;
            _stuckCheckTime = now;
            _lastPositionBroadcast = now;
            _bot.OnPositionUpdateFromPacket(next);

            if (next == link.To)
                EndClimb();
        }

        private void EndClimb()
        {
            if (_climb == null)
                return;
            _climb = null;
            ClearClimbingPose();
            _bot.CurrentSpeed = _moving ? (short) _speed : (short) 0;
            if (_bot.CurrentRegion?.GetZone(_bot.X, _bot.Y) != null)
                _bot.OnPositionUpdateFromPacket(_bot.movementComponent.PacketPosition);
        }

        // Only the whole pose: dead and sitting share its bits.
        private void ClearClimbingPose()
        {
            if ((_bot.StateFlags & ClimbingPose) == ClimbingPose)
                _bot.StateFlags &= ~ClimbingPose;
            _bot.FallSpeed = 0;
        }

        /// <summary>A teleport or death ends a climb where the bot is; nothing more is walked.</summary>
        private void CancelClimb()
        {
            if (_climb == null)
                return;
            _climb = null;
            ClearClimbingPose();
        }
    }
}
