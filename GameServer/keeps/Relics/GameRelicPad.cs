using System;
using System.Collections.Generic;
using System.Reflection;
using DOL.Database;
using DOL.Events;
using DOL.GS.Keeps;
using DOL.GS.PacketHandler;
using DOL.Language;
using DOL.Logging;
using JNogueira.Discord.WebhookClient;

namespace DOL.GS
{
    public class GameRelicPad : GameStaticItem, IKeepItem
    {
        private static readonly Logger log = LoggerManager.Create(MethodBase.GetCurrentMethod().DeclaringType);

        private const int PAD_AREA_RADIUS = 250;
        private const int TEMPLE_DEATH_MESSAGE_RADIUS = 5000;

        private PadArea _area;
        private AbstractGameKeep _controllingKeep;
        private bool _controllingKeepResolved;
        private RelicTempleLord _templeLord;
        private bool _missingTempleLordWarned;

        private GameKeepComponent _component;
        private DbKeepPosition _position;

        public GameKeepComponent Component
        {
            get => _component;
            set => _component = value;
        }

        public DbKeepPosition Position
        {
            get => _position;
            set => _position = value;
        }

        public string TemplateID => _position?.TemplateID ?? string.Empty;

        public override ushort Model
        {
            get => 2655;
            set => base.Model = value;
        }

        public override eRealm Realm
        {
            get
            {
                AbstractGameKeep controllingKeep = GetControllingKeep();
                if (controllingKeep != null)
                    return controllingKeep.Realm;

                return StaticRealm;
            }
            set => base.Realm = value;
        }

        public eRealm StaticRealm => Emblem switch
            {
                1 or 11 => eRealm.Albion,
                2 or 12 => eRealm.Midgard,
                3 or 13 => eRealm.Hibernia,
                _ => eRealm.None,
            };

        public virtual eRelicType PadType => Emblem switch
        {
            1 or 2 or 3 => eRelicType.Strength,
            11 or 12 or 13 => eRelicType.Magic,
            _ => eRelicType.Invalid,
        };

        public HashSet<GameRelic> MountedRelics { get; private set; } = new(3);

        public bool IsTemplePad => GetControllingKeep() == null;

        internal RelicTempleLord TempleLord => _templeLord;

        public GameRelicPad() : base() { }

        public void LoadFromPosition(DbKeepPosition position, GameKeepComponent component)
        {
            Component = component;
            LoadedFromScript = true;
            PositionMgr.LoadKeepItemPosition(position, this);

            Name = string.IsNullOrEmpty(component.Keep?.Name)
                ? "Keep Relic Pad"
                : component.Keep.Name;

            component.Keep.RelicPad = this;
            AddToWorld();
        }

        public void MoveToPosition(DbKeepPosition position)
        {
            if (position == null || Component == null)
                return;

            bool wasActive = ObjectState == eObjectState.Active;
            if (wasActive)
                RemoveFromWorld();

            _controllingKeep = null;
            _controllingKeepResolved = false;
            PositionMgr.LoadKeepItemPosition(position, this);

            if (wasActive)
                AddToWorld();

            UpdateRelicPositions(true);
        }

        public override bool AddToWorld()
        {
            bool success = base.AddToWorld();

            if (success)
            {
                _area = new(this);
                CurrentRegion.AddArea(_area);
                RelicMgr.AddRelicPad(this);
            }

            return success;
        }

        public AbstractGameKeep GetControllingKeep()
        {
            if (_controllingKeepResolved)
                return _controllingKeep;

            // KeepPosition pads already know their owner.  Use that explicit
            // relationship instead of inferring it from proximity.  WorldObject
            // pads (including temple pads) continue to use the legacy lookup.
            if (Component?.Keep != null)
            {
                _controllingKeep = Component.Keep.IsRelic ? null : Component.Keep;
                _controllingKeepResolved = true;
                return _controllingKeep;
            }

            if (GameServer.KeepManager == null)
                return null;

            AbstractGameKeep keep = GameServer.KeepManager?.GetClosestKeepToSpot(CurrentRegionID, X, Y, Z, RelicMgr.RelicPadKeepRadius);
            _controllingKeep = keep != null && !keep.IsRelic ? keep : null;
            _controllingKeepResolved = true;
            return _controllingKeep;
        }

        internal bool BindTempleLord(RelicTempleLord lord)
        {
            if (lord == null || !IsTemplePad)
                return false;

            if (_templeLord == lord)
                return true;

            if (_templeLord != null)
            {
                if (log.IsErrorEnabled)
                    log.Error($"Relic temple pad {Name} already has lord {_templeLord.Name}; refusing duplicate lord {lord.Name}.");

                return false;
            }

            _templeLord = lord;
            lord.TemplePad = this;
            lord.ApplyTemplePadBinding(this);
            _missingTempleLordWarned = false;

            if (log.IsInfoEnabled)
                log.Info($"Relic temple lord {lord.Name} bound to {Name} ({StaticRealm} {PadType}).");

            return true;
        }

