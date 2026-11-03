using System;
using DOL.Database;
using DOL.GS.PacketHandler;
using DOL.Logging;

namespace DOL.GS
{
    /// <summary>
    /// The <see cref="EStandingBonus.RealmPointSharing"/> realm standing bonus, driven by /rpshare.
    ///
    /// A holder names one of their own characters as the target, and from then on every character
    /// on the account playing in that target's realm splits the realm points an enemy player kill
    /// pays them: they keep half, a quarter is set aside for the target, and the last quarter is
    /// the price of sharing and is simply gone. The realm's relics move the price and nothing else:
    /// what an enemy relic saves the earner keeps, and what a lost home relic costs comes out of
    /// what they keep. Playing the target itself shares nothing, so the setting can be left
    /// standing while its owner plays either end of it.
    ///
    /// The split is taken from what the kill finally paid, after the server rate, the zone bonus
    /// and the rested bonus, which is why it lives inside
    /// <see cref="GamePlayer.GainRealmPoints(long, bool, bool, bool, ERealmPointGainOptions)"/>
    /// rather than at the reward site. The earner's rested buffer is still drained against the whole
    /// award, so sharing costs rested at the rate the full kill would have. The target's share is
    /// then paid exactly as banked: it is not modified again, and it neither spends nor gains from
    /// the receiving character's own rested buffer.
    ///
    /// Only an enemy player kill is ever shared. Keep and siege rewards, participation timers,
    /// quests, tokens and monster kills all pay the earner in full.
    ///
    /// The target is offline whenever a share is earned, because both characters sit on one account
    /// and only one of them can be logged in. The share is therefore banked on the target's own
    /// <see cref="DBPlayerSettings"/> row and paid out the next time that character enters the
    /// world. Banked points follow the character they were earned for, so changing the target later
    /// never redirects what is already waiting, and giving the bonus up stops the diversion without
    /// touching what has already been set aside.
    /// </summary>
    public static class RealmPointSharingPolicy
    {
        private static readonly Logger log = LoggerManager.Create(typeof(RealmPointSharingPolicy));

        /// <summary>
        /// The share of a kill that is lost as the price of sharing, before relics. An enemy relic the
        /// realm holds shrinks it and a home relic an enemy holds grows it; see <see cref="GetCostShare"/>.
        /// </summary>
        public const double CostShare = 0.25;

        /// <summary>The share of a kill that is set aside for the target character. Relics never change it.</summary>
        public const double TargetShare = 0.25;

        /// <summary>The share of a kill lost to sharing in a realm whose relics make standing worth <paramref name="relicFactor"/>.</summary>
        public static double GetCostShare(double relicFactor)
        {
            return RelicBonusPolicy.ScaleCost(cost: CostShare, factor: relicFactor);
        }

        /// <summary>The share of a kill the earner keeps once the other two are taken.</summary>
        public static double GetKeptShare(double relicFactor)
        {
            return 1.0 - TargetShare - GetCostShare(relicFactor);
        }

        /// <summary>
        /// The target a holder has named, resolved once so a kill costs no lookup. A target with a
        /// null <see cref="CharacterId"/> is "nothing set".
        /// </summary>
        public readonly struct ShareTarget
        {
            public static readonly ShareTarget None = default;

            public ShareTarget(string characterId, string name, eRealm realm, DBPlayerSettings settings)
            {
                CharacterId = characterId;
                Name = name;
                Realm = realm;
                Settings = settings;
            }

            public string CharacterId { get; }
            public string Name { get; }
            public eRealm Realm { get; }

            /// <summary>The target's settings row, held so banking a share is a write and no read.</summary>
            public DBPlayerSettings Settings { get; }

            public bool IsSet => CharacterId != null;
        }

        /// <summary>
        /// How a kill's realm points divide: what the target is owed and what the sharing costs.
        /// Whatever rounding leaves over stays with the earner, so a share never pays out more than
        /// the kill was worth.
        /// </summary>
        public static void GetSplit(long finalAmount, double relicFactor, out long shared, out long cost)
        {
            if (finalAmount <= 0)
            {
                shared = 0;
                cost = 0;
                return;
            }

            shared = (long) (finalAmount * TargetShare);

            // A little allowance for binary noise, so a relic scaled share that is whole on paper,
            // such as 1000 x 0.05, is not floored to one less.
            cost = (long) Math.Floor(finalAmount * GetCostShare(relicFactor) + 1e-9);
        }

