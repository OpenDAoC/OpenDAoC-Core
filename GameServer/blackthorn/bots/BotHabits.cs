using System;
using System.Collections.Generic;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using DOL.Database;
using DOL.GS.Commands;
using Newtonsoft.Json.Linq;

namespace DOL.GS.Bots
{
    /// <summary>
    /// What players do around the fighting. Through the launcher's own routes: answer group loot rolls,
    /// wear what they won and tidy their bags. In the world: wave at people they pass, cheer a level,
    /// answer whispers, and hang about town for a while after their errands, some sat down or away.
    /// Ticked from <see cref="BotBrain.Tick"/>, so it runs on the party's worker like the rest of the bot.
    /// </summary>
    public sealed class BotHabits
    {
        /// <summary>Off in tests that need bots to do exactly what their plan says, when it says it.</summary>
        internal static bool Enabled = true;

        /// <summary>How often a party stays on in town after its errands instead of leaving at once.</summary>
        internal static int TownLingerPercent = 40;

        private const int IntervalMilliseconds = 1000;
        private const int LootCheckMilliseconds = 3000;
        private const long WonItemMilliseconds = 2 * 60_000;
        private const int GreetRadius = 500;
        private const long GreetScanMilliseconds = 3000;
        private const long GreetAgainMilliseconds = 20 * 60_000;
        private const int GreetPercent = 50;
        private const long ReplyGapMilliseconds = 15_000;
        private const int RepliesPerPlayer = 4;
        private const long ReplyMemoryMilliseconds = 10 * 60_000;
        private const int QueuedWhispers = 8;
        private const long SortAgainMilliseconds = 20 * 60_000;

        private static readonly EmoteCommandHandler Emotes = new();
        private static readonly AFKCommandHandler Afk = new();
        private static readonly string[] Greetings = { "hi", "hey", "o/", "Hail!", "hey {0}", "Hi {0}!" };
        private static readonly string[] GreetEmotes = { "&wave", "&wave", "&bow", "&salute" };
        private static readonly string[] Grats = { "gz", "grats!", "gratz {0}", "Nice, grats", "gz {0}!" };
        private static readonly string[] IdleEmotes = { "&ponder", "&yawn", "&shrug", "&laugh" };
        private static readonly string[] AfkMessages = { "", "brb", "bio", "back in 2", "getting a drink" };

        private readonly BotPlayer _bot;
        private readonly List<(long At, Action<BotPlayer> Act)> _later = new();
        // Whispers arrive on the sender's thread; everything else here runs on the bot's tick.
        private readonly Queue<(GamePlayer From, string Text)> _whispers = new();
        private readonly Dictionary<string, (long Last, int Count)> _replies = new();
        private readonly Dictionary<string, long> _greeted = new();
        private Task<BotQuestClient.ActionResponse> _pending;
        private Action<JObject> _completed;
        private long _next;
        private long _nextLootCheck;
        private long _nextGreetScan;
        private long _nextSort;
        private long _nextIdleEmote;
        private long _nextGuildCheck = -1;
        private int _invitesLeft;
        private string _rollId;
        private string _rollChoice;
        private long _rollAt;
        private string _wonObjectId;
        private long _wonUntil;

        public BotHabits(BotPlayer bot) { _bot = bot; }

        /// <summary>Sits through this town stay rather than standing about.</summary>
        internal bool SitsWhileLingering { get; private set; }

        /// <summary>What the bot last did of its own accord, for /autobot info.</summary>
        public string Last { get; private set; } = string.Empty;

        internal void Tick(long now)
        {
            if (!Enabled || _bot.ObjectState != GameObject.eObjectState.Active)
                return;

            FinishRequest();
            TakeWhispers(now);
            RunDue(now);

            if (now < _next || !_bot.IsAlive)
                return;
            _next = now + IntervalMilliseconds;

            if (_pending == null)
            {
                if (!AnswerLootRoll(now))
                    WearWonItem(now);
            }
            if (_pending == null)
                CheckGuild(now);

            if (_bot.Party is not BotParty party)
                return;
            if (party.Lingering)
                Linger(now);
            if (!_bot.InCombat && !party.AnyFighting && !_bot.IsRiding)
                Greet(party, now);
        }

        #region Guild