        internal bool CanBindTempleLord(RelicTempleLord lord)
        {
            return lord != null && IsTemplePad && (_templeLord == null || _templeLord == lord);
        }

        internal void UnbindTempleLord(RelicTempleLord lord)
        {
            if (lord == null || _templeLord != lord)
                return;

            lord.TemplePad = null;
            _templeLord = null;
        }

        internal int GetEnemyPlayersNearTempleCount()
        {
            int count = 0;

            foreach (GamePlayer player in GetPlayersInRadius(TEMPLE_DEATH_MESSAGE_RADIUS))
            {
                if (player == null || !player.IsAlive)
                    continue;

                if (player.Realm == eRealm.None || player.Realm == StaticRealm)
                    continue;

                if (IsWithinRadius(player, TEMPLE_DEATH_MESSAGE_RADIUS))
                    count++;
            }

            return count;
        }

        public bool CanPickupFromTemple(GamePlayer player, GameRelic relic, out string reason)
        {
            reason = null;

            if (!IsTemplePad)
                return true;

            RelicTempleLord templeLord = _templeLord;

            if (templeLord == null)
            {
                reason = $"The temple power around {relic.GetName(0, false)} has no bound lord. Contact a server administrator.";

                if (!_missingTempleLordWarned)
                {
                    _missingTempleLordWarned = true;

                    if (log.IsWarnEnabled)
                        log.Warn($"Relic temple pad {Name} ({StaticRealm} {PadType}) has no registered temple lord.");
                }

                return false;
            }

            if (templeLord.IsAlive && templeLord.ObjectState == eObjectState.Active)
            {
                reason = $"{templeLord.GetName(0, true)} still guards {Name}. Defeat the temple lord before taking {relic.GetName(0, false)}.";
                return false;
            }

            return true;
        }

        public override bool RemoveFromWorld()
        {
            bool success = base.RemoveFromWorld();

            if (success)
            {
                if (_area != null)
                    CurrentRegion.RemoveArea(_area);

                RelicMgr.RemoveRelicPad(this);
            }

            return success;
        }

        public bool IsMountedHere(GameRelic relic)
        {
            return MountedRelics.Contains(relic);
        }

        public static void BroadcastDiscordRelic(string message, eRealm realm, string keepName)
        {
            int color;
            string avatarUrl;

            switch (realm)
            {
                case eRealm._FirstPlayerRealm:
                {
                    color = 16711680;
                    avatarUrl = string.Empty;
                    break;
                }
                case eRealm._LastPlayerRealm:
                {
                    color = 32768;
                    avatarUrl = string.Empty;
                    break;
                }
                default:
                {
                    color = 255;
                    avatarUrl = string.Empty;
                    break;
                }
            }

            if (DiscordClientManager.TryGetClient(WebhookType.RvR, out var client))
            {
                DiscordMessage discordMessage = new(
                    "",
                    username: "RvR",
                    avatarUrl: avatarUrl,
                    tts: false,
                    embeds:
                    [
                        new(
                            author: new(keepName),
                            color: color,
                            description: message
                        )
                    ]
                );

                client.SendToDiscordAsync(discordMessage);
            }
        }

