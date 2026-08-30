using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using Blackthorn.GS;
using DOL.Database;
using DOL.Events;
using DOL.GS.PacketHandler;
using DOL.GS.ServerProperties;
using DOL.Logging;

namespace DOL.GS
{
	public class GameScoutingPost : GameStaticItem
	{
		private static readonly Logger log = LoggerManager.Create(MethodBase.GetCurrentMethod().DeclaringType);
		private DbScoutingPost m_dbPost;

		private const int REFRESH_RADIUS = 1000;

		/// <summary>
		/// How far from the post a realm mate counts as having helped take it. Wider than
		/// <see cref="CaptureRadius"/> so players fighting off the defenders still earn the capture.
		/// </summary>
		private const ushort CAPTURE_CREDIT_RADIUS = 2000;

		private const int MIN_REFRESH_INTERVAL = 5 * 60 * 1000;
		internal const int SCOUT_REPORT_COOLDOWN_MS = 60 * 1000;
		internal const string SCOUT_REPORT_COOLDOWN = "ScoutReportCooldown";
		internal const int STEALTH_PREVENTION_DURATION_MS = 10 * 1000;
		internal const int CAPTURE_BUFF_DURATION_MS = 10 * 60 * 1000;

		private const int CAPTURE_SPEED_SPELL_ID = 900200;

		private static Spell _captureSpeedSpell;

		public int PostID { get; set; }
		public string PostName { get; set; }
		public new eRealm Realm { get; set; }
		public eRealm OriginalRealm { get; set; }

		public GameScoutingPostBanner BannerInteractive { get; set; }
		public GameStaticItem BannerVisual { get; set; }

		public int CaptureRadius { get; set; }
		public int RefreshRadius { get; set; }
		public DateTime LastCaptureTime { get; set; }
		public DateTime LastRefreshTime { get; set; }
		public int LinkedKeepID { get; set; }
		public bool IsCaptureInProgress { get; set; }
		public GamePlayer CapturingPlayer { get; set; }
		private DecayCheckTimer _decayTimer;

		public GameScoutingPost()
		{
			CaptureRadius = 250;
			RefreshRadius = REFRESH_RADIUS;
			Model = 0; // No model - only the banner objects are visible
		}

		public void LoadFromDatabase(DbScoutingPost dbPost)
		{
			m_dbPost = dbPost;
			PostID = dbPost.PostID;
			PostName = dbPost.Name;
			Name = dbPost.Name;
			CurrentRegionID = dbPost.Region;
			X = dbPost.X;
			Y = dbPost.Y;
			Z = dbPost.Z;
			Heading = dbPost.Heading;
			Model = dbPost.Model;
			Realm = (eRealm)dbPost.Realm;
			OriginalRealm = (eRealm)dbPost.OriginalRealm;
			CaptureRadius = dbPost.CaptureRadius;
			LastCaptureTime = dbPost.LastCaptureTime;
			LastRefreshTime = dbPost.LastRefreshTime;
			LinkedKeepID = dbPost.LinkedKeepID;
		}

		public void SaveToDatabase()
		{
			if (m_dbPost == null)
			{
				m_dbPost = new DbScoutingPost();
				GameServer.Database.AddObject(m_dbPost);
			}

			m_dbPost.PostID = PostID;
			m_dbPost.Name = PostName;
			m_dbPost.Region = CurrentRegionID;
			m_dbPost.X = X;
			m_dbPost.Y = Y;
			m_dbPost.Z = Z;
			m_dbPost.Heading = Heading;
			m_dbPost.Model = Model;
			m_dbPost.Realm = (byte)Realm;
			m_dbPost.OriginalRealm = (byte)OriginalRealm;
			m_dbPost.CaptureRadius = CaptureRadius;
			m_dbPost.LastCaptureTime = LastCaptureTime;
			m_dbPost.LastRefreshTime = LastRefreshTime;
			m_dbPost.LinkedKeepID = LinkedKeepID;

			GameServer.Database.SaveObject(m_dbPost);
		}