        /// <summary>Whether the player's account holds the bonus in the realm they are playing.</summary>
        public static bool IsHeldBy(GamePlayer player)
        {
            return player != null && RealmStandingBonusMgr.IsEligibleFor(player: player, bonus: EStandingBonus.RealmPointSharing, value: out _);
        }

        /// <summary>
        /// The target this player is sharing to, resolved from the account setting the first time it
        /// is asked for and cached on the player afterwards. A setting naming a character that no
        /// longer exists on the account clears itself.
        /// </summary>
        public static ShareTarget GetTarget(GamePlayer player)
        {
            if (player is not BTPlayer btPlayer)
                return ShareTarget.None;

            if (btPlayer.RealmPointShareTargetResolved)
                return btPlayer.RealmPointShareTarget;

            ShareTarget target = Resolve(btPlayer);
            btPlayer.SetRealmPointShareTarget(target);
            return target;
        }

        /// <summary>
        /// What a kill took off an earner's award, and who it went to.
        /// <see cref="Diverted"/> is 0 whenever nothing was shared.
        /// </summary>
        public readonly struct ShareResult
        {
            public ShareResult(long shared, long cost, string targetName, double keptShare)
            {
                Shared = shared;
                Cost = cost;
                TargetName = targetName;
                KeptShare = keptShare;
            }

            public long Shared { get; }
            public long Cost { get; }
            public string TargetName { get; }

            /// <summary>The share of the kill the earner kept, as the realm's relics set the cost.</summary>
            public double KeptShare { get; }

            public long Diverted => Shared + Cost;

            /// <summary>
            /// Tells the earner where the missing points went. Sent after the award itself is
            /// reported, so the lines read in the order the points moved.
            /// </summary>
            public void SendMessage(GamePlayer player)
            {
                if (Diverted <= 0)
                    return;

                player.Out.SendMessage(
                    $"{Shared:N0} realm points are set aside for {TargetName}, and {Cost:N0} are lost to the cost of sharing.",
                    eChatType.CT_Important,
                    eChatLoc.CL_SystemWindow);
            }
        }

        /// <summary>
        /// Takes the shared quarter off this kill and banks it for the target. The result is empty
        /// for every player who does not hold the bonus and every reward that is not an enemy
        /// player kill, so the caller may apply it unconditionally.
        /// </summary>
        public static ShareResult OnRealmPointsEarned(GamePlayer player, long finalAmount)
        {
            if (finalAmount <= 0 || !IsHeldBy(player))
                return default;

            ShareTarget target = GetTarget(player);

            // Playing the target itself earns in full, and a character in another realm has no
            // business paying into a target it could never be grouped with.
            if (!target.IsSet || target.Realm != player.Realm || string.Equals(target.CharacterId, player.DBCharacter?.ObjectId, StringComparison.Ordinal))
                return default;

            double relicFactor = RelicMgr.GetStandingFactor(player.Realm);
            GetSplit(finalAmount, relicFactor, out long shared, out long cost);

            if (shared <= 0 && cost <= 0)
                return default;

            if (shared > 0 && !Bank(target, shared))
                return default;

            return new ShareResult(shared, cost, target.Name, GetKeptShare(relicFactor));
        }

        /// <summary>
        /// Pays a character everything banked for them and empties the bank. Called as the character
        /// enters the world, which is the only moment they can collect: the account cannot be
        /// playing the earner and the target at once.
        /// </summary>
        public static void PayPending(GamePlayer player)
        {
            if (player is not BTPlayer btPlayer)
                return;

            DBPlayerSettings settings = btPlayer.Settings;
            long pending = settings?.PendingSharedRealmPoints ?? 0;

            if (pending <= 0)
                return;

            settings.PendingSharedRealmPoints = 0;
            settings.Dirty = true;
            GameServer.Database.SaveObject(settings);

            player.Out.SendMessage(
                $"You collect {pending:N0} realm points shared from your other characters.",
                eChatType.CT_Important,
                eChatLoc.CL_SystemWindow);

            // Paid flat: the points took the server rate, the zone bonus, the relic bonus and the
            // earner's rested bonus on the way in, so they are handed over exactly as banked. The
            // receiver's own rested buffer is neither spent on them nor adds to them.
            player.GainRealmPoints(amount: pending, modify: false, sendMessage: false, notify: true, options: ERealmPointGainOptions.Flat);
        }

        /// <summary>What a character is owed, for the command to report.</summary>
        public static long GetPending(GamePlayer player)
        {
            return player is BTPlayer btPlayer ? btPlayer.Settings?.PendingSharedRealmPoints ?? 0 : 0;
        }

