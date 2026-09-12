using System;
using System.Collections.Generic;
using System.Runtime.CompilerServices;
using System.Threading;
using DOL.Events;
using DOL.GS.Keeps;
using DOL.GS.PacketHandler;
using DOL.GS.ServerProperties;

namespace DOL.GS
{
	/// <summary>
	/// Applies a stealth spec penalty to stealthers clustered with same-realm stealth-specced allies.
	///
	/// Everything is computed here, on a slow tick, and cached on <see cref="StealthCrowdPenaltyECSEffect"/>.
	/// The alternative - a radius scan per stealther, or any work inside <see cref="GamePlayer.CanDetect"/> -
	/// would run once per observer/stealther pair in the visibility hot path, which is far too expensive.
	/// Stealth-capable players are registered at world entry rather than scanned for per tick, since owning
	/// the stealth spec line is fixed by class and so can never go stale from training or a respec. That
	/// registry is bucketed by region and realm once per full cycle and reused by every sub-tick, and only
	/// for RvR regions holding a processed player - a stealther outside RvR builds no penalty and only
	/// decays. The work is spread over sub-ticks in stable per-player buckets, so the load isn't a single
	/// burst every interval.
	///
	/// The penalty only starts building once the cluster reaches <see cref="CROWD_THRESHOLD"/> allies on top
	/// of the stealther, and then only after a <see cref="GRACE_DURATION_MS"/> grace period signalled by the
	/// "Exposed" countdown effect. The penalty moves toward its target by one step per tick, so a stealther
	/// walking past a camped group is only lightly penalized, and the decay keeps running while unstealthed
	/// so toggling stealth can't clear it.
	///
	/// The same tick also handles enemy assassin sense: two solo assassins of opposing realms within
	/// <see cref="ASSASSIN_SENSE_RADIUS"/> of each other are each told once that an enemy assassin is near.
	/// </summary>
	public sealed class StealthCrowdPenaltyService : GameServiceBase
	{
		private const int TICK_INTERVAL_MS = 5000;
		private const int BUCKET_COUNT = 5;
		private const int SUB_TICK_INTERVAL_MS = TICK_INTERVAL_MS / BUCKET_COUNT;
		private const int CROWD_RADIUS = 2000;
		private const int KEEP_SUPPRESSION_RADIUS = 2000;
		private const int CROWD_THRESHOLD = 3;
		private const int GRACE_DURATION_MS = 90000;
		private const int ASSASSIN_SENSE_RADIUS = 1500;
		private const string ASSASSIN_SENSE_MESSAGE = "You sense the presence of an enemy assassin nearby.";

		public static StealthCrowdPenaltyService Instance { get; } = new();

		private readonly Lock _lock = new();
		private readonly HashSet<GamePlayer>[] _stealthedPlayers = new HashSet<GamePlayer>[BUCKET_COUNT];
		private readonly HashSet<GamePlayer> _stealthCapablePlayers = new();
		private readonly Dictionary<GamePlayer, StealthCrowdPenaltyECSEffect>[] _effects = new Dictionary<GamePlayer, StealthCrowdPenaltyECSEffect>[BUCKET_COUNT];
		private readonly Dictionary<GamePlayer, long>[] _graceExpiry = new Dictionary<GamePlayer, long>[BUCKET_COUNT];
		private readonly Dictionary<GamePlayer, HashSet<GamePlayer>> _sensedAssassins = new();
		private readonly Dictionary<ushort, List<Point3D>> _keepPositionsByRegion = new();
		private Dictionary<Region, Dictionary<eRealm, List<GamePlayer>>> _speccedByRegion;
		private long _nextTick;
		private int _bucketIndex;

		static StealthCrowdPenaltyService()
		{
			GameEventMgr.AddHandler(GamePlayerEvent.GameEntered, OnGameEntered);
			GameEventMgr.AddHandler(GamePlayerEvent.Quit, OnPlayerQuit);
		}

		private StealthCrowdPenaltyService()
		{
			for (int i = 0; i < BUCKET_COUNT; i++)
			{
				_stealthedPlayers[i] = new HashSet<GamePlayer>();
				_effects[i] = new Dictionary<GamePlayer, StealthCrowdPenaltyECSEffect>();
				_graceExpiry[i] = new Dictionary<GamePlayer, long>();
			}
		}	
		private static bool IsStaffmember(GamePlayer player)
		{
			return player?.Client?.Account != null && player.Client.Account.PrivLevel > 1;
		}

		private static void OnGameEntered(DOLEvent e, object sender, EventArgs args)
		{
			if (sender is GamePlayer player && player.HasSpecialization(Specs.Stealth))
				Instance.RegisterStealthCapablePlayer(player);
		}