        private const long GuildCheckMilliseconds = 60_000;
        private const int InvitesPerCheck = 4;

        /// <summary>
        /// Once a minute, like a player with the guild window open: read /guild/window. A member whose rank
        /// may invite then sends /guild/members/invite for a few guildless bots of the realm while the guild
        /// is under its share of the realm's bots (see <see cref="AutoBotGuilds"/>).
        /// </summary>
        private void CheckGuild(long now)
        {
            if (!AutoBotGuilds.Enabled || _bot.AutoBot == null)
                return;
            if (_nextGuildCheck < 0)
                _nextGuildCheck = now + Util.Random(0, (int) GuildCheckMilliseconds); // Spread bots over the minute.
            if (now < _nextGuildCheck)
                return;
            if (Send("guild/window", null, ReadGuildWindow))
                _nextGuildCheck = now + GuildCheckMilliseconds;
        }

        private void ReadGuildWindow(JObject window)
        {
            Guild guild = _bot.Guild;
            if (window.Value<bool?>("success") != true || !AutoBotGuilds.IsBotGuild(guild)
                || window["viewer"]?.Value<bool?>("canInviteMembers") != true)
                return;
            int members = window["guild"]?.Value<int?>("memberCount") ?? 0;
            int target = AutoBotGuilds.TargetSize(guild.Realm, AutoBotGuilds.GuildsOf(guild.Realm).Count);
            _invitesLeft = Math.Min(InvitesPerCheck, target - members);
            Invite();
        }

        private void Invite()
        {
            if (_invitesLeft-- <= 0)
                return;
            Guild guild = _bot.Guild;
            BotPlayer recruit = AutoBotGuilds.FindRecruit(_bot);
            if (recruit == null)
                return;
            Send("guild/members/invite", new { playerName = recruit.Name }, reply =>
            {
                if (reply.Value<bool?>("success") == true)
                {
                    AutoBotGuilds.Accept(reply.Value<string>("playerName") ?? recruit.Name, guild);
                    Last = $"invited {recruit.Name} to {guild.Name}";
                }
                Invite();
            });
        }

        #endregion

        #region Launcher

        private bool Send(string path, object body, Action<JObject> completed)
        {
            if (!_bot.QuestClient.TryAction(_bot, path, body, out Task<BotQuestClient.ActionResponse> task))
                return false;
            _pending = task;
            _completed = completed;
            Last = path;
            return true;
        }

        private void FinishRequest()
        {
            Task<BotQuestClient.ActionResponse> task = _pending;
            if (task == null || !task.IsCompleted)
                return;
            _pending = null;
            Action<JObject> completed = _completed;
            _completed = null;
            _bot.QuestClient.ReleaseAction(task);
            if (!task.IsCompletedSuccessfully)
            {
                _ = task.Exception; // A failed habit is tried again on its own schedule.
                return;
            }
            JObject json = task.Result.Json;
            if (json != null)
                completed?.Invoke(json);
        }

        /// <summary>
        /// The loot roll window: while the group has a roll open, read it through the launcher, think it
        /// over for a few seconds and choose. Need or roll on an upgrade; greed what nobody in an all-bot
        /// group needs, and pass everything else so the players in the group get it.
        /// </summary>
        private bool AnswerLootRoll(long now)
        {
            if (_rollId != null)
            {
                if (now < _rollAt)
                    return true;
                // Busy with another launcher request: keep the decision and send it next time.
                string rollId = _rollId;
                string choice = _rollChoice;
                if (!Send("loot-roll/choice", new { rollId, choice }, response => Chosen(response, rollId, choice)))
                    return false;
                _rollId = null;
                Last = $"chose {choice} on a loot roll";
                return true;
            }

            if (now < _nextLootCheck || !GroupLootRollService.HasPendingRoll(_bot))
                return false;
            _nextLootCheck = now + LootCheckMilliseconds;
            return Send("loot-roll/active", null, response => ReadRolls(response, GameLoop.GameLoopTime));
        }