        /// <summary>
        /// Points this player's kills are being set aside for the named character. The name must
        /// belong to another character on the same account, or to the player themselves, in which
        /// case nothing is shared while they play it.
        /// </summary>
        public static bool TrySetTarget(GamePlayer player, string name, out string message)
        {
            message = null;

            if (player is not BTPlayer btPlayer || btPlayer.Client?.Account == null)
                return false;

            DbCoreCharacter character = FindCharacter(btPlayer.Client.Account, name);

            if (character == null)
            {
                message = $"You have no character named {name} on this account.";
                return false;
            }

            if ((eRealm) character.Realm != player.Realm)
            {
                message = $"{character.Name} does not fight for your realm. You can only share realm points with a character of the same realm.";
                return false;
            }

            DBPlayerSettings settings = GetOrCreateSettings(character.ObjectId);

            if (settings == null)
            {
                message = "Your realm point sharing could not be saved. Please try again.";
                return false;
            }

            if (!Store(btPlayer, character.ObjectId))
            {
                message = "Your realm point sharing could not be saved. Please try again.";
                return false;
            }

            btPlayer.SetRealmPointShareTarget(new ShareTarget(character.ObjectId, character.Name, (eRealm) character.Realm, settings));
            message = $"Your realm points are now shared with {character.Name}.";
            return true;
        }

        /// <summary>Stops sharing. Anything already banked for the old target stays banked.</summary>
        public static bool TryClearTarget(GamePlayer player)
        {
            if (player is not BTPlayer btPlayer || !Store(btPlayer, null))
                return false;

            btPlayer.SetRealmPointShareTarget(ShareTarget.None);
            return true;
        }

        private static ShareTarget Resolve(BTPlayer player)
        {
            string characterId = player.AccountSettings?.RealmPointShareTarget;

            if (string.IsNullOrEmpty(characterId))
                return ShareTarget.None;

            DbCoreCharacter character = FindCharacterById(player.Client?.Account, characterId);

            if (character == null)
            {
                // The named character has been deleted. Nothing is owed to a character that no
                // longer exists, so the setting is dropped rather than kept as a dangling id.
                Store(player, null);
                return ShareTarget.None;
            }

            DBPlayerSettings settings = GetOrCreateSettings(characterId);

            return settings == null
                ? ShareTarget.None
                : new ShareTarget(characterId, character.Name, (eRealm) character.Realm, settings);
        }

        private static bool Bank(ShareTarget target, long amount)
        {
            DBPlayerSettings settings = target.Settings;

            if (settings == null)
                return false;

            settings.PendingSharedRealmPoints += amount;
            settings.Dirty = true;

            if (GameServer.Database.SaveObject(settings))
                return true;

            // The share could not be written, so it is taken back off the row rather than left to
            // be paid out of a stale in memory value, and the kill pays the earner in full.
            settings.PendingSharedRealmPoints -= amount;

            if (log.IsErrorEnabled)
                log.Error($"Could not bank {amount} shared realm points for character {target.CharacterId}.");

            return false;
        }

        private static bool Store(BTPlayer player, string characterId)
        {
            DBAccountSettings settings = player.AccountSettings;

            if (settings == null)
                return false;

            settings.RealmPointShareTarget = characterId;
            settings.Dirty = true;
            return GameServer.Database.SaveObject(settings);
        }

        private static DBPlayerSettings GetOrCreateSettings(string characterId)
        {
            DBPlayerSettings settings = GameServer.Database.FindObjectByKey<DBPlayerSettings>(characterId);

            if (settings != null)
                return settings;

            settings = new DBPlayerSettings { PlayerID = characterId };
            return GameServer.Database.AddObject(settings) ? settings : null;
        }

        private static DbCoreCharacter FindCharacter(DbAccount account, string name)
        {
            DbCoreCharacter[] characters = account?.Characters;

            if (characters == null)
                return null;

            for (int index = 0; index < characters.Length; index++)
            {
                if (string.Equals(characters[index].Name, name, StringComparison.OrdinalIgnoreCase))
                    return characters[index];
            }

            return null;
        }

        private static DbCoreCharacter FindCharacterById(DbAccount account, string characterId)
        {
            DbCoreCharacter[] characters = account?.Characters;

            if (characters == null)
                return null;

            for (int index = 0; index < characters.Length; index++)
            {
                if (string.Equals(characters[index].ObjectId, characterId, StringComparison.Ordinal))
                    return characters[index];
            }

            return null;
        }
    }
}
