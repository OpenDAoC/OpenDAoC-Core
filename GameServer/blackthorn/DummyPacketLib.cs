using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using DOL.AI.Brain;
using DOL.Database;
using DOL.GS.Housing;
using DOL.GS.Keeps;
using DOL.GS.PacketHandler;
using DOL.GS.Quests;

namespace DOL.GS
{
    public class DummyPacketLib : IPacketLib
    {
        /// <summary>
        /// Defines a logger for this class.
        /// </summary>
        private static readonly Logging.Logger log = Logging.LoggerManager.Create(System.Reflection.MethodBase.GetCurrentMethod().DeclaringType);

        /// <summary>
        /// Semantic output captured for headless gameplay tests. Existing callers that
        /// only need a no-op packet library can ignore these collections.
        /// </summary>
        public List<DummyPacketMessage> Messages { get; } = new();

        public List<DummyPacketDialog> Dialogs { get; } = new();

        public List<ushort> DeletedObjectIds { get; } = new();

        public List<ushort> CreatedObjectIds { get; } = new();

        public List<ushort> UpdatedObjectIds { get; } = new();

        public List<ushort> RemovedObjectIds { get; } = new();

        public List<DummyInventoryUpdate> InventoryUpdates { get; } = new();

        public List<DummyPacketEffect> Effects { get; } = new();

        public List<DummyPacketSound> Sounds { get; } = new();

        public List<DummyTimerWindow> TimerWindows { get; } = new();

        public List<(string Caption, List<string> Lines)> CustomTextWindows { get; } = new();

        public List<ushort> TargetObjectIds { get; } = new();

        public int QuestUpdateCount { get; private set; }

        public bool AutoRespondToDialogs { get; set; } = true;

        /// <summary>
        /// Player to pass to callbacks when a headless client automatically answers a dialog.
        /// Real packet libraries receive this from the client session; dummy clients must provide
        /// it explicitly so callbacks can execute the same player gameplay path.
        /// </summary>
        public GamePlayer AutoResponsePlayer { get; set; }

        /// <summary>
        /// Keep everything sent, for tests. Off for bots: they live for hours and every update, message
        /// and sound piled up in these lists for good. With it off only the last few messages are kept.
        /// </summary>
        public bool Capture { get; set; } = true;

        /// <summary>Called for every chat message sent to this client (bots relay their combat to watching GMs).</summary>
        public Action<string, eChatType, eChatLoc> MessageSent { get; set; }

        private const int RecentMessageCount = 10;
        // A ring written without a lock: area messages ("X casts a spell") reach a bot from every worker
        // thread at once, and a lock per bot made casts and effects queue on bots in busy camps.
        private readonly string[] _recentMessages = new string[RecentMessageCount];
        private long _recentMessagesWritten;

        /// <summary>The last few chat messages, newest last (also when not capturing).</summary>
        public string[] RecentMessages()
        {
            long written = Interlocked.Read(ref _recentMessagesWritten);
            int count = (int) Math.Min(written, RecentMessageCount);
            string[] messages = new string[count];
            for (int i = 0; i < count; i++)
                messages[i] = Volatile.Read(ref _recentMessages[(written - count + i) % RecentMessageCount]) ?? string.Empty;
            return messages;
        }

        public void SendMessage(string msg, eChatType type, eChatLoc loc)
        {
            long slot = Interlocked.Increment(ref _recentMessagesWritten) - 1;
            Volatile.Write(ref _recentMessages[slot % RecentMessageCount], msg ?? string.Empty);
            if (Capture)
                Messages.Add(new DummyPacketMessage(msg ?? string.Empty, type, loc));
            MessageSent?.Invoke(msg ?? string.Empty, type, loc);
            // if (log.IsDebugEnabled)
            //     log.Debug(string.Format("({0}, {1}): {2}", type, loc, msg));
        }

        public void SendRawMessage(string msg, eChatType type, eChatLoc loc)
        {
            SendMessage(msg, type, loc);
        }