        private void ReadRolls(JObject window, long now)
        {
            if (window["rolls"] is not JArray rolls)
                return;
            foreach (JToken roll in rolls)
            {
                if (roll.Value<bool>("resolved") || roll.Value<string>("choice") != "Pending")
                    continue;
                string rollId = roll.Value<string>("rollId");
                DbInventoryItem item = GroupLootRollService.FindRollItem(rollId);
                if (item == null)
                    continue;
                bool needGreed = roll.Value<string>("mode") == nameof(LootRollMode.NeedGreed);
                bool upgrade = _bot.UpgradeFor(item).Gain > 0;
                _rollId = rollId;
                _rollChoice = ChooseRoll(needGreed, upgrade, OnlyBotsInGroup());
                _rollAt = now + Util.Random(1500, 6000);
                if (upgrade)
                {
                    _wonObjectId = item.ObjectId;
                    _wonUntil = now + WonItemMilliseconds;
                }
                return;
            }
        }

        /// <summary>A refused roll (out of rolls for now) is closed instead, as a player would on seeing the error.</summary>
        private void Chosen(JObject response, string rollId, string choice)
        {
            if (response.Value<bool?>("success") != false || choice == "Pass")
                return;
            _rollId = rollId;
            _rollChoice = "Pass";
            _rollAt = GameLoop.GameLoopTime + Util.Random(1000, 3000);
            Last = $"loot roll refused ({response.Value<string>("error")}); passing";
        }

        internal static string ChooseRoll(bool needGreed, bool upgrade, bool onlyBots)
        {
            if (upgrade)
                return needGreed ? "Need" : "Roll";
            return needGreed && onlyBots ? "Greed" : "Pass";
        }

        private bool OnlyBotsInGroup()
        {
            if (_bot.Group == null)
                return true;
            foreach (GamePlayer player in _bot.Group.GetPlayersInTheGroup())
            {
                if (player is not BotPlayer)
                    return false;
            }
            return true;
        }

        /// <summary>A won upgrade lands in the bags; put it on from the inventory window.</summary>
        private void WearWonItem(long now)
        {
            if (_wonObjectId == null)
                return;
            if (now > _wonUntil || _bot.InCombat)
            {
                if (now > _wonUntil)
                    _wonObjectId = null;
                return;
            }
            foreach (DbInventoryItem item in _bot.Inventory.GetItemRange(eInventorySlot.FirstBackpack, eInventorySlot.LastBackpack))
            {
                if (item.ObjectId != _wonObjectId)
                    continue;
                if (_bot.UpgradeFor(item).Gain > 0 && Send("equip-item", new { objectId = item.ObjectId }, null))
                    _wonObjectId = null;
                return;
            }
        }

        #endregion

        #region Town

        /// <summary>The party stays on in town: some sit, some step away, everyone tidies their bags.</summary>
        internal void StartLinger(long now, long until)
        {
            SitsWhileLingering = Util.Chance(50);
            _nextIdleEmote = now + Util.Random(10_000, 30_000);
            _nextSort = Math.Min(_nextSort, now + Util.Random(2000, 15_000));
            if (Util.Chance(20) && until - now > 40_000)
            {
                string message = AfkMessages[Util.Random(AfkMessages.Length - 1)];
                Later(now + Util.Random(5000, 20_000), bot => bot.Habits.GoAfk(message));
            }
        }

        internal void EndLinger()
        {
            SitsWhileLingering = false;
            if (IsAfk)
                Afk.OnCommand(_bot.Client, new[] { "&afk" });
        }

        private bool IsAfk => _bot.TempProperties.GetProperty<string>(GamePlayer.AFK_MESSAGE) != null;

        private void GoAfk(string message)
        {
            if (!IsAfk && _bot.Party?.Lingering == true)
                Afk.OnCommand(_bot.Client, string.IsNullOrEmpty(message) ? new[] { "&afk" } : new[] { "&afk", message });
        }

        private void Linger(long now)
        {
            if (now >= _nextSort && _pending == null && !_bot.IsCrafting && Send("sort-inventory", new { }, null))
                _nextSort = now + SortAgainMilliseconds;

            if (now >= _nextIdleEmote)
            {
                _nextIdleEmote = now + Util.Random(20_000, 45_000);
                if (!IsAfk && Util.Chance(30))
                    Emote(IdleEmotes[Util.Random(IdleEmotes.Length - 1)], null);
            }
        }

        #endregion

        #region Social

