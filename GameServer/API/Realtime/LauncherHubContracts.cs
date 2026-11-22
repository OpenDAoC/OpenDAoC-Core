using Blackthorn.GS;
using DOL.GS.API;
using System;
using System.Collections;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Reflection;
using System.Threading.Tasks;

namespace DOL.GS.API.Realtime
{
    public interface ILauncherHubClient
    {
        Task ClientStateUpdated(ClientStateUpdateMessage message);
        Task ActiveWeaponSlotUpdated(ActiveWeaponSlotUpdateMessage message);
        Task StatusEffectsUpdated(StatusEffectsUpdateMessage message);
        Task StatusEffectsChanged(StatusEffectsChangeMessage message);
        Task FloatingUiEventReceived(FloatingUiEventMessage message);
        Task SpecSwapUpdated(SpecSwapUpdateMessage message);
        Task LiveSpecSwapRequested(SpecSwapUpdateMessage message);
        Task RefetchQuests();
        Task RefetchExplorationPolygons(RefetchExplorationPolygonsMessage message);
        Task AccountHomeUpdated();
        Task FriendPresenceUpdated(FriendPresenceUpdateMessage message);
        Task FriendGraphUpdated(FriendGraphUpdateMessage message);
        Task InventoryUpdated();
        Task PartialInventoryUpdated(PartialInventoryUpdateMessage message);
        Task AccountVaultUpdated(AccountVaultUpdateMessage message);
        Task HouseVaultUpdated(HouseVaultUpdateMessage message);
        Task HouseVaultSelected(HouseVaultSelectedMessage message);
        Task ConsignmentMerchantUpdated(ConsignmentMerchantUpdateMessage message);
        Task ConsignmentMerchantSelected(ConsignmentMerchantSelectedMessage message);
        Task OpenWindowRequested(OpenWindowUpdateMessage message);
        Task CloseWindowRequested(CloseWindowUpdateMessage message);
        Task CurrentCraftQueueUpdated(CurrentCraftQueueUpdateMessage message);
        Task QueueStateUpdated(QueueStateUpdateMessage message);
        Task QuestProgressUpdated(QuestProgressUpdateMessage message);
        Task ChatMessageReceived(LauncherChatMessage message);
        Task CommandCenterMessageReceived(CommandCenterMessage message);
        Task BTChatTabOverwritten(BTChatTabUpdateMessage message);
        Task AllMapObjectsUpdated(MapObjectsUpdateMessage message);
        Task MapObjectsUpdated(MapObjectsUpdateMessage message);
        Task ServerMessage(string messageJson);
    }

    public sealed class RefetchExplorationPolygonsMessage
    {
        public int ZoneId { get; set; }
    }

    public sealed class ClientStateUpdateMessage
    {
        public int State { get; set; }
    }

    public sealed class ActiveWeaponSlotUpdateMessage
    {
        // eActiveWeaponSlot: 0 = standard, 1 = twohand, 2 = ranged.
        public int Slot { get; set; }
    }

    // Property names are kept short because they are repeated for every effect in every message.
    public sealed class StatusEffectMessage
    {
        public int Id { get; set; }                 // Stable for the life of the effect instance.
        public int Icon { get; set; }
        // Which table Icon is a row in. The game client is told the same thing by the byte after the icon index in
        // SendUpdateIcons, and cannot draw the icon without it: the two id spaces overlap almost completely, so
        // 4275 is Galaxy of Scintillation read as a spell and Concentration read as an icon.
        //   "icon"  -> an icons.csv row id, used directly.
        //   "spell" -> a spells.csv row id, whose own Icon column gives the icons.csv row.
        public string Kind { get; set; }
        public int Secs { get; set; }               // Remaining seconds; counted down by the launcher.
        public bool Imm { get; set; }               // Immunity or suppressed by a stronger effect ("protected by").
        public bool Pos { get; set; }               // Buff when true, debuff when false.
        public int Tip { get; set; }                // Tooltip / delve id.
        public string Name { get; set; }
    }

    public sealed class StatusEffectsUpdateMessage
    {
        public int Seq { get; set; }
        public List<StatusEffectMessage> Effects { get; set; }
    }

    public sealed class StatusEffectsChangeMessage
    {
        public int Seq { get; set; }
        public List<StatusEffectMessage> Added { get; set; }
        public List<StatusEffectMessage> Updated { get; set; }
        public List<int> Removed { get; set; }
    }

    public sealed class FriendPresenceUpdateMessage
    {
        public string AccountName { get; set; }
        public string DisplayName { get; set; }
        public bool IsOnline { get; set; }
        public bool PrivacyMode { get; set; }
        public string CharacterName { get; set; }
        public string ZoneName { get; set; }
        public string ClassName { get; set; }
        public int ClassId { get; set; }
        public int Level { get; set; }
        public string CardSubtitle { get; set; }
        public FriendPresenceStatusMessage Status { get; set; }
    }