        public void SendCustomDialog(string msg, CustomDialogResponse callback)
        {
            if (msg == null)
                msg = "(null)";
            var dialog = new DummyPacketDialog(msg, callback);
            if (Capture) Dialogs.Add(dialog);
            if (callback == null)
            {
                // if (log.IsDebugEnabled)
                //     log.Debug(string.Format("(info dialog): {0}", msg));
            }
            else
            {
                // if (log.IsDebugEnabled)
                //     log.Debug(string.Format("Accepting dialog: {0} {1}\n\"{2}\"", callback.Target, callback.Method, msg));
                if (AutoRespondToDialogs)
                    dialog.Respond(AutoResponsePlayer, 1);
            }
        }

        public byte GetPacketCode(eServerPackets packetCode) { return 0; }
        public void SendTCP(GSTCPPacketOut packet)
        {
            packet.ReleasePooledObject();
        }
        public void SendWarlockChamberEffect(GamePlayer player) { }
        public void SendTCP(byte[] buf) { }
        public void SendTCPRaw(GSTCPPacketOut packet)
        { 
            packet.ReleasePooledObject();
        }
        public void SendUDP(GSUDPPacketOut packet)
        {
            packet.ReleasePooledObject();
        }
        public void SendUDP(byte[] buf) { }
        public void SendUDPRaw(GSUDPPacketOut packet)
        {
            packet.ReleasePooledObject();
        }
        public void SendVersionAndCryptKey() { }
        public void SendLoginDenied(eLoginError et) { }
        public void SendLoginGranted() { }
        public void SendLoginGranted(byte color) { } // help for rvr AND pvp servers
        public void SendSessionID() { }
        public void SendPingReply(ulong timestamp, ushort sequence) { }
        public void SendRealm(eRealm realm) { }
        public void SendCharacterOverview(eRealm realm) { }
        public void SendDupNameCheckReply(string name, byte nameExists) { }
        public void SendBadNameCheckReply(string name, bool bad) { }
        public void SendAttackMode(bool attackState) { }
        public void SendCharCreateReply(string name) { }
        public void SendCharStatsUpdate() { }
        public void SendCharResistsUpdate() { }
        public void SendRegions(ushort regionId) { }
        public void SendGameOpenReply() { }
        public void SendPlayerPositionAndObjectID() { }
        public void SendPlayerJump(bool headingOnly) { }
        public void SendPlayerInitFinished(byte mobs) { }
        public void SendUDPInitReply() { }
        public void SendTime() { }
        public void SendPlayerCreate(GamePlayer playerToCreate) { }
        public void SendObjectGuildID(GameObject obj, Guild guild) { }
        public void SendPlayerQuit(bool totalOut) { }
        public void SendDebugMode(bool on) { }
        public void SendModelChange(GameObject obj, ushort newModel) { }
        public void SendModelAndSizeChange(GameObject obj, ushort newModel, byte newSize) { }
        public void SendModelAndSizeChange(ushort objectId, ushort newModel, byte newSize) { }
        public void SendEmoteAnimation(GameObject obj, eEmote emote) { }
        public void SendNPCCreate(GameNPC npc) { }
        public void SendLivingEquipmentUpdate(GameLiving living) { }
        public void SendRegionChanged() { }
        public void SendUpdatePoints() { }
        public void SendUpdateMoney() { }
        public void SendUpdateMaxSpeed() { }
        public void SendCombatAnimation(GameObject attacker, GameObject defender, ushort weaponID, ushort shieldID, int style, byte stance, byte result, byte targetHealthPercent) { }
        public void SendStatusUpdate() { }
        public void SendDelveInfo(string info, string from = "") { }
        public void SendStatusUpdate(byte sittingFlag) { }
        public void SendSpellCastAnimation(GameLiving spellCaster, ushort spellID, ushort castingTime) { }
        public void SendSpellEffectAnimation(GameObject spellCaster, GameObject spellTarget, ushort spellid, ushort boltTime, bool noSound, byte success)
        {
            if (Capture) Effects.Add(new DummyPacketEffect(spellCaster?.ObjectID ?? 0, spellTarget?.ObjectID ?? 0, spellid, success));
        }
        public void SendRiding(GameObject rider, GameObject steed, bool dismount) { }
        public void SendFindGroupWindowUpdate(GamePlayer[] list) { }
        public void SendDialogBox(eDialogCode code, ushort data1, ushort data2, ushort data3, ushort data4, eDialogType type, bool autoWarpText, string message) { }
        public void SendGroupInviteCommand(GamePlayer invitingPlayer, string inviteMessage) { }
        public void SendGuildLeaveCommand(GamePlayer invitingPlayer, string inviteMessage) { }
        public void SendGuildInviteCommand(GamePlayer invitingPlayer, string inviteMessage) { }
        public void SendQuestSubscribeCommand(GameNPC invitingNPC, ushort questid, string inviteMessage) { }
        public void SendQuestAbortCommand(GameNPC abortingNPC, ushort questid, string abortMessage) { }
        public void SendGroupWindowUpdate() { }
        public void SendGroupMembersUpdate(ReadOnlySpan<GameLiving> livings) { }
        public void SendGroupMembersIconsUpdate(ReadOnlySpan<GameLiving> livings) { }
        public void SendGroupMembersMapUpdate(ReadOnlySpan<GameLiving> livings) { }
        public void SendInventoryItemsUpdate(List<DbInventoryItem> itemsToUpdate) => RecordInventory("items", itemsToUpdate?.Select(item => item.SlotPosition));
        public void SendInventorySlotsUpdate(List<eInventorySlot> slots) => RecordInventory("slots", slots?.Select(slot => (int)slot));
        public void SendInventoryItemsUpdate(eInventoryWindowType windowType, List<DbInventoryItem> itemsToUpdate) => RecordInventory(windowType.ToString(), itemsToUpdate?.Select(item => item.SlotPosition));
        public void SendInventoryItemsUpdate(IDictionary<int, DbInventoryItem> updateItems, eInventoryWindowType windowType) => RecordInventory(windowType.ToString(), updateItems?.Keys);
        public void SendInventoryItemsPartialUpdate(IDictionary<int, DbInventoryItem> items, eInventoryWindowType windowType) => RecordInventory($"{windowType}:partial", items?.Keys);
        public void SendDoorState(Region region, GameDoorBase door) { }
        public void SendMerchantWindow(MerchantTradeItems itemlist, eMerchantWindowType windowType) { }
        public void SendTradeWindow() { }
        public void SendCloseTradeWindow() { }
        public void SendPlayerDied(GamePlayer killedPlayer, GameObject killer) { }
        public void SendPlayerRevive(GamePlayer revivedPlayer) { }
        public void SendPlayerForgedPosition(GamePlayer player) { }
        public void SendUpdatePlayer() { }
        public void SendUpdatePlayerSkills(bool updateInternalCache) { }
        public void SendNonHybridSpellLines(bool updateInternalCache) { }
        public void SendUpdateWeaponAndArmorStats() { }
        public void SendCustomTextWindow(string caption, IList<string> text) { if (Capture) CustomTextWindows.Add((caption, text == null ? new List<string>() : new List<string>(text))); }
        public void SendEncumbrance() { }
        public void SendAddFriends(string[] friendNames) { }
        public void SendRemoveFriends(string[] friendNames) { }
        public void SendTimerWindow(string title, int seconds) { if (Capture) TimerWindows.Add(new DummyTimerWindow(title, seconds, false)); }
        public void SendCloseTimerWindow() { if (Capture) TimerWindows.Add(new DummyTimerWindow(string.Empty, 0, true)); }
        public void SendTrainerWindow() { }
        public void SendCustomTrainerWindow(int type, List<Tuple<Specialization, List<Tuple<Skill, byte>>>> tree) { }
        public void SendChampionTrainerWindow(int type) { }
        public void SendInterruptAnimation(GameLiving living) { }
        public void SendDisableSkill(List<(Skill, int)> skills) { }
        public void SendUpdateIcons(IList changedEffects, ref int lastUpdateEffectsCount) { }
        public void SendUpdateIcons(ref int lastUpdateEffectsCount, bool forced) { }
        public void SendClearAllIcons(ref int lastUpdateEffectsCount) { }
        public void SendLevelUpSound() { }
        public void SendRegionEnterSound(byte soundId) { }
        public void SendSoundEffect(ushort soundId, ushort zoneId, ushort x, ushort y, ushort z, ushort radius) { if (Capture) Sounds.Add(new DummyPacketSound("effect", soundId)); }
        public void SendDebugMessage(string format, params object[] parameters) { }
        public void SendDebugPopupMessage(string format, params object[] parameters) { }
        public void SendEmblemDialogue() { }
        public void SendWeather(uint x, uint width, ushort speed, ushort fogdiffusion, ushort intensity, ushort effects = 0) { }
        public void SendPlayerModelTypeChange(GamePlayer player, byte modelType) { }
        public void SendObjectDelete(GameObject obj)
        {
            if (obj?.ObjectID > 0)
                if (Capture) DeletedObjectIds.Add(obj.ObjectID);
        }
        public void SendObjectDelete(ushort oid)
        {
            if (oid > 0)
                if (Capture) DeletedObjectIds.Add(oid);
        }
        public void SendObjectUpdate(GameObject obj, bool udp = true) { if (Capture) RecordObject(UpdatedObjectIds, obj); }
        public void SendObjectRemove(GameObject obj) { if (Capture) RecordObject(RemovedObjectIds, obj); }
        public void SendObjectCreate(GameObject obj) { if (Capture) RecordObject(CreatedObjectIds, obj); }
        public void SendQuestListUpdate() { QuestUpdateCount++; }
        public void SendQuestUpdate(AbstractQuest quest) { QuestUpdateCount++; }
        public void SendQuestRemove(byte index) { QuestUpdateCount++; }
        public void SendConcentrationList() { }
        public void SendUpdateCraftingSkills() { }
        public void SendChangeTarget(GameObject newTarget) { if (Capture) TargetObjectIds.Add(newTarget?.ObjectID ?? 0); }
        public void SendChangeGroundTarget(int x, int y, int z) { }
        public void SendPetWindow(GameLiving pet, ePetWindowAction windowAction, eAggressionState aggroState, eWalkState walkState) { }
        public void SendKeepInfo(IGameKeep keep) { }
        public void SendKeepRealmUpdate(IGameKeep keep) { }
        public void SendKeepRemove(IGameKeep keep) { }
        public void SendKeepComponentInfo(IGameKeepComponent keepComponent) { }
        public void SendKeepComponentDetailUpdate(IGameKeepComponent keepComponent) { }
        public void SendKeepComponentRemove(IGameKeepComponent keepComponent) { }
        public void SendKeepComponentUpdate(IGameKeep keep, bool levelup) { }
        public void SendKeepClaim(IGameKeep keep, byte flag) { }
        public void SendKeepComponentInteract(IGameKeepComponent component) { }
        public void SendKeepComponentHookPoint(IGameKeepComponent component, int selectedHookPointIndex) { }
        public void SendKeepDoorUpdate(GameKeepDoor door) { }
        public void SendClearKeepComponentHookPoint(IGameKeepComponent component, int selectedHookPointIndex) { }
        public void SendHookPointStore(GameKeepHookPoint hookPoint) { }
        public void SendPlaySound(eSoundType soundType, ushort soundID) { if (Capture) Sounds.Add(new DummyPacketSound(soundType.ToString(), soundID)); }
        public void SendNPCsQuestEffect(GameNPC npc, eQuestIndicator indicator) { }
        public void SendMasterLevelWindow(byte ml) { }
        public void SendHexEffect(GamePlayer player, byte effect1, byte effect2, byte effect3, byte effect4, byte effect5) { }