		public override bool AddToWorld()
		{
			// Call GameObject.AddToWorld directly, skipping GameStaticItem's ClientService.CreateObjectForPlayers
			// This makes the base object invisible - only the banner objects are visible
			if (CurrentRegion == null)
			{
				CurrentRegion = WorldMgr.GetRegion(CurrentRegionID);
				if (CurrentRegion == null)
					return false;
			}

			if (!CurrentRegion.AddObject(this))
				return false;

			ObjectState = eObjectState.Active;

			SpawnBanner();
			StartDecayTimer();
			return true;
		}

		public override bool RemoveFromWorld()
		{
			StopDecayTimer();
			DespawnBanner();
			return base.RemoveFromWorld();
		}

		private void StartDecayTimer()
		{
			if (_decayTimer == null && Realm != eRealm.None)
			{
				_decayTimer = new DecayCheckTimer(this);
				_decayTimer.Start(60000); // Check every 60 seconds
			}
		}

		private void StopDecayTimer()
		{
			if (_decayTimer != null)
			{
				_decayTimer.Stop();
				_decayTimer = null;
			}
		}

		private void SpawnBanner()
		{
			DespawnBanner();

			BannerInteractive = new GameScoutingPostBanner(this);
			BannerInteractive.Model = 2072;
			BannerInteractive.X = X;
			BannerInteractive.Y = Y;
			BannerInteractive.Z = Z;
			BannerInteractive.Heading = Heading;
			BannerInteractive.CurrentRegionID = CurrentRegionID;
			BannerInteractive.Name = $"{PostName} Banner";
			BannerInteractive.Realm = Realm;
			BannerInteractive.AddToWorld();

			BannerVisual = new GameStaticItem();
			BannerVisual.Model = GetBannerModel(Realm);
			BannerVisual.X = X;
			BannerVisual.Y = Y;
			BannerVisual.Z = Z;
			BannerVisual.Heading = Heading;
			BannerVisual.CurrentRegionID = CurrentRegionID;
			BannerVisual.Name = $"{GlobalConstants.RealmToName(Realm)} Banner";
			BannerVisual.Realm = Realm;
			BannerVisual.AddToWorld();
		}

		private void DespawnBanner()
		{
			if (BannerInteractive != null)
			{
				BannerInteractive.RemoveFromWorld();
				BannerInteractive = null;
			}

			if (BannerVisual != null)
			{
				BannerVisual.RemoveFromWorld();
				BannerVisual = null;
			}
		}

		private void UpdateBannerRealm()
		{
			if (BannerInteractive != null)
			{
				BannerInteractive.Realm = Realm;
			}

			if (BannerVisual != null)
			{
				BannerVisual.Model = GetBannerModel(Realm);
				BannerVisual.Realm = Realm;
				BannerVisual.Name = $"{GlobalConstants.RealmToName(Realm)} Banner";
			}
		}

		private static ushort GetBannerModel(eRealm realm)
		{
			return realm switch
			{
				eRealm.Albion => 464,
				eRealm.Midgard => 465,
				eRealm.Hibernia => 466,
				eRealm.None => 2086, // Neutral/unclaimed banner
				_ => 2086
			};
		}

		public override bool Interact(GamePlayer player)
		{
			if (!base.Interact(player))
				return false;

			// Scouting posts don't have supplies to withdraw - just show info
			ShowPostInfo(player);
			return true;
		}

		private void ShowPostInfo(GamePlayer player)
		{
			player.Out.SendMessage($"=== {PostName} ===", eChatType.CT_System, eChatLoc.CL_SystemWindow);
			player.Out.SendMessage($"Controlled by: {GlobalConstants.RealmToName(Realm)}", eChatType.CT_System, eChatLoc.CL_SystemWindow);

			if (Realm == player.Realm)
			{
				player.Out.SendMessage("Interact with the banner to receive a scouting report.", eChatType.CT_System, eChatLoc.CL_SystemWindow);
			}
			else
			{
				player.Out.SendMessage("This post belongs to an enemy realm.", eChatType.CT_System, eChatLoc.CL_SystemWindow);
			}
		}