        /// <summary>Someone from the realm walks by: about half the time, one of the party waves or says hi.</summary>
        private void Greet(BotParty party, long now)
        {
            if (now < _nextGreetScan || IsAfk)
                return;
            _nextGreetScan = now + GreetScanMilliseconds + Util.Random(0, 1000);

            Dictionary<string, long> greeted = party.GreetedPlayers;
            foreach (GamePlayer player in _bot.GetPlayersInRadius(GreetRadius))
            {
                if (player is BotPlayer || player == _bot || !player.IsAlive || player.Realm != _bot.Realm
                    || player.IsStealthed || player.Client?.Account == null)
                    continue;
                if (greeted.TryGetValue(player.InternalID, out long until) && now < until)
                    continue;
                greeted[player.InternalID] = now + GreetAgainMilliseconds;
                if (!Util.Chance(GreetPercent))
                    continue;

                QueueGreeting(player, now);
                return;
            }

            if (greeted.Count > 64)
            {
                List<string> stale = new();
                foreach (KeyValuePair<string, long> entry in greeted)
                {
                    if (entry.Value <= now)
                        stale.Add(entry.Key);
                }
                foreach (string key in stale)
                    greeted.Remove(key);
            }
        }

        // Its own method so the lambdas' captured state is allocated only for a greeting: captured in the loop
        // above, it was allocated for every player in range, mostly other bots (1.3 MB/s in a server 10 GC trace).
        private void QueueGreeting(GamePlayer passerby, long now)
        {
            if (Util.Chance(60))
                Later(now + Util.Random(500, 2500), bot => bot.Habits.Emote(GreetEmotes[Util.Random(GreetEmotes.Length - 1)], passerby));
            else
                Later(now + Util.Random(1000, 4000), bot =>
                {
                    string hello = string.Format(Greetings[Util.Random(Greetings.Length - 1)], passerby.Name);
                    if (bot.Say(hello))
                        bot.Habits.Last = $"said \"{hello}\" to {passerby.Name}";
                });
        }

        /// <summary>A level: cheer, and the rest of the party says grats in group chat.</summary>
        internal void OnLevelUp(long now)
        {
            if (!Enabled)
                return;
            Later(now + Util.Random(1000, 3000), bot => bot.Habits.Emote("&cheer", null));
            if (_bot.Party is not BotParty party)
                return;
            string name = _bot.Name;
            foreach (BotPlayer member in party.Members)
            {
                if (member != _bot && Util.Chance(50))
                    member.Habits.Later(now + Util.Random(2000, 7000), bot => bot.Brain.Say(string.Format(Grats[Util.Random(Grats.Length - 1)], name)));
            }
        }

        /// <summary>Called on the sender's thread; answered on the bot's own tick.</summary>
        internal void OnWhisper(GamePlayer from, string text)
        {
            if (!Enabled || from == null || string.IsNullOrWhiteSpace(text))
                return;
            lock (_whispers)
            {
                if (_whispers.Count < QueuedWhispers)
                    _whispers.Enqueue((from, text));
            }
        }

        /// <summary>
        /// Answers whispers after the time it takes to read and type, a few times per person at most.
        /// Away bots keep them until they are back, then say sorry.
        /// </summary>
        private void TakeWhispers(long now)
        {
            // Nearly always empty: look before taking the lock, which every bot did every tick. A racy read only delays a whisper by a tick.
            if (IsAfk || _whispers.Count == 0)
                return;
            while (true)
            {
                (GamePlayer from, string text) whisper;
                lock (_whispers)
                {
                    if (_whispers.Count == 0)
                        return;
                    whisper = _whispers.Dequeue();
                }

                string key = whisper.from.InternalID;
                _replies.TryGetValue(key, out (long Last, int Count) seen);
                if (now - seen.Last > ReplyMemoryMilliseconds)
                    seen = (0, 0);
                if (seen.Count >= RepliesPerPlayer || now - seen.Last < ReplyGapMilliseconds)
                    continue;

                string reply = ReplyTo(_bot, whisper.text, seen.Count);
                _replies[key] = (now, seen.Count + 1);
                GamePlayer to = whisper.from;
                Later(now + 2500 + reply.Length * 60 + Util.Random(0, 2500), bot =>
                {
                    if (to.ObjectState == GameObject.eObjectState.Active && to.Client?.Player == to && bot.SendPrivateMessage(to, reply))
                        bot.Habits.Last = $"told {to.Name}: {reply}";
                });
            }
        }