    public sealed class FriendPresenceStatusMessage
    {
        public string Text { get; set; }
        public DateTime UpdatedAt { get; set; }
    }

    public sealed class FriendGraphUpdateMessage
    {
        public string AccountName { get; set; }
        public string Operation { get; set; }
        public string FriendAccountName { get; set; }
        public FriendGraphFriendMessage Friend { get; set; }
        public FriendGraphRequestMessage Request { get; set; }
        public FriendGraphActivityMessage Activity { get; set; }
    }

    public sealed class FriendGraphFriendMessage
    {
        public string FriendId { get; set; }
        public string AccountName { get; set; }
        public string DisplayName { get; set; }
        public bool IsFavorite { get; set; }
        public bool IsOnline { get; set; }
        public bool PrivacyMode { get; set; }
        public string CharacterName { get; set; }
        public string ZoneName { get; set; }
        public string ClassName { get; set; }
        public int ClassId { get; set; }
        public int Level { get; set; }
        public DateTime LastPlayed { get; set; }
        public string CardSubtitle { get; set; }
        public FriendPresenceStatusMessage Status { get; set; }
    }

    public sealed class FriendGraphRequestMessage
    {
        public string RequestId { get; set; }
        public string RequesterAccountName { get; set; }
        public string RequesterDisplayName { get; set; }
        public string RequesterCharacterName { get; set; }
        public DateTime CreatedAt { get; set; }
    }

    public sealed class FriendGraphActivityMessage
    {
        public string FriendAccountName { get; set; }
        public string FriendDisplayName { get; set; }
        public string EventType { get; set; }
        public string Message { get; set; }
        public bool PrivacyMode { get; set; }
        public string CharacterName { get; set; }
        public string ZoneName { get; set; }
        public string ClassName { get; set; }
        public DateTime CreatedAt { get; set; }
    }

    public enum FloatingUiEventType
    {
        DamageDone = 1,
        DamageTaken = 2,
        SpellResisted = 3,
        RealmPointsGained = 4,
        ExperienceGained = 5,
        HealingDone = 6,
        Parried = 7,
        Evaded = 8,
        QuestStepProgress = 9,
        Blocked = 10,
        Missed = 11,
        Fumbled = 12,
        YouParried = 13,
        YouEvaded = 14,
        YouBlocked = 15,
        YouMissed = 16,
        YouFumbled = 17,
        SpellImmune = 18,
    }

    // Serialized as a small integer so the launcher can tell weapon swings apart
    // from spells, DoT ticks and procs without any extra payload.
    public enum FloatingUiDamageSource
    {
        Unknown = 0,
        Weapon = 1,
        Spell = 2,
        DamageOverTime = 3,
        DamageAdd = 4,
        DamageShield = 5,
        Proc = 6,
        Siege = 7,
        OffHandWeapon = 8,
    }

    public sealed class FloatingUiEventMessage
    {
        public FloatingUiEventType Type { get; set; }
        public long Amount { get; set; }
        public bool Crit { get; set; }
        public FloatingUiDamageSource Source { get; set; }
        public int GoalType { get; set; }
        public int Current { get; set; }
        public int Target { get; set; }
        public string StepText { get; set; }
        public string StepDisplayText { get; set; }
    }

    public sealed class SpecSwapUpdateMessage
    {
        // Identify a notification, not a destination slot. Players can return
        // to the same spec after a missed event or a failed launcher operation.
        public string SwapId { get; set; } = System.Guid.NewGuid().ToString("N");
        public string CharacterName { get; set; }
        public int PreviousSpecSwapId { get; set; }
        public int NewSpecSwapId { get; set; }
        // [BT] Trained hybrid spell name -> the bolstered spell listed in its place. The launcher
        // renames the spell hotkeys when it first copies the bars into a bolster slot.
        public System.Collections.Generic.Dictionary<string, string> SpellRenames { get; set; }
    }

    public sealed class QuestProgressStepUpdateMessage
    {
        public int StepId { get; set; }
        public int Current { get; set; }
        public int Max { get; set; }
        public bool IsActive { get; set; }
        public bool IsComplete { get; set; }
        public string StepText { get; set; }
        public string StepDisplayText { get; set; }

        // Alternative goal group. 0 = individually required. Steps sharing a non-zero group are
        // alternatives - completing any one of them satisfies all of them.
        public int GoalGroup { get; set; }
    }

    public sealed class QuestProgressUpdateMessage
    {
        public int QuestId { get; set; }
        public int CurrentStepId { get; set; }
        public List<int> ActiveStepIds { get; set; }
        public bool IsComplete { get; set; }
        public string Description { get; set; }
        public List<QuestProgressStepUpdateMessage> Steps { get; set; }