		internal static void ApplyStealthPrevention(GamePlayer player)
		{
			if (!player.HasSpecialization(Specs.Stealth))
				return;

			ECSGameEffectFactory.Create(
				new(player, STEALTH_PREVENTION_DURATION_MS, 1),
				static (in ECSGameEffectInitParams i) => new StealthPreventionECSEffect(i));
		}

		/// <summary>
		/// The hastener speed buff, rebuilt in memory so the capture reward can run at its own
		/// value and duration while still going through the real SpeedOfTheRealm mechanism.
		/// </summary>
		private static Spell CaptureSpeedSpell
		{
			get
			{
				if (_captureSpeedSpell == null)
				{
					Spell hastenerSpell = SkillBase.GetSpellByID(GameHastener.SPEEDOFTHEREALMID);

					if (hastenerSpell == null)
						return null;

					DbSpell dbSpell = new();
					dbSpell.AllowAdd = false;
					dbSpell.CastTime = 0;
					dbSpell.Uninterruptible = true;
					dbSpell.ClientEffect = hastenerSpell.ClientEffect;
					dbSpell.Icon = hastenerSpell.Icon;
					dbSpell.Description = "Increases the target's movement speed.";
					dbSpell.Name = "Speed of the Realm";
					dbSpell.Range = 0;
					dbSpell.Value = 175;
					dbSpell.Duration = CAPTURE_BUFF_DURATION_MS / 1000;
					dbSpell.SpellID = CAPTURE_SPEED_SPELL_ID;
					dbSpell.Target = eSpellTarget.SELF.ToString();
					dbSpell.Type = eSpellType.SpeedOfTheRealm.ToString();
					_captureSpeedSpell = new Spell(dbSpell, 50);
				}

				return _captureSpeedSpell;
			}
		}

		private static void ApplyCaptureSpeed(GamePlayer player)
		{
			Spell speedSpell = CaptureSpeedSpell;
			SpellLine spellLine = SkillBase.GetSpellLine(GlobalSpellsLines.Realm_Spells);

			if (speedSpell == null || spellLine == null)
				return;

			ScriptMgr.CreateSpellHandler(player, speedSpell, spellLine)?.StartSpell(player);
		}

		public bool IsEnemyOf(GamePlayer player)
		{
			return player.Realm != Realm;
		}

		public bool IsPlayerInCaptureRadius(GamePlayer player)
		{
			return this.IsWithinRadius(player, CaptureRadius);
		}

		public int GetCaptureTime()
		{
			// Fixed capture time for scouting posts (simpler than supply camps)
			return Properties.SCOUTING_POST_CAPTURE_TIME * 1000;
		}

		public bool CanCapture(GamePlayer player, out string reason)
		{
			reason = string.Empty;

			if (!IsEnemyOf(player))
			{
				reason = "This post belongs to your realm.";
				return false;
			}

			if (!IsPlayerInCaptureRadius(player))
			{
				reason = "You are too far from the post.";
				return false;
			}

			if (player.InCombat)
			{
				reason = "You cannot capture while in combat!";
				return false;
			}

			if (player.IsStealthed)
			{
				reason = "You cannot capture while stealthed!";
				return false;
			}

			if (IsCaptureInProgress)
			{
				reason = "This post is already being captured!";
				return false;
			}

			return true;
		}

		public void StartCapture(GamePlayer player)
		{
			IsCaptureInProgress = true;
			CapturingPlayer = player;

			player.Out.SendMessage($"You begin capturing {PostName}...", eChatType.CT_System, eChatLoc.CL_SystemWindow);

			var captureTimer = new CaptureTimer(this, player);
			captureTimer.Start(1);
		}