        public void SendSiegeWeaponAnimation(GameSiegeWeapon siegeWeapon) { }
        public void SendSiegeWeaponFireAnimation(GameSiegeWeapon siegeWeapon, int timer) { }
        public void SendSiegeWeaponCloseInterface() { }
        public void SendSiegeWeaponInterface(GameSiegeWeapon siegeWeapon, int time) { }
        public void SendHouse(House house) { }
        public void SendHouseOccupied(House house, bool flagHouseOccuped) { }
        public void SendHousePermissions(House house) { }
        public void SendRemoveHouse(House house) { }
        public void SendGarden(House house, int i) { }
        public void SendHousePayRentDialog(string title) { }
        public void SendGarden(House house) { }
        public void SendEnterHouse(House house) { }
        public void SendExitHouse(House house, ushort unknown = 0) { }
        public void SendHouseUsersPermissions(House house) { }
        public void SendFurniture(House house) { }
        public void SendFurniture(House house, int i) { }
        public void SendToggleHousePoints(House house) { }
        public void SendRentReminder(House house) { }
        public void SendMovingObjectCreate(GameMovingObject obj) { }
        public void SendWarmapUpdate(ICollection<IGameKeep> list) { }
        public void SendWarmapDetailUpdate(List<List<byte>> fights, List<List<byte>> groups) { }
        public void SendWarmapBonuses() { }
        public bool SendLosCheckRequest(GameObject source, GameObject target, ILosCheckListener listener) { return false; }
        public void SendLivingDataUpdate(GameLiving living, bool updateStrings) { }
        public void SendPlayerTitles() { }
        public void SendPlayerTitleUpdate(GamePlayer player) { }
        public void SendSetControlledHorse(GamePlayer player) { }
        public void SendControlledHorse(GamePlayer player, bool flag) { }
        public void CheckLengthHybridSkillsPacket(ref GSTCPPacketOut pak, ref int maxSkills, ref int first) { }
        public void SendCrash(string str) { }
        public void SendRvRGuildBanner(GamePlayer player, bool show) { }
        public void SendPlayerFreeLevelUpdate() { }
        public void SendRegionColorScheme() { }
        public void SendRegionColorScheme(byte color) { }
        public void SendStarterHelp() { }
        public void SendVampireEffect(GameLiving living, bool show) { }
        public void SendXFireInfo(byte flag) { }
        public void SendMarketExplorerWindow() { }
        public void SendMarketExplorerWindow(List<DbInventoryItem> items, byte page, byte maxpage) { }
        public void SendConsignmentMerchantMoney(long money) { }
        public void SendMinotaurRelicMapRemove(byte id) { }
        public void SendMinotaurRelicMapUpdate(byte id, ushort region, int x, int y, int z) { }
        public virtual void SendMinotaurRelicWindow(GamePlayer player, int spell, bool flag) { }
        public virtual void SendMinotaurRelicBarUpdate(GamePlayer player, int xp) { }
        public virtual void SendBlinkPanel(byte flag) { }
        /// <summary>
        /// The bow prepare animation
        /// </summary>
        public int BowPrepare { get { return 0; } }
        /// <summary>
        /// The bow shoot animation
        /// </summary>
        public int BowShoot { get { return 0; } }
        /// <summary>
        /// one dual weapon hit animation
        /// </summary>
        public int OneDualWeaponHit { get { return 0; } }
        /// <summary>
        /// both dual weapons hit animation
        /// </summary>
        public int BothDualWeaponHit { get { return 0; } }
        // The real packet library stores the dialog's quest here before accepting a response.
        // Headless players need the same state; deciding whether to accept remains their job.
        public void SendQuestOfferWindow(GameObject questGiver, GamePlayer player, RewardQuestTemplate quest)
            => player.TempProperties.SetProperty(PlayerRewardQuestProgress.QUEST_ID_PROPERTY_KEY, quest);
        public void SendQuestRewardWindow(GameObject questGiver, GamePlayer player, PlayerRewardQuestProgress quest)
            => player.TempProperties.SetProperty(PlayerRewardQuestProgress.QUEST_ID_PROPERTY_KEY, quest);

