using System;
using System.Collections.Generic;
using System.Threading;
using Blackthorn.GS;
using DOL.AI.Brain;
using DOL.Database;
using DOL.Events;
using DOL.GS.PacketHandler;
using DOL.GS.ServerProperties;
using DOL.GS.Spells;

namespace DOL.GS
{
	public class GameScoutingPost : GameStaticItem
	{
		private DbScoutingPost m_dbPost;

		private const int REFRESH_RADIUS = 1000;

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
		private int _captureGeneration;

		/// <summary>
		/// Rises with every capture, so something tied to one capture can tell that the post has
		/// changed hands since, even if it came back to the same realm. Held in memory only.
		/// </summary>
		public int CaptureGeneration => Volatile.Read(ref _captureGeneration);

		public GameScoutingPost()
		{
			CaptureRadius = 500;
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
			CancelCapture("Capture target became unavailable");
			StopDecayTimer();
			DespawnBanner();
			return base.RemoveFromWorld();
		}

		private void StartDecayTimer()
		{
			if (_decayTimer == null && Realm != eRealm.None)
			{
				_decayTimer = new DecayCheckTimer(this);
				_decayTimer.Start(60000);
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

		/// <summary>Whether the player received a scouting report from a banner within the last minute.</summary>
		internal static bool IsScoutReportOnCooldown(GamePlayer player, out int remainingSeconds)
		{
			remainingSeconds = 0;
			DateTime lastUse = player.TempProperties.GetProperty<DateTime>(SCOUT_REPORT_COOLDOWN);

			if (lastUse == default)
				return false;

			double elapsed = (DateTime.Now - lastUse).TotalMilliseconds;

			if (elapsed >= SCOUT_REPORT_COOLDOWN_MS)
				return false;

			remainingSeconds = (int)((SCOUT_REPORT_COOLDOWN_MS - elapsed) / 1000);
			return true;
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
					dbSpell.TooltipId = 64810;
					dbSpell.Target = eSpellTarget.SELF.ToString();
					dbSpell.Type = eSpellType.SpeedOfTheRealm.ToString();
					_captureSpeedSpell = new Spell(dbSpell, 50);
				}

				return _captureSpeedSpell;
			}
		}

		private static void ApplyCaptureSpeed(GameScoutingPost post, GamePlayer player)
		{
			Spell speedSpell = CaptureSpeedSpell;
			SpellLine spellLine = SkillBase.GetSpellLine(GlobalSpellsLines.Realm_Spells);

			if (speedSpell == null || spellLine == null)
				return;

			// Build list of targets: player's group members + all their pets/subpets (following SpeedGemHandler pattern)
			var targets = new List<GameLiving>();
			const int RANGE = 2000; // Generous range to ensure pets are included

			// Get all group members (or just the player if not in a group)
			IEnumerable<GameLiving> groupMembers;
			if (player.Group != null)
			{
				groupMembers = player.Group.GetMembersInTheGroup();
			}
			else
			{
				groupMembers = new[] { (GameLiving)player };
			}

			foreach (GameLiving member in groupMembers)
			{
				// Add the group member themselves
				targets.Add(member);

				// Add group member's main pet (if they have one) - following AddPetsInRange pattern
				IControlledBrain controlledBrain = member.ControlledBrain;
				if (controlledBrain != null && post.IsWithinRadius(controlledBrain.Body, RANGE))
				{
					targets.Add(controlledBrain.Body);

					// Add main pet's subpets (e.g., Bonedancer subpets)
					IControlledBrain[] subControlledBrains = controlledBrain.Body.ControlledNpcList;
					if (subControlledBrains != null)
					{
						foreach (IControlledBrain subControlledBrain in subControlledBrains)
						{
							if (subControlledBrain != null && post.IsWithinRadius(subControlledBrain.Body, RANGE))
								targets.Add(subControlledBrain.Body);
						}
					}
				}
			}

			// Apply the spell to all targets - create a fresh handler for each target
			foreach (GameLiving target in targets)
			{
				ISpellHandler spellHandler = ScriptMgr.CreateSpellHandler(player, speedSpell, spellLine);
				if (spellHandler is SpellHandler handler)
				{
					handler.ApplyEffectOnTarget(target);
				}
			}
		}

		public bool IsEnemyOf(GamePlayer player)
		{
			return player.Realm != Realm;
		}