		public void OnCaptured(GamePlayer capturer)
		{
			eRealm oldRealm = Realm;
			Realm = capturer.Realm;

			UpdateBannerRealm();
			LastCaptureTime = DateTime.Now;
			LastRefreshTime = DateTime.Now; // Initialize refresh time on capture
			IsCaptureInProgress = false;
			CapturingPlayer = null;

			capturer.Out.SendMessage($"You have captured {PostName} for {GlobalConstants.RealmToName(Realm)}!", eChatType.CT_ScreenCenter, eChatLoc.CL_SystemWindow);
			capturer.Out.SendMessage($"You have captured {PostName}!", eChatType.CT_Important, eChatLoc.CL_SystemWindow);

			foreach (GamePlayer player in GetPlayersInRadius(WorldMgr.VISIBILITY_DISTANCE))
			{
				if (player != capturer)
				{
					player.Out.SendMessage($"{PostName} has been captured by {GlobalConstants.RealmToName(Realm)}!", eChatType.CT_Important, eChatLoc.CL_SystemWindow);
				}
			}

			ScoutingPostService.Instance.OnPostCaptured(this, oldRealm, Realm, capturer);

			NotifyCaptureQuestGoals(capturer, oldRealm);

			ApplyCaptureBuffs(capturer);

			ScoutingPostService.Instance.DisplayScoutReport(capturer);
			capturer.TempProperties.SetProperty(SCOUT_REPORT_COOLDOWN, DateTime.Now);
			ApplyStealthPrevention(capturer);

			// Start the decay timer if not already running
			StartDecayTimer();

			SaveToDatabase();
		}

		/// <summary>
		/// Credits the capture to every player of the capturing realm holding the post, regardless of
		/// which group they are in, so a camp taken by several groups advances all of their quests.
		/// </summary>
		private void NotifyCaptureQuestGoals(GamePlayer capturer, eRealm previousRealm)
		{
			ScoutCampCapturedEventArgs captureArgs = new(this, previousRealm, Realm);

			foreach (GamePlayer player in GetCaptureParticipants(capturer))
			{
				if (player is BTPlayer participant)
					participant.OnDoAction(EPlayerAction.CaptureScoutCamp, captureArgs);
			}
		}

		private void ApplyCaptureBuffs(GamePlayer capturer)
		{
			foreach (GamePlayer player in GetCaptureParticipants(capturer))
			{
				ApplyCaptureSpeed(player);

				ECSGameEffectFactory.Create(
					new(player, CAPTURE_BUFF_DURATION_MS, 1),
					static (in ECSGameEffectInitParams i) => new StealthLoreECSEffect(i));
			}
		}

		/// <summary>
		/// Every player of the capturing realm holding the post, plus the capturer even if they
		/// are standing at the edge of the credit radius.
		/// </summary>
		private List<GamePlayer> GetCaptureParticipants(GamePlayer capturer)
		{
			List<GamePlayer> participants = new();

			foreach (GamePlayer player in GetPlayersInRadius(CAPTURE_CREDIT_RADIUS))
			{
				if (player.Realm != Realm)
					continue;

				participants.Add(player);
			}

			if (!participants.Contains(capturer))
				participants.Add(capturer);

			return participants;
		}

		public void CancelCapture(string reason)
		{
			if (!IsCaptureInProgress)
				return;

			if (CapturingPlayer != null)
			{
				CapturingPlayer.Out.SendMessage($"Capture interrupted: {reason}", eChatType.CT_System, eChatLoc.CL_SystemWindow);
			}

			IsCaptureInProgress = false;
			CapturingPlayer = null;
		}

		public void DecayToNeutral()
		{
			if (Realm == eRealm.None)
				return; // Already neutral

			eRealm oldRealm = Realm;
			Realm = eRealm.None;

			UpdateBannerRealm();
			LastCaptureTime = DateTime.Now;
			LastRefreshTime = DateTime.MinValue;

			// Broadcast to region
			foreach (GamePlayer player in GetPlayersInRadius(WorldMgr.VISIBILITY_DISTANCE))
			{
				player.Out.SendMessage($"{PostName} is no longer controlled by any realm!", eChatType.CT_Important, eChatLoc.CL_SystemWindow);
			}

			ScoutingPostService.Instance.OnPostDecayed(this, oldRealm);

			SaveToDatabase();
			StopDecayTimer(); // Stop the timer since we're now neutral
		}

