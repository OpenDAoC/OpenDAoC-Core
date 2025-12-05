using System;
using System.Reflection;
using DOL.Database;
using DOL.GS.PacketHandler;
using DOL.GS.ServerProperties;
using DOL.Logging;

namespace DOL.GS
{
	public class GameScoutingPost : GameStaticItem
	{
		private static readonly Logger log = LoggerManager.Create(MethodBase.GetCurrentMethod().DeclaringType);
		private DbScoutingPost m_dbPost;

		public int PostID { get; set; }
		public string PostName { get; set; }
		public new eRealm Realm { get; set; }
		public eRealm OriginalRealm { get; set; }

		public GameScoutingPostBanner BannerInteractive { get; set; }
		public GameStaticItem BannerVisual { get; set; }

		public int CaptureRadius { get; set; }
		public DateTime LastCaptureTime { get; set; }
		public bool IsCaptureInProgress { get; set; }
		public GamePlayer CapturingPlayer { get; set; }

		public GameScoutingPost()
		{
			CaptureRadius = 250;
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
			return true;
		}

		public override bool RemoveFromWorld()
		{
			DespawnBanner();
			return base.RemoveFromWorld();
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
				_ => 464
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
				player.Out.SendMessage("Use /scoutreport to view intel from this post.", eChatType.CT_System, eChatLoc.CL_SystemWindow);
			}
			else
			{
				player.Out.SendMessage("This post belongs to an enemy realm.", eChatType.CT_System, eChatLoc.CL_SystemWindow);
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

			SaveToDatabase();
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
	}

	public class GameScoutingPostBanner : GameStaticItem
	{
		public GameScoutingPost Post { get; set; }

		public GameScoutingPostBanner(GameScoutingPost post)
		{
			Post = post;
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
			player.Out.SendMessage($"=== {Post.PostName} ===", eChatType.CT_System, eChatLoc.CL_SystemWindow);
			player.Out.SendMessage($"Controlled by: {GlobalConstants.RealmToName(Post.Realm)}", eChatType.CT_System, eChatLoc.CL_SystemWindow);
			player.Out.SendMessage("", eChatType.CT_System, eChatLoc.CL_SystemWindow);
			player.Out.SendMessage("This scouting post provides intel on enemy movements.", eChatType.CT_System, eChatLoc.CL_SystemWindow);
			player.Out.SendMessage("Use /scoutreport to view current intelligence.", eChatType.CT_System, eChatLoc.CL_SystemWindow);
		}
	}
}