        public bool MountRelic(GameRelic relic, bool returning)
        {
            if (MountedRelics.Count >= 1)
            {
                if (log.IsErrorEnabled)
                    log.Error($"Pad {Name} is already holding a relic, cannot mount {relic.Name}");

                return false;
            }

            if (!MountedRelics.Add(relic))
            {
                if (log.IsErrorEnabled)
                    log.Error($"Relic {relic.Name} is already mounted on pad {Name} (Returning: {returning})");

                return false;
            }

            if (relic.CurrentCarrier != null && !returning)
            {
                string message = LanguageMgr.GetTranslation(ServerProperties.Properties.SERV_LANGUAGE, "GameRelicPad.MountRelic.Stored", relic.CurrentCarrier.Name, GlobalConstants.RealmToName(relic.CurrentCarrier.Realm), relic.Name, Name);

                foreach (GamePlayer otherPlayer in ClientService.Instance.GetPlayers())
                {
                    otherPlayer.Out.SendMessage(LanguageMgr.GetTranslation(otherPlayer.Client.Account.Language, "GameRelicPad.MountRelic.Captured", GlobalConstants.RealmToName(relic.CurrentCarrier.Realm), relic.Name), eChatType.CT_ScreenCenterSmaller, eChatLoc.CL_SystemWindow);
                    otherPlayer.Out.SendMessage($"{message}\n{message}\n{message}", eChatType.CT_Important, eChatLoc.CL_SystemWindow);
                }

                NewsMgr.CreateNews(message, relic.CurrentCarrier.Realm, eNewsType.RvRGlobal, false);

                if (ServerProperties.Properties.DISCORD_ACTIVE && !string.IsNullOrEmpty(ServerProperties.Properties.DISCORD_RVR_WEBHOOK_ID))
                    BroadcastDiscordRelic(message, relic.CurrentCarrier.Realm, relic.Name);

                // Winning back a relic of our own is a different deed from taking an enemy's, and the
                // two are worth different standing. This branch is never reached by the automatic
                // return: that path mounts with returning set, and skips this block entirely.
                EStandingSource relicSource = relic.CurrentCarrier.Realm != relic.OriginalRealm
                    ? EStandingSource.RelicCapture
                    : EStandingSource.RelicRestored;

                List<GamePlayer> relicCapturers = new();

                foreach (GamePlayer player in relic.CurrentCarrier.GetPlayersInRadius(WorldMgr.VISIBILITY_DISTANCE * 5))
                {
                    if (player.Realm != relic.CurrentCarrier.Realm)
                        continue;

                    player.CapturedRelics++;
                    RealmStandingService.AwardSource(player, relicSource);
                    relicCapturers.Add(player);
                }

                RvrObjectives.OnRelicMounted(relic: relic, carrierRealm: relic.CurrentCarrier.Realm, players: relicCapturers);

                relic.LastCaptureDate = DateTime.Now;

                if (relic.CurrentCarrier.Realm != relic.OriginalRealm)
                {
                    string damageKind = relic.RelicType is eRelicType.Strength ? "weapon" : "spell";
                    string consequence = $"For as long as it holds this relic, {GlobalConstants.RealmToName(relic.CurrentCarrier.Realm)} deals {RelicBonusPolicy.MonsterDamagePerEnemyRelic * 100.0:0.#}% more {damageKind} damage to monsters and {RelicBonusPolicy.StructureDamagePerEnemyRelic * 100.0:0.#}% more to structures, its guards are {RelicBonusPolicy.GuardBonusPerEnemyRelic * 100.0:0.#}% stronger, and its realm standing bonuses are worth {RelicBonusPolicy.StandingGainPerEnemyRelic * 100.0:0.#}% more. {GlobalConstants.RealmToName(relic.OriginalRealm)}'s realm standing bonuses are worth {RelicBonusPolicy.StandingLossPerHomeRelicLost * 100.0:0.#}% less until it is won back.";

                    foreach (GamePlayer otherPlayer in ClientService.Instance.GetPlayers())
                        otherPlayer.Out.SendMessage(consequence, eChatType.CT_Important, eChatLoc.CL_SystemWindow);
                }

                Notify(RelicPadEvent.RelicMounted, this, new RelicPadEventArgs(relic.CurrentCarrier, relic));
            }
            else
            {
                string message = $"The {relic.Name} has been returned to {Name}.";

                foreach (GamePlayer otherPlayer in ClientService.Instance.GetPlayers())
                    otherPlayer.Out.SendMessage($"{message}\n{message}\n{message}", eChatType.CT_Important, eChatLoc.CL_SystemWindow);
            }

            relic.Realm = Realm;
            relic.CurrentRegionID = CurrentRegionID;
            UpdateRelicPositions();
            return true;
        }

        public void RemoveRelic(GameRelic relic)
        {
            if (!MountedRelics.Remove(relic))
            {
                if (log.IsErrorEnabled)
                    log.Error($"Relic {relic.Name} is not mounted on pad {Name}");

                return;
            }

            if (relic.CurrentCarrier != null)
            {
                string message = LanguageMgr.GetTranslation(ServerProperties.Properties.SERV_LANGUAGE, "GameRelicPad.RemoveRelic.Removed", relic.CurrentCarrier.Name, GlobalConstants.RealmToName((eRealm)relic.CurrentCarrier.Realm), relic.Name, Name);

                foreach (GamePlayer otherPlayer in ClientService.Instance.GetPlayers())
                    otherPlayer.Out.SendMessage($"{message}\n{message}\n{message}", eChatType.CT_Important, eChatLoc.CL_SystemWindow);

                NewsMgr.CreateNews(message, relic.CurrentCarrier.Realm, eNewsType.RvRGlobal, false);

                if (ServerProperties.Properties.DISCORD_ACTIVE && !string.IsNullOrEmpty(ServerProperties.Properties.DISCORD_RVR_WEBHOOK_ID))
                    BroadcastDiscordRelic(message, relic.CurrentCarrier.Realm, relic.Name);

                Notify(RelicPadEvent.RelicStolen, this, new RelicPadEventArgs(relic.CurrentCarrier, relic));
            }

            UpdateRelicPositions();
        }