        // Full replacement marker set for this quest, matching what /quests/get would return for it.
        // Carries the newly active step's markers so the client does not need to refetch on a step advance.
        public List<MapObjectMessageMarker> Markers { get; set; }
    }

    public sealed class PartialInventorySlotUpdateMessage
    {
        public int Slot { get; set; }
        public AppInventoryItem Item { get; set; }
    }

    /// <summary>
    /// Base for the partial inventory pushes. Each container carries its own monotonic revision: the client
    /// applies an update only when its last applied revision for that container equals <see cref="PrevRevision"/>,
    /// and otherwise refetches the container to re-anchor on the revision the fetch route returns.
    /// </summary>
    public abstract class InventoryRevisionUpdateMessage
    {
        // Revision this update produces for its container.
        public int Revision { get; set; }

        // Revision this update must be applied on top of. A mismatch means the client missed an update.
        public int PrevRevision { get; set; }
    }

    public sealed class PartialInventoryUpdateMessage : InventoryRevisionUpdateMessage
    {
        public List<PartialInventorySlotUpdateMessage> Updates { get; set; }
    }

    public sealed class AccountVaultUpdateMessage : InventoryRevisionUpdateMessage
    {
        // "account1" or "account2" — identifies which vault type these slots belong to.
        public string VaultType { get; set; }

        // Slots are the account vault's DB slot positions (2500-2699), matching the /inventory/vault fetch.
        public List<PartialInventorySlotUpdateMessage> Updates { get; set; }
    }

    public sealed class HouseVaultUpdateMessage : InventoryRevisionUpdateMessage
    {
        // House number + vault index (0-7) identify which house vault these slots belong to.
        public int HouseNumber { get; set; }
        public int VaultIndex { get; set; }

        // Slots are the house vault's DB slot positions (1000-1799), matching the house vault fetch.
        public List<PartialInventorySlotUpdateMessage> Updates { get; set; }
    }

    public sealed class HouseVaultSelectedMessage
    {
        // Fired when the player targets a house vault they can view. The client can (re)fetch the
        // targeted vault's contents if its window is open.
        public int HouseNumber { get; set; }
        public int VaultIndex { get; set; }
    }

    public sealed class ConsignmentMerchantUpdateMessage : InventoryRevisionUpdateMessage
    {
        // House number identifies the consignment merchant (one per house).
        public int HouseNumber { get; set; }

        // Slots are the merchant's DB slot positions (2000-2099), matching the consignment fetch.
        public List<PartialInventorySlotUpdateMessage> Updates { get; set; }
    }

    public sealed class ConsignmentMerchantSelectedMessage
    {
        // Fired when the player targets a consignment merchant they can manage. The client can (re)fetch
        // the merchant's contents if its window is open.
        public int HouseNumber { get; set; }
    }

    public sealed class OpenWindowUpdateMessage
    {
        public string WindowName { get; set; }
        public int Scale { get; set; }
        public string ExtraDataJson { get; set; }
    }

    public sealed class CloseWindowUpdateMessage
    {
        public string WindowName { get; set; }
    }

    public sealed class CurrentCraftQueueUpdateMessage
    {
        public List<string> Idnbs { get; set; }
    }

    public sealed class QueueStateUpdateMessage
    {
        public bool QueueEnabled { get; set; }
        public bool BypassQueue { get; set; }
        public bool InQueue { get; set; }
        public bool ReadyToEnter { get; set; }
        public int Position { get; set; }
        public int WaitingCount { get; set; }
        public int ActiveLoginAdmissions { get; set; }
        public int LoginAdmissionCapacity { get; set; }
        public int ActiveClients { get; set; }
        public int Capacity { get; set; }
        public System.DateTime? GrantExpiresAtUtc { get; set; }

        /// <summary>
        /// Milliseconds left on the grant when the snapshot was built. Launchers time the grant from
        /// this rather than comparing GrantExpiresAtUtc with their own clock, which may be wrong.
        /// </summary>
        public long? GrantRemainingMs { get; set; }
    }

    public sealed class BTChatTabUpdateMessage
    {
        public string TabName { get; set; }
        public string Label { get; set; }
        public string JsxSource { get; set; }
    }

    public sealed class CommandCenterMessage
    {
        public string Message { get; set; }
        public string Raw { get; set; }
        public string ChatType { get; set; }
        public string ChatLocation { get; set; }
        public string Severity { get; set; }
        public System.DateTimeOffset Timestamp { get; set; }
    }

    public sealed class MapObjectsUpdateMessage
    {
        public List<MapObjectMessageMarker> markers { get; set; }