		// ECS effects aren't cancelled at logout, so the effect's OnStopEffect can't be relied on to
		// unregister; clear every registry here to avoid holding on to quit players.
		private static void OnPlayerQuit(DOLEvent e, object sender, EventArgs args)
		{
			if (sender is GamePlayer player)
				Instance.RemovePlayer(player);
		}

		public void RegisterStealthCapablePlayer(GamePlayer player)
		{
			lock (_lock)
			{
				_stealthCapablePlayers.Add(player);
			}
		}

		public void RemovePlayer(GamePlayer player)
		{
			int bucket = GetBucket(player);

			lock (_lock)
			{
				_stealthCapablePlayers.Remove(player);
				_stealthedPlayers[bucket].Remove(player);
				_effects[bucket].Remove(player);
				_graceExpiry[bucket].Remove(player);

				if (_sensedAssassins.Remove(player, out HashSet<GamePlayer> sensed))
				{
					foreach (GamePlayer other in sensed)
					{
						if (_sensedAssassins.TryGetValue(other, out HashSet<GamePlayer> otherSensed))
							otherSensed.Remove(player);
					}
				}
			}
		}

		public void RegisterStealthedPlayer(GamePlayer player)
		{
			int bucket = GetBucket(player);

			lock (_lock)
			{
				_stealthedPlayers[bucket].Add(player);
			}
		}

		public void UnregisterStealthedPlayer(GamePlayer player)
		{
			int bucket = GetBucket(player);

			lock (_lock)
			{
				_stealthedPlayers[bucket].Remove(player);
			}
		}

		public void RegisterEffect(StealthCrowdPenaltyECSEffect effect)
		{
			if (effect.OwnerPlayer == null)
				return;

			int bucket = GetBucket(effect.OwnerPlayer);

			lock (_lock)
			{
				_effects[bucket][effect.OwnerPlayer] = effect;
			}
		}

		public void UnregisterEffect(StealthCrowdPenaltyECSEffect effect)
		{
			if (effect.OwnerPlayer == null)
				return;

			int bucket = GetBucket(effect.OwnerPlayer);

			lock (_lock)
			{
				if (_effects[bucket].TryGetValue(effect.OwnerPlayer, out StealthCrowdPenaltyECSEffect registered) && registered == effect)
					_effects[bucket].Remove(effect.OwnerPlayer);
			}
		}

		public override void Tick()
		{
			if (!GameServiceUtils.ShouldTick(_nextTick))
				return;

			_nextTick = GameLoop.GameLoopTime + SUB_TICK_INTERVAL_MS;

			int bucket = _bucketIndex;
			_bucketIndex = (_bucketIndex + 1) % BUCKET_COUNT;

			HashSet<GamePlayer> toProcess = new();
			Dictionary<Region, Dictionary<eRealm, List<GamePlayer>>> speccedByRegion;
			
			lock (_lock)
			{
				foreach (GamePlayer player in _stealthedPlayers[bucket])
					toProcess.Add(player);

				foreach (GamePlayer player in _effects[bucket].Keys)
					toProcess.Add(player);

				foreach (GamePlayer player in _graceExpiry[bucket].Keys)
					toProcess.Add(player);

				foreach (GamePlayer player in _stealthCapablePlayers)
				{
					if (player.CharacterClass?.IsAssassin == true && GetBucket(player) == bucket)
						toProcess.Add(player);
				}

				if (bucket == 0 || _speccedByRegion == null)
					_speccedByRegion = BuildSpeccedPlayers();

				speccedByRegion = _speccedByRegion;
			}

			if (toProcess.Count == 0)
				return;

			Dictionary<Region, List<GamePlayer>> playersByRegion = new();

			foreach (GamePlayer player in toProcess)
			{
				if (player.ObjectState is not GameObject.eObjectState.Active || player.CurrentRegion == null)
					continue;

				if (!playersByRegion.TryGetValue(player.CurrentRegion, out List<GamePlayer> regionPlayers))
				{
					regionPlayers = new List<GamePlayer>();
					playersByRegion[player.CurrentRegion] = regionPlayers;
				}

				regionPlayers.Add(player);
			}

			foreach (var pair in playersByRegion)
			{
				speccedByRegion.TryGetValue(pair.Key, out Dictionary<eRealm, List<GamePlayer>> speccedByRealm);
				ProcessRegion(pair.Key, pair.Value, speccedByRealm);
			}
		}

		private static int GetBucket(GamePlayer player)
		{
			return (RuntimeHelpers.GetHashCode(player) & int.MaxValue) % BUCKET_COUNT;
		}