        private void RecordInventory(string kind, IEnumerable<int> slots)
        {
            if (Capture) InventoryUpdates.Add(new DummyInventoryUpdate(kind, slots?.ToArray() ?? Array.Empty<int>()));
        }

        private static void RecordObject(List<ushort> destination, GameObject obj)
        {
            if (obj?.ObjectID > 0)
                destination.Add(obj.ObjectID); // Callers check Capture.
        }
    }

    public sealed record DummyPacketMessage(string Text, eChatType Type, eChatLoc Location);

    public sealed record DummyInventoryUpdate(string Kind, IReadOnlyList<int> Slots);

    public sealed record DummyPacketEffect(ushort CasterObjectId, ushort TargetObjectId, ushort SpellId, byte Success);

    public sealed record DummyPacketSound(string Type, ushort SoundId);

    public sealed record DummyTimerWindow(string Title, int Seconds, bool Closed);

    public sealed class DummyPacketDialog
    {
        public DummyPacketDialog(string text, CustomDialogResponse callback)
        {
            Text = text;
            Callback = callback;
        }

        public string Text { get; }
        public CustomDialogResponse Callback { get; }
        public byte? Response { get; private set; }

        public bool Respond(GamePlayer player, byte response)
        {
            if (Response is not null || Callback is null)
                return false;

            Response = response;
            Callback(player, response);
            return true;
        }
    }
}