        public static MapObjectsUpdateMessage From(IReadOnlyCollection<BTUIMapMarker> mapMarkers)
        {
            List<MapObjectMessageMarker> markers = new List<MapObjectMessageMarker>(mapMarkers?.Count ?? 0);
            if (mapMarkers != null)
            {
                foreach (BTUIMapMarker marker in mapMarkers)
                {
                    if (marker != null)
                    {
                        markers.Add(MapObjectMessageMarker.From(marker));
                    }
                }
            }

            return new MapObjectsUpdateMessage
            {
                markers = markers
            };
        }
    }

    public sealed class MapObjectMessageMarker
    {
        private static readonly ConcurrentDictionary<Type, PropertyInfo[]> MetadataPropertyCache = new ConcurrentDictionary<Type, PropertyInfo[]>();
        private const int MaxMetadataDepth = 8;

        public string id { get; set; }
        public string name { get; set; }
        public string type { get; set; }
        public int x { get; set; }
        public int y { get; set; }
        public int z { get; set; }
        public int heading { get; set; }
        public int? zoneId { get; set; }
        public string objectId { get; set; }
        public Dictionary<string, object> metadata { get; set; }
        public int questId { get; set; }
        public int questStepId { get; set; }

        public static MapObjectMessageMarker From(BTUIMapMarker marker)
        {
            return new MapObjectMessageMarker
            {
                id = marker.id,
                name = marker.name,
                type = marker.type,
                x = marker.x,
                y = marker.y,
                z = marker.z,
                heading = marker.heading,
                zoneId = marker.zoneId.HasValue ? (int?)marker.zoneId.Value : null,
                objectId = marker.objectId,
                metadata = NormalizeMetadata(marker.metadata),
                questId = marker.questId,
                questStepId = marker.questStepId
            };
        }

        private static Dictionary<string, object> NormalizeMetadata(object value)
        {
            object normalized = NormalizeMetadataValue(value, 0);
            if (normalized == null)
            {
                return null;
            }

            if (normalized is Dictionary<string, object> metadata)
            {
                return metadata;
            }

            return new Dictionary<string, object>
            {
                ["value"] = normalized
            };
        }

        private static object NormalizeMetadataValue(object value, int depth)
        {
            if (value == null)
            {
                return null;
            }

            if (depth > MaxMetadataDepth)
            {
                return value.ToString();
            }

            Type valueType = value.GetType();
            Type underlyingType = Nullable.GetUnderlyingType(valueType) ?? valueType;

            if (underlyingType.IsEnum)
            {
                return Convert.ToInt32(value, CultureInfo.InvariantCulture);
            }

            switch (Type.GetTypeCode(underlyingType))
            {
                case TypeCode.Boolean:
                case TypeCode.String:
                    return value;
                case TypeCode.Char:
                    return value.ToString();
                case TypeCode.Byte:
                case TypeCode.SByte:
                case TypeCode.Int16:
                case TypeCode.UInt16:
                case TypeCode.Int32:
                    return Convert.ToInt32(value, CultureInfo.InvariantCulture);
                case TypeCode.UInt32:
                case TypeCode.Int64:
                case TypeCode.UInt64:
                    return Convert.ToInt64(value, CultureInfo.InvariantCulture);
                case TypeCode.Single:
                case TypeCode.Double:
                case TypeCode.Decimal:
                    return Convert.ToDouble(value, CultureInfo.InvariantCulture);
                case TypeCode.DateTime:
                    return ((DateTime)value).ToString("O", CultureInfo.InvariantCulture);
            }

            if (value is DateTimeOffset dateTimeOffset)
            {
                return dateTimeOffset.ToString("O", CultureInfo.InvariantCulture);
            }

            if (value is IDictionary dictionary)
            {
                Dictionary<string, object> normalizedDictionary = new Dictionary<string, object>(dictionary.Count);
                foreach (DictionaryEntry entry in dictionary)
                {
                    if (entry.Key == null)
                    {
                        continue;
                    }

                    normalizedDictionary[entry.Key.ToString()] = NormalizeMetadataValue(entry.Value, depth + 1);
                }

                return normalizedDictionary;
            }

            if (value is IEnumerable enumerable && value is not string)
            {
                List<object> normalizedList = new List<object>();
                foreach (object item in enumerable)
                {
                    normalizedList.Add(NormalizeMetadataValue(item, depth + 1));
                }

                return normalizedList;
            }

            PropertyInfo[] properties = MetadataPropertyCache.GetOrAdd(valueType, type =>
                type.GetProperties(BindingFlags.Instance | BindingFlags.Public)
                    .Where(property => property.GetIndexParameters().Length == 0)
                    .ToArray());

            Dictionary<string, object> normalizedObject = new Dictionary<string, object>(properties.Length);
            foreach (PropertyInfo property in properties)
            {
                normalizedObject[property.Name] = NormalizeMetadataValue(property.GetValue(value), depth + 1);
            }

            return normalizedObject;
        }
    }
}