		public bool CanRefresh(GamePlayer player, out string reason)
		{
			reason = string.Empty;

			// Must be friendly
			if (IsEnemyOf(player))
			{
				reason = "This post belongs to an enemy realm.";
				return false;
			}

			// Must be owned by a realm (not neutral)
			if (Realm == eRealm.None)
			{
				reason = "This post is not controlled by any realm.";
				return false;
			}

			// Must be in refresh radius
			if (!this.IsWithinRadius(player, RefreshRadius))
			{
				reason = "You are too far from the post to refresh it.";
				return false;
			}

			DateTime now = DateTime.Now;
			DateTime lastActivity = LastRefreshTime > LastCaptureTime ? LastRefreshTime : LastCaptureTime;

			// Must be at least 5 minutes since last refresh/capture
			if (lastActivity != DateTime.MinValue && (now - lastActivity).TotalMilliseconds < MIN_REFRESH_INTERVAL)
			{
				int remainingSeconds = (int)((MIN_REFRESH_INTERVAL - (now - lastActivity).TotalMilliseconds) / 1000);
				reason = $"This post was recently refreshed. Wait {remainingSeconds} more seconds.";
				return false;
			}

			return true;
		}

		public void OnRefreshed(GamePlayer refresher)
		{
			DateTime now = DateTime.Now;
			DateTime lastActivity = LastRefreshTime > LastCaptureTime ? LastRefreshTime : LastCaptureTime;

			// Calculate scaling based on time remaining
			double maxOwnershipDuration = Properties.SCOUTING_POST_DECAY_TIME * 60 * 1000; // Convert minutes to milliseconds
			double elapsedMilliseconds = (now - lastActivity).TotalMilliseconds;
			double remainingMilliseconds = maxOwnershipDuration - elapsedMilliseconds;
			double scalingFactor = Math.Max(0, remainingMilliseconds / maxOwnershipDuration);

			// Update refresh time
			LastRefreshTime = now;

			// Send messages
			refresher.Out.SendMessage($"You have refreshed {PostName}!", eChatType.CT_ScreenCenter, eChatLoc.CL_SystemWindow);
			refresher.Out.SendMessage($"Ownership extended for {GlobalConstants.RealmToName(Realm)}.", eChatType.CT_Important, eChatLoc.CL_SystemWindow);

			// Award participation with scaling
			if (refresher is BTPlayer btPlayer)
			{
				FrontierParticipationService.PlayerRefreshesScoutingPost(btPlayer, scalingFactor);
			}

			SaveToDatabase();
		}

		private class CaptureTimer : ECSGameTimerWrapperBase
		{
			private readonly GameScoutingPost _post;
			private readonly GamePlayer _player;
			private readonly int _captureTime;
			private int _elapsed;

			public CaptureTimer(GameScoutingPost post, GamePlayer player) : base(player)
			{
				_post = post;
				_player = player;
				_captureTime = post.GetCaptureTime();
				_elapsed = 0;
			}

			protected override int OnTick(ECSGameTimer timer)
			{
				if (_player == null || !_player.IsAlive || _player.ObjectState != GameObject.eObjectState.Active)
				{
					_post.CancelCapture("Player disconnected");
					return 0;
				}

				if (_player.InCombat)
				{
					_post.CancelCapture("Entered combat");
					return 0;
				}

				if (!_post.IsPlayerInCaptureRadius(_player))
				{
					_post.CancelCapture("Moved too far away");
					return 0;
				}

                if (_player.IsStealthed)
                {
                    _post.CancelCapture("Entered stealth");
                    return 0;
                }

				_elapsed += 1000;

				if (_elapsed % 5000 == 0)
				{
					int remaining = (_captureTime - _elapsed) / 1000;
					_player.Out.SendMessage($"Capturing {_post.PostName}... {remaining} seconds remaining", eChatType.CT_System, eChatLoc.CL_SystemWindow);
				}

				if (_elapsed >= _captureTime)
				{
					_post.OnCaptured(_player);
					return 0;
				}

				return 1000;
			}
		}