		// Caller must hold `_lock`. The region set is taken from every bucket, not just the one being
		// ticked, because later sub-ticks reuse this and process regions the current bucket doesn't cover.
		private Dictionary<Region, Dictionary<eRealm, List<GamePlayer>>> BuildSpeccedPlayers()
		{
			Dictionary<Region, Dictionary<eRealm, List<GamePlayer>>> speccedByRegion = new();

			for (int i = 0; i < BUCKET_COUNT; i++)
			{
				foreach (GamePlayer player in _stealthedPlayers[i])
					AddRegion(speccedByRegion, player);

				foreach (GamePlayer player in _effects[i].Keys)
					AddRegion(speccedByRegion, player);

				foreach (GamePlayer player in _graceExpiry[i].Keys)
					AddRegion(speccedByRegion, player);
			}

			foreach (GamePlayer player in _stealthCapablePlayers)
			{
				if (player.CharacterClass?.IsAssassin == true)
					AddRegion(speccedByRegion, player);
			}

			if (speccedByRegion.Count == 0)
				return speccedByRegion;

            foreach (GamePlayer candidate in _stealthCapablePlayers)
            {
                // Skip but never remove: a player mid region change is briefly inactive, and GameEntered
                // won't fire again to re-register them. Quit handles removal.
                if (candidate.ObjectState is not GameObject.eObjectState.Active || !IsInRvR(candidate) || IsStaffmember(candidate))
                    continue;

                if (!speccedByRegion.TryGetValue(candidate.CurrentRegion, out Dictionary<eRealm, List<GamePlayer>> byRealm))
                    continue;

                if (!byRealm.TryGetValue(candidate.Realm, out List<GamePlayer> realmPlayers))
                {
                    realmPlayers = new List<GamePlayer>();
                    byRealm[candidate.Realm] = realmPlayers;
                }

                realmPlayers.Add(candidate);
            }

            return speccedByRegion;
		}

		private static void AddRegion(Dictionary<Region, Dictionary<eRealm, List<GamePlayer>>> speccedByRegion, GamePlayer player)
		{
			if (player.ObjectState is not GameObject.eObjectState.Active)
				return;

			Region region = player.CurrentRegion;

			if (region == null || !IsInRvR(player) || speccedByRegion.ContainsKey(region))
				return;

			speccedByRegion[region] = new Dictionary<eRealm, List<GamePlayer>>();
		}

        private void ProcessRegion(Region region, List<GamePlayer> players, Dictionary<eRealm, List<GamePlayer>> speccedByRealm)
        {
            List<Point3D> keepPositions = GetKeepPositions(region);
            int perStealther = Properties.STEALTH_CROWD_PENALTY_PER_STEALTHER;
            int step = Math.Max(1, perStealther);

            long now = GameLoop.GameLoopTime;

            foreach (GamePlayer player in players)
            {
                // Skip staffmember players so their target penalty remains 0 (allowing existing effects to decay/end naturally)
                bool eligible = !IsStaffmember(player) && speccedByRealm != null && IsInRvR(player);
                int nearby = eligible ? CountNearbyAllies(player, speccedByRealm) : 0;
                int target = 0;

                if (eligible && player.CharacterClass?.IsAssassin == true)
                    ProcessAssassinSense(player, nearby == 0, speccedByRealm);

                if (eligible && perStealther > 0 && nearby >= CROWD_THRESHOLD && !IsNearKeep(player, keepPositions))
                {
                    int graceBucket = GetBucket(player);
                    long expiry;
                    bool hasGrace;

                    lock (_lock)
                    {
                        hasGrace = _graceExpiry[graceBucket].TryGetValue(player, out expiry);
                    }

                    if (!hasGrace)
                    {
                        if (player.IsStealthed)
                        {
                            lock (_lock)
                            {
                                _graceExpiry[graceBucket][player] = now + GRACE_DURATION_MS;
                            }

                            ECSGameEffectFactory.Create(
                                new(player, GRACE_DURATION_MS, 1),
                                static (in ECSGameEffectInitParams i) => new StealthExposedECSEffect(i));

                            player.Out.SendMessage($"You are surrounded by {nearby} friendly stealthers. You will become Conspicuous if you stay near them.", eChatType.CT_System, eChatLoc.CL_SystemWindow);
                        }
                    }
                    else if (now >= expiry && player.IsStealthed)
                        target = nearby * perStealther;
                }
                else
                    ClearGrace(player);

                StealthCrowdPenaltyECSEffect effect;

				lock (_lock)
				{
					_effects[GetBucket(player)].TryGetValue(player, out effect);
				}

				int current = effect?.CurrentPenalty ?? 0;
				int penalty = current < target ? Math.Min(target, current + step) : Math.Max(target, current - step);

				if (penalty <= 0)
				{
					effect?.End();
					continue;
				}

				if (effect == null)
				{
					effect = ECSGameEffectFactory.Create(
						new(player, 0, 1),
						static (in ECSGameEffectInitParams i) => new StealthCrowdPenaltyECSEffect(i));

					if (!effect.IsActive)
						continue;

					player.Out.SendMessage($"You are now Conspicuous. Friendly stealthers nearby: {nearby}.", eChatType.CT_System, eChatLoc.CL_SystemWindow);
				}

				effect.CurrentPenalty = penalty;
				effect.NearbyStealtherCount = nearby;
			}
		}