		public bool IsPlayerInCaptureRadius(GamePlayer player)
		{
			return this.IsWithinRadius(player, CaptureRadius);
		}

		public int GetCaptureTime(GamePlayer player = null)
		{
			int baseTime = Properties.SCOUTING_POST_CAPTURE_TIME;
			int captureTime;

			if (player != null && player.Group != null)
			{
				int groupSize = player.Group.MemberCount;
				captureTime = groupSize * baseTime * 1000;
			}
			else
			{
				// Solo player: 1x the base time
				captureTime = baseTime * 1000;
			}

			return BannerlordPolicy.ApplyToCaptureTime(player, this, captureTime);
		}

		private void OpenCaptureTimer(GamePlayer player)
		{
			if (player?.Out == null)
				return;

			player.Out.SendTimerWindow($"Capturing {PostName}", GetCaptureTime(player) / 1000);
		}

		private static void CloseCaptureTimer(GamePlayer player)
		{
			player?.Out?.SendCloseTimerWindow();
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
			OpenCaptureTimer(player);
			player.Out.SendMessage($"You begin capturing {PostName}...", eChatType.CT_System, eChatLoc.CL_SystemWindow);

			var captureTimer = new CaptureTimer(this, player);
			captureTimer.Start(1);
		}

		public void OnCaptured(GamePlayer capturer)
		{
			CloseCaptureTimer(capturer);

			eRealm oldRealm = Realm;
			Realm = capturer.Realm;
			int generation = Interlocked.Increment(ref _captureGeneration);

			UpdateBannerRealm();
			LastCaptureTime = DateTime.Now;
			LastRefreshTime = DateTime.Now;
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

			List<GamePlayer> captureParticipants = GetCaptureParticipants(capturer);
			NotifyCaptureQuestGoals(captureParticipants, oldRealm);
			BannerlordPolicy.GrantScoutCharges(captureParticipants, this, generation);

			ApplyCaptureBuffs(captureParticipants);

			KeepSiegeService.OnLinkedCampCaptured(LinkedKeepID, capturer, captureParticipants);

			ScoutingPostService.Instance.DisplayScoutReport(capturer);
			capturer.TempProperties.SetProperty(SCOUT_REPORT_COOLDOWN, DateTime.Now);
			ApplyStealthPrevention(capturer);

			StartDecayTimer();

			SaveToDatabase();
		}

		/// <summary>
		/// Credits the capture to every player of the capturing realm holding the post, regardless of
		/// which group they are in, so a camp taken by several groups advances all of their quests.
		/// </summary>
		private void NotifyCaptureQuestGoals(List<GamePlayer> participants, eRealm previousRealm)
		{
			ScoutCampCapturedEventArgs captureArgs = new(this, previousRealm, Realm);

			foreach (GamePlayer player in participants)
			{
				if (player is BTPlayer participant)
					CreditCapture(participant, captureArgs);
			}
		}

		private void ApplyCaptureBuffs(List<GamePlayer> participants)
		{
			foreach (GamePlayer player in participants)
			{
				ApplyCaptureSpeed(this, player);
			}
		}

		/// <summary>
		/// Every player of the capturing realm holding the post, plus the capturer even if they
		/// are standing at the edge of the credit radius.
		/// </summary>
		private List<GamePlayer> GetCaptureParticipants(GamePlayer capturer)
		{
			List<GamePlayer> participants = GameLoop.GetListForTick<GamePlayer>();
			bool capturerIncluded = false;

			foreach (GamePlayer player in GetPlayersInRadius((ushort)Properties.CAMP_SIEGE_RADIUS))
			{
				if (player.Realm != Realm)
					continue;

				participants.Add(player);
				capturerIncluded |= player == capturer;
			}

			if (!capturerIncluded)
				participants.Add(capturer);

			return participants;
		}

		/// <summary>
		/// Everything one credited player receives for the capture, so the quest goal and the
		/// realm standing can never disagree about who took the post.
		/// </summary>
		private static void CreditCapture(BTPlayer player, ScoutCampCapturedEventArgs captureArgs)
		{
			player.OnDoAction(EPlayerAction.CaptureScoutCamp, captureArgs);
			RealmStandingService.AwardSource(player, EStandingSource.ScoutCampCapture);
		}