        public int GetHostilePlayersOnPad(eRealm relicOwnerRealm)
        {
            ICollection<GamePlayer> players = GetPlayersInRadius(500);
            int hostileNearby = 0;

            foreach (GamePlayer player in players)
            {
                if (player.Realm == eRealm.None || player.Realm == relicOwnerRealm)
                    continue;

                hostileNearby++;
            }

            return hostileNearby;
        }

        public void RemoveRelics()
        {
            MountedRelics.Clear();
        }

        private void UpdateRelicPositions(bool persist = false)
        {
            int count = MountedRelics.Count;

            if (count == 0)
                return;

            if (count == 1)
            {
                foreach (GameRelic singleRelic in MountedRelics)
                {
                    SetRelicPosition(singleRelic, X, Y, Z, Heading, persist);
                    break;
                }

                return;
            }

            double baseRotation = (Heading - 1024) * Math.PI / 2048.0;
            double angleIncrement = 2 * Math.PI / count;
            int i = 0;

            foreach (GameRelic relic in MountedRelics)
            {
                const int Radius = 50;

                double angle = baseRotation + angleIncrement * i++;
                int relicX = (int) (X + Radius * Math.Cos(angle));
                int relicY = (int) (Y + Radius * Math.Sin(angle));
                int relicZ = Z;
                ushort relicHeading = (ushort) (2048 * angle / Math.PI + 3072);
                SetRelicPosition(relic, relicX, relicY, relicZ, relicHeading, persist);
            }
        }

        private void SetRelicPosition(GameRelic relic, int x, int y, int z, ushort heading, bool persist)
        {
            if (persist && relic.ObjectState == eObjectState.Active && relic.MoveTo(CurrentRegionID, x, y, z, heading))
            {
                relic.SaveIntoDatabase();
                return;
            }

            relic.CurrentRegionID = CurrentRegionID;
            relic.X = x;
            relic.Y = y;
            relic.Z = z;
            relic.Heading = heading;

            if (persist)
                relic.SaveIntoDatabase();
        }

        public class PadArea : Area.Circle
        {
            private static readonly Logger log = LoggerManager.Create(MethodBase.GetCurrentMethod().DeclaringType);

            private readonly GameRelicPad _parent;

            public PadArea(GameRelicPad parentPad) : base("", parentPad.X, parentPad.Y, parentPad.Z, PAD_AREA_RADIUS)
            {
                _parent = parentPad;
            }

            public override void OnPlayerEnter(GamePlayer player)
            {
                GameRelic relicOnPlayer = player.TempProperties.GetProperty<GameRelic>(GameRelic.PLAYER_CARRY_RELIC_WEAK);

                if (relicOnPlayer == null)
                    return;

                DOL.GS.Keeps.AbstractGameKeep controllingKeep = _parent.GetControllingKeep();

                // Temple pads (no controlling keep) enforce type — a Strength relic must go to a Strength temple
                // and a Magic relic to a Magic temple. Keep pads accept any relic type.
                if (controllingKeep == null && relicOnPlayer.RelicType != _parent.PadType)
                {
                    player.Client.Out.SendMessage($"This is a {_parent.PadType} relic temple. {relicOnPlayer.Name} cannot be stored here, bring it to the {relicOnPlayer.RelicType} temple.", eChatType.CT_Important, eChatLoc.CL_SystemWindow);
                    return;
                }

                // A realm cannot store their own relic inside a keep — it may only rest on a temple pad.
                if (controllingKeep != null && controllingKeep.Realm == relicOnPlayer.OriginalRealm)
                {
                    player.Client.Out.SendMessage($"You cannot secure {relicOnPlayer.Name} inside one of your own keeps. Return it to your realm's temple.", eChatType.CT_Important, eChatLoc.CL_SystemWindow);
                    return;
                }

                if (controllingKeep != null &&
                    relicOnPlayer.LastMountedKeepId == controllingKeep.KeepID &&
                    relicOnPlayer.PickupKeepRealm == controllingKeep.Realm)
                {
                    player.Client.Out.SendMessage($"You cannot secure {relicOnPlayer.Name} back into {controllingKeep.Name}. It must store it in a different keep.", eChatType.CT_Important, eChatLoc.CL_SystemWindow);
                    return;
                }

                if (player.Realm == _parent.Realm)
                {
                    if (log.IsDebugEnabled)
                        log.Debug($"Player {player.Name} captured relic {relicOnPlayer.Name}");

                    relicOnPlayer.RelicPadTakesOver(_parent, false);
                }
                else
                {
                    if (log.IsDebugEnabled)
                        log.Debug($"Player realm {GlobalConstants.RealmToName(player.Realm)} wrong realm on attempt to capture relic {relicOnPlayer.Name} of realm {GlobalConstants.RealmToName(relicOnPlayer.Realm)} on pad of realm {GlobalConstants.RealmToName(_parent.Realm)}");
                }
            }
        }
    }
}