		private static int CountNearbyAllies(GamePlayer player, Dictionary<eRealm, List<GamePlayer>> speccedByRealm)
		{
			int nearby = 0;

			if (speccedByRealm.TryGetValue(player.Realm, out List<GamePlayer> realmPlayers))
			{
				foreach (GamePlayer other in realmPlayers)
				{
					if (other != player && player.IsWithinRadius(other, CROWD_RADIUS))
						nearby++;
				}
			}

			return nearby;
		}

		private void ClearGrace(GamePlayer player)
		{
			bool hadGrace;

			lock (_lock)
			{
				hadGrace = _graceExpiry[GetBucket(player)].Remove(player);
			}

			if (hadGrace)
				EffectListService.GetEffectOnTarget(player, eEffect.StealthExposed)?.End();
		}

		private void ProcessAssassinSense(GamePlayer player, bool solo, Dictionary<eRealm, List<GamePlayer>> speccedByRealm)
		{
			foreach (var pair in speccedByRealm)
			{
				if (pair.Key == player.Realm)
					continue;

				foreach (GamePlayer other in pair.Value)
				{
					if (other.CharacterClass?.IsAssassin != true)
						continue;

					if (solo && player.IsWithinRadius(other, ASSASSIN_SENSE_RADIUS) && CountNearbyAllies(other, speccedByRealm) == 0)
					{
						if (AddSensedPair(player, other))
						{
							player.Out.SendMessage(ASSASSIN_SENSE_MESSAGE, eChatType.CT_System, eChatLoc.CL_SystemWindow);
							other.Out.SendMessage(ASSASSIN_SENSE_MESSAGE, eChatType.CT_System, eChatLoc.CL_SystemWindow);
						}
					}
					else
						RemoveSensedPair(player, other);
				}
			}
		}

		private bool AddSensedPair(GamePlayer first, GamePlayer second)
		{
			lock (_lock)
			{
				if (!_sensedAssassins.TryGetValue(first, out HashSet<GamePlayer> firstSensed))
				{
					firstSensed = new HashSet<GamePlayer>();
					_sensedAssassins[first] = firstSensed;
				}

				if (!_sensedAssassins.TryGetValue(second, out HashSet<GamePlayer> secondSensed))
				{
					secondSensed = new HashSet<GamePlayer>();
					_sensedAssassins[second] = secondSensed;
				}

				secondSensed.Add(first);
				return firstSensed.Add(second);
			}
		}

		private void RemoveSensedPair(GamePlayer first, GamePlayer second)
		{
			lock (_lock)
			{
				if (_sensedAssassins.TryGetValue(first, out HashSet<GamePlayer> firstSensed))
					firstSensed.Remove(second);

				if (_sensedAssassins.TryGetValue(second, out HashSet<GamePlayer> secondSensed))
					secondSensed.Remove(first);
			}
		}

		private static bool IsInRvR(GamePlayer player)
		{
			return player.CurrentZone?.IsRvR == true || player.CurrentRegion?.IsRvR == true;
		}

		private bool IsNearKeep(GamePlayer player, List<Point3D> keepPositions)
		{
			foreach (Point3D keepPosition in keepPositions)
			{
				if (player.IsWithinRadius(keepPosition, KEEP_SUPPRESSION_RADIUS))
					return true;
			}

			return false;
		}

		private List<Point3D> GetKeepPositions(Region region)
		{
			lock (_lock)
			{
				if (_keepPositionsByRegion.TryGetValue(region.ID, out List<Point3D> positions))
					return positions;

				positions = new List<Point3D>();

				foreach (AbstractGameKeep keep in GameServer.KeepManager.GetKeepsOfRegion(region.ID))
				{
					if (keep is not GameKeep)
						continue;

					positions.Add(new Point3D(keep.X, keep.Y, keep.Z));
				}

				_keepPositionsByRegion[region.ID] = positions;
				return positions;
			}
		}
	}
}