		private class DecayCheckTimer : ECSGameTimerWrapperBase
		{
			private readonly GameScoutingPost _post;

			public DecayCheckTimer(GameScoutingPost post) : base(post)
			{
				_post = post;
			}

			protected override int OnTick(ECSGameTimer timer)
			{
				if (_post == null || _post.ObjectState != GameObject.eObjectState.Active)
					return 0;

				// Don't decay neutral posts
				if (_post.Realm == eRealm.None)
					return 60000; // Check again in 60 seconds

				DateTime now = DateTime.Now;
				DateTime lastActivity = _post.LastRefreshTime > _post.LastCaptureTime
					? _post.LastRefreshTime
					: _post.LastCaptureTime;

				// Check if decay time has passed since last capture/refresh
				double maxOwnershipDuration = ServerProperties.Properties.SCOUTING_POST_DECAY_TIME * 60 * 1000; // Convert minutes to milliseconds
				if (lastActivity != DateTime.MinValue && (now - lastActivity).TotalMilliseconds >= maxOwnershipDuration)
				{
					// Decay to neutral
					_post.DecayToNeutral();
					return 0; // Stop the timer
				}

				return 60000; // Check again in 60 seconds
			}
		}
	}

	public class GameScoutingPostBanner : GameStaticItem
	{
		public GameScoutingPost Post { get; set; }

		public GameScoutingPostBanner(GameScoutingPost post)
		{
			Post = post;
		}
		public GameScoutingPostBanner()
			:base()
		{

		}
		public override bool Interact(GamePlayer player)
		{
			if (!base.Interact(player))
				return false;

			if (Post == null)
				return false;

			if (Post.IsEnemyOf(player))
			{
				ShowEnemyInfo(player);
				if (Post.CanCapture(player, out string reason))
				{
					Post.StartCapture(player);
				}
				else
				{
					player.Out.SendMessage(reason, eChatType.CT_System, eChatLoc.CL_SystemWindow);
				}
			}
			else
			{
				ShowFriendlyInfo(player);
			}

			return true;
		}

		private void ShowEnemyInfo(GamePlayer player)
		{
			player.Out.SendMessage($"=== {Post.PostName} ===", eChatType.CT_System, eChatLoc.CL_SystemWindow);
			player.Out.SendMessage($"Controlled by: {GlobalConstants.RealmToName(Post.Realm)}", eChatType.CT_System, eChatLoc.CL_SystemWindow);
			player.Out.SendMessage("This is an enemy scouting post.", eChatType.CT_System, eChatLoc.CL_SystemWindow);
		}

		private void ShowFriendlyInfo(GamePlayer player)
		{
			if (player.IsStealthed)
			{
				player.Out.SendMessage("You must leave stealth to receive a scouting report.", eChatType.CT_System, eChatLoc.CL_SystemWindow);
				return;
			}

			DateTime lastUse = player.TempProperties.GetProperty<DateTime>(GameScoutingPost.SCOUT_REPORT_COOLDOWN);
			if (lastUse != default && (DateTime.Now - lastUse).TotalMilliseconds < GameScoutingPost.SCOUT_REPORT_COOLDOWN_MS)
			{
				int remaining = (int)((GameScoutingPost.SCOUT_REPORT_COOLDOWN_MS - (DateTime.Now - lastUse).TotalMilliseconds) / 1000);
				player.Out.SendMessage($"You must wait {remaining} more seconds before receiving another report.", eChatType.CT_System, eChatLoc.CL_SystemWindow);
				return;
			}

			ScoutingPostService.Instance.DisplayScoutReport(player);
			player.TempProperties.SetProperty(GameScoutingPost.SCOUT_REPORT_COOLDOWN, DateTime.Now);
			GameScoutingPost.ApplyStealthPrevention(player);
		}
	}
}