        private static readonly Regex AskGroup = new(@"\b(inv|invite|grp|group|lfg|lfm|join|room)\b", RegexOptions.IgnoreCase | RegexOptions.Compiled);
        private static readonly Regex AskLevel = new(@"\b(lvl|level|lv)\b", RegexOptions.IgnoreCase | RegexOptions.Compiled);
        private static readonly Regex AskDoing = new(@"\b(where|wyd|doing|up to|camp|hunting)\b", RegexOptions.IgnoreCase | RegexOptions.Compiled);
        private static readonly Regex Thanks = new(@"\b(ty|thx|thanks|thank you|tyvm)\b", RegexOptions.IgnoreCase | RegexOptions.Compiled);
        private static readonly Regex Hello = new(@"^\s*(hi|hey|hello|yo|sup|hail|heya|o/)\b", RegexOptions.IgnoreCase | RegexOptions.Compiled);

        /// <summary>What a bot whispers back, from what was asked and how often this person already asked.</summary>
        internal static string ReplyTo(BotPlayer bot, string text, int alreadyAnswered)
        {
            if (AskGroup.IsMatch(text))
            {
                if (bot.Owner != null)
                    return $"Ask {bot.Owner.Name}, it's their group.";
                return bot.Party?.Members.Count >= 8 ? "We're full, sorry." : "Sorry, we're set for now.";
            }
            if (AskLevel.IsMatch(text))
                return $"{bot.Level} {bot.CharacterClass.Name}.";
            if (AskDoing.IsMatch(text))
                return Doing(bot);
            if (Thanks.IsMatch(text))
                return "np";
            if (Hello.IsMatch(text))
                return alreadyAnswered == 0 ? "hey" : "hi again";
            return alreadyAnswered == 0 ? Doing(bot) : "Sorry, bit busy right now.";
        }

        internal static string Doing(BotPlayer bot)
        {
            string zone = bot.CurrentZone?.Description ?? "around here";
            if (bot.Party == null)
                return bot.Owner != null ? $"Helping {bot.Owner.Name} out." : $"Just hanging about in {zone}.";
            return bot.Party.Planner.Activity switch
            {
                BotActivity.Hunting => $"Camping in {zone} with my group.",
                BotActivity.Resting => "Med break, then back to pulling.",
                BotActivity.Questing => $"Doing a quest in {zone}.",
                BotActivity.InTown or BotActivity.TravellingToTown => "In town, training and shopping.",
                BotActivity.ChoosingSpot or BotActivity.TravellingToSpot => $"Heading for a camp in {zone}.",
                BotActivity.Wandering => $"Exploring {zone}.",
                BotActivity.StartingTrial or BotActivity.InTrial => "Running a Time Trial.",
                BotActivity.Dead => "Died, heading back.",
                _ => $"Just hanging about in {zone}."
            };
        }

        #endregion

        /// <summary>Plays an emote the way the /emote commands do, at a target when there is one.</summary>
        private void Emote(string command, GameObject target)
        {
            if (!_bot.IsAlive || _bot.InCombat || _bot.attackComponent.AttackState)
                return;
            GameObject before = _bot.TargetObject;
            if (target != null)
                _bot.TargetObject = target;
            try
            {
                Emotes.OnCommand(_bot.Client, new[] { command });
            }
            finally
            {
                if (target != null)
                    _bot.TargetObject = before;
            }
            Last = target != null ? $"{command} at {target.Name}" : command;
        }

        // Level ups queue other members' grats from whichever thread the kill was on.
        private void Later(long at, Action<BotPlayer> act)
        {
            lock (_later)
                _later.Add((at, act));
        }

        private void RunDue(long now)
        {
            List<Action<BotPlayer>> due = null;
            lock (_later)
            {
                for (int i = _later.Count - 1; i >= 0; i--)
                {
                    if (now < _later[i].At)
                        continue;
                    (due ??= new()).Add(_later[i].Act);
                    _later.RemoveAt(i);
                }
            }
            if (due == null)
                return;
            for (int i = due.Count - 1; i >= 0; i--)
                due[i](_bot);
        }
    }
}