		public void CancelCapture(string reason)
		{
			if (!IsCaptureInProgress)
				return;

			GamePlayer capturingPlayer = CapturingPlayer;
			if (capturingPlayer != null)
			{
				if (capturingPlayer.Out != null)
					capturingPlayer.Out.SendMessage($"Capture interrupted: {reason}", eChatType.CT_System, eChatLoc.CL_SystemWindow);

				CloseCaptureTimer(capturingPlayer);
			}

			IsCaptureInProgress = false;
			CapturingPlayer = null;
		}

		public void DecayToNeutral()
		{
			if (Realm == eRealm.None)
				return;

			eRealm oldRealm = Realm;
			Realm = eRealm.None;

			UpdateBannerRealm();
			LastCaptureTime = DateTime.Now;
			LastRefreshTime = DateTime.MinValue;

			foreach (GamePlayer player in GetPlayersInRadius(WorldMgr.VISIBILITY_DISTANCE))
			{
				player.Out.SendMessage($"{PostName} is no longer controlled by any realm!", eChatType.CT_Important, eChatLoc.CL_SystemWindow);
			}

			ScoutingPostService.Instance.OnPostDecayed(this, oldRealm);

			SaveToDatabase();
			StopDecayTimer();
		}

		public bool CanRefresh(GamePlayer player, out string reason)
		{
			reason = string.Empty;

			if (IsEnemyOf(player))
			{
				reason = "This post belongs to an enemy realm.";
				return false;
			}

			if (Realm == eRealm.None)
			{
				reason = "This post is not controlled by any realm.";
				return false;
			}

			if (!this.IsWithinRadius(player, RefreshRadius))
			{
				reason = "You are too far from the post to refresh it.";
				return false;
			}

			DateTime now = DateTime.Now;
			DateTime lastActivity = LastRefreshTime > LastCaptureTime ? LastRefreshTime : LastCaptureTime;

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

			double maxOwnershipDuration = Properties.SCOUTING_POST_DECAY_TIME * 60 * 1000;
			double elapsedMilliseconds = (now - lastActivity).TotalMilliseconds;
			double remainingMilliseconds = maxOwnershipDuration - elapsedMilliseconds;
			double scalingFactor = Math.Max(0, remainingMilliseconds / maxOwnershipDuration);

			LastRefreshTime = now;

			refresher.Out.SendMessage($"You have refreshed {PostName}!", eChatType.CT_ScreenCenter, eChatLoc.CL_SystemWindow);
			refresher.Out.SendMessage($"Ownership extended for {GlobalConstants.RealmToName(Realm)}.", eChatType.CT_Important, eChatLoc.CL_SystemWindow);

			if (refresher is BTPlayer btPlayer)
			{
				FrontierParticipationService.PlayerRefreshesScoutingPost(btPlayer, scalingFactor);
			}

			SiegeAwardService.RecordPostRefresh(refresher, LinkedKeepID);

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
				_captureTime = post.GetCaptureTime(player);
				_elapsed = 0;
			}

			protected override int OnTick(ECSGameTimer timer)
			{
				if (_post == null || _post.ObjectState != GameObject.eObjectState.Active || !_post.IsCaptureInProgress)
				{
					_post?.CancelCapture("Capture target became unavailable");
					return 0;
				}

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

				if (_post.Realm == eRealm.None)
					return 60000;

				DateTime now = DateTime.Now;
				DateTime lastActivity = _post.LastRefreshTime > _post.LastCaptureTime
					? _post.LastRefreshTime
					: _post.LastCaptureTime;

				double maxOwnershipDuration = ServerProperties.Properties.SCOUTING_POST_DECAY_TIME * 60 * 1000;
				if (lastActivity != DateTime.MinValue && (now - lastActivity).TotalMilliseconds >= maxOwnershipDuration)
				{
					_post.DecayToNeutral();
					return 0; // Stop the timer
				}

				return 60000;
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

			if (GameScoutingPost.IsScoutReportOnCooldown(player, out int remaining))
			{
				player.Out.SendMessage($"You must wait {remaining} more seconds before receiving another report.", eChatType.CT_System, eChatLoc.CL_SystemWindow);
				return;
			}

			ScoutingPostService.Instance.DisplayScoutReport(player);
			player.TempProperties.SetProperty(GameScoutingPost.SCOUT_REPORT_COOLDOWN, DateTime.Now);
			GameScoutingPost.ApplyStealthPrevention(player);
		}
	}
}
