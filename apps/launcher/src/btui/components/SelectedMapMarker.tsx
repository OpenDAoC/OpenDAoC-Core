import { EntityInfluence } from "../api/player";
import { MapMarker } from "../../models/Quest";
import { MapMarkerType } from "./MapMarker";
import { getDungeonMarkerImage } from "../map/markerArt";

/*
interface ReputationTier {
    name: string;
    tier: number;
    minInfluence: number;
    requiresLoyalty: boolean;
    colorClass: string;
}8*/
/*
const REPUTATION_TIERS: ReputationTier[] = [
    { name: "LordProtector", tier: 5, minInfluence: 250, requiresLoyalty: true, colorClass: "text-purple-300" },
    { name: "Noble", tier: 4, minInfluence: 200, requiresLoyalty: true, colorClass: "text-purple-400" },
    { name: "Patron", tier: 3, minInfluence: 150, requiresLoyalty: false, colorClass: "text-blue-400" },
    { name: "Steward", tier: 2, minInfluence: 100, requiresLoyalty: false, colorClass: "text-green-400" },
    { name: "Adventurer", tier: 1, minInfluence: 50, requiresLoyalty: false, colorClass: "text-yellow-400" },
    { name: "Stranger", tier: 0, minInfluence: 0, requiresLoyalty: false, colorClass: "text-gray-300" },
    { name: "Outlaw", tier: -1, minInfluence: -Infinity, requiresLoyalty: false, colorClass: "text-red-400" },
];*/

interface Props {
  mapMarker?: MapMarker;
  playerInfo?: {
    guildId?: string;
    guildName?: string;
    inKeepArea?: boolean;
  };
  getInfluence?: (name: string) => EntityInfluence | undefined;
  zoneName?: string;
  regionName?: string;
  onTeleportToGuildKeep?: () => void | Promise<void>;
  isTeleportingToGuildKeep?: boolean;
  onClearLocation?: (marker: MapMarker) => void;
}

const realmInfo = (realm?: number | string) => {
  const value = Number(realm);
  switch (value) {
    case 1:
      return {
        name: "Albion",
        text: "text-red-200",
        border: "border-red-700",
        bg: "bg-red-950/50",
        bar: "bg-red-500",
      };
    case 2:
      return {
        name: "Midgard",
        text: "text-sky-200",
        border: "border-sky-700",
        bg: "bg-sky-950/50",
        bar: "bg-sky-500",
      };
    case 3:
      return {
        name: "Hibernia",
        text: "text-emerald-200",
        border: "border-emerald-700",
        bg: "bg-emerald-950/50",
        bar: "bg-emerald-500",
      };
    default:
      return {
        name: "Unclaimed",
        text: "text-neutral-200",
        border: "border-neutral-700",
        bg: "bg-neutral-900",
        bar: "bg-neutral-500",
      };
  }
};

const formatDate = (value?: string) => {
  if (!value) return "Unknown";
  const date = new Date(value);
  if (Number.isNaN(date.getTime())) return "Unknown";
  return date.toLocaleString();
};

const getKeepImage = (realm?: number | string) => {
  switch (Number(realm)) {
    case 1:
      return "/client/maps/objects/keep_alb.webp";
    case 2:
      return "/client/maps/objects/keep_mid.webp";
    case 3:
      return "/client/maps/objects/keep_hib.webp";
    default:
      return "/client/maps/objects/keep_none.webp";
  }
};

const getRelicTempleImage = (realm?: number | string) =>
  Number(realm) === 1
    ? "/client/maps/objects/albion_relic_temple.webp"
    : Number(realm) === 2
      ? "/client/maps/objects/midgard_relic_temple.webp"
      : Number(realm) === 3
        ? "/client/maps/objects/hibernia_relic_temple.webp"
        : getKeepImage(realm);

const getCampImage = (type: MapMarkerType) =>
  type === MapMarkerType.SupplyCamp
    ? "/client/maps/objects/supply_camp.webp"
    : "/client/maps/objects/scout_camp.webp";

const formatLotCost = (value?: number | string) => {
  const amount = Number(value);
  if (!Number.isFinite(amount) || amount <= 0) {
    return "Unknown";
  }

  const mithril = Math.floor(amount / 10000000000);
  const platinum = Math.floor((amount % 10000000000) / 10000000);
  const gold = Math.floor((amount % 10000000) / 10000);
  const silver = Math.floor((amount % 10000) / 100);
  const copper = Math.floor(amount % 100);

  const parts = [
    mithril > 0 ? `${mithril}m` : "",
    platinum > 0 ? `${platinum}p` : "",
    gold > 0 ? `${gold}g` : "",
    silver > 0 ? `${silver}s` : "",
    copper > 0 ? `${copper}c` : "",
  ].filter(Boolean);

  return parts.length > 0 ? parts.join(" ") : "0c";
};

export default function SelectedMapMarker({
  mapMarker,
  playerInfo,
  getInfluence,
  zoneName,
  regionName,
  onTeleportToGuildKeep,
  isTeleportingToGuildKeep = false,
  onClearLocation,
}: Props) {
  if (!mapMarker) {
    return null;
  }
  switch (mapMarker.type) {
    case MapMarkerType.Keep:
      const owner = realmInfo(mapMarker.metadata?.realm);
      const original = realmInfo(mapMarker.metadata?.originalRealm);
      const level = Number(mapMarker.metadata?.level ?? 0);
      const relics = Array.isArray(mapMarker.metadata?.relics)
        ? mapMarker.metadata.relics
        : [];
      const canTeleportToThisKeep =
        !!playerInfo?.inKeepArea &&
        !!playerInfo?.guildId &&
        playerInfo.guildId === mapMarker.metadata?.guildId &&
        !mapMarker.metadata?.inCombat;
      return (
        <div className="border border-black bg-neutral-950">
          <div className="border-b border-neutral-800 bg-black p-3">
            <div className="flex items-center gap-3">
              <img
                src={getKeepImage(mapMarker.metadata?.realm)}
                alt=""
                className="h-[56px] w-[64px] object-contain"
                style={{
                  filter:
                    "drop-shadow(0 0 2px rgba(255,255,255,0.45)) drop-shadow(0 2px 2px rgba(0,0,0,0.9))",
                }}
              />
              <div className="min-w-0 flex-1">
                <div className={`ysabeauBold truncate text-xl ${owner.text}`}>
                  {mapMarker.name}
                </div>
                <div className="text-xs uppercase text-neutral-500">
                  {mapMarker.metadata?.isRelic
                    ? "Relic keep"
                    : mapMarker.metadata?.isPortalKeep
                      ? "Portal keep"
                      : "Frontier keep"}
                </div>
              </div>
            </div>
          </div>

          <div className="p-3 text-sm">
            <div className="divide-y divide-neutral-800 border border-neutral-800 bg-black/55">
              <div className="flex items-center justify-between px-3 py-2">
                <span className="text-neutral-500">Owner</span>
                <span className={`ysabeauBold ${owner.text}`}>
                  {owner.name}
                </span>
              </div>
              <div className="flex items-center justify-between px-3 py-2">
                <span className="text-neutral-500">Home Realm</span>
                <span className={original.text}>{original.name}</span>
              </div>
              <div className="flex items-center justify-between px-3 py-2">
                <span className="text-neutral-500">Level</span>
                <span className="text-yellow-100">{level || "Unknown"}</span>
              </div>
              <div className="flex items-center justify-between gap-3 px-3 py-2">
                <span className="text-neutral-500">Claimed By</span>
                <span className="truncate text-neutral-100">
                  {mapMarker.metadata?.guildName || "No guild"}
                </span>
              </div>
              {mapMarker.metadata?.isPlayerGuildKeep && (
                <div className="flex items-center justify-between gap-3 px-3 py-2">
                  <span className="text-neutral-500">Guild Keep</span>
                  <span className="ysabeauBold text-amber-200">Yours</span>
                </div>
              )}
              <div className="flex items-center justify-between px-3 py-2">
                <span className="text-neutral-500">State</span>
                <span
                  className={
                    mapMarker.metadata?.inCombat
                      ? "ysabeauBold text-red-300"
                      : "text-neutral-100"
                  }
                >
                  {mapMarker.metadata?.inCombat ? "Under attack" : "Secure"}
                </span>
              </div>
              <div className="flex items-center justify-between gap-3 px-3 py-2">
                <span className="text-neutral-500">Last Capture</span>
                <span className="truncate text-neutral-200">
                  {formatDate(mapMarker.metadata?.capturedTime)}
                </span>
              </div>
            </div>

            {canTeleportToThisKeep && (
              <button
                onClick={() => void onTeleportToGuildKeep?.()}
                disabled={isTeleportingToGuildKeep}
                className="mt-3 flex h-[38px] w-full items-center justify-center border border-amber-700 bg-amber-950/70 px-3 text-sm text-amber-100 transition hover:bg-amber-900/80 disabled:cursor-wait disabled:opacity-60"
              >
                {isTeleportingToGuildKeep
                  ? "Teleporting..."
                  : "Teleport to Guild Keep"}
              </button>
            )}

            {mapMarker.metadata?.isRelic && (
              <div className="mt-3 border border-yellow-900/80 bg-black/60 p-2">
                <div className="mb-2 flex items-center justify-between">
                  <div className="ysabeauBold text-yellow-100">Relics</div>
                  <div className="text-xs text-yellow-300">{relics.length}</div>
                </div>
                {relics.length === 0 ? (
                  <div className="text-sm text-neutral-300">
                    No mounted relics reported for this keep.
                  </div>
                ) : (
                  <div className="flex flex-col gap-2">
                    {relics.map((relic: any) => {
                      const relicOwner = realmInfo(relic.ownerRealm);
                      const padRealm = realmInfo(relic.padRealm);
                      return (
                        <div
                          key={relic.id || relic.name}
                          className="border border-neutral-800 bg-neutral-950 p-2"
                        >
                          <div className="flex items-start justify-between gap-2">
                            <div>
                              <div className={`ysabeauBold ${relicOwner.text}`}>
                                {relic.name}
                              </div>
                              <div className="text-xs text-neutral-400">
                                {relic.type} relic
                              </div>
                            </div>
                            <div className="text-right text-xs">
                              <div className={relicOwner.text}>
                                {relicOwner.name}
                              </div>
                              <div className="text-neutral-500">owner</div>
                            </div>
                          </div>
                          <div className="mt-2 grid grid-cols-2 gap-2 text-xs text-neutral-300">
                            <div>
                              Pad:{" "}
                              <span className={padRealm.text}>
                                {relic.padName || padRealm.name}
                              </span>
                            </div>
                            <div>
                              Status:{" "}
                              <span className="text-neutral-100">
                                {relic.carrierName
                                  ? `Carried by ${relic.carrierName}`
                                  : relic.isMounted
                                    ? "Mounted"
                                    : "Loose"}
                              </span>
                            </div>
                          </div>
                        </div>
                      );
                    })}
                  </div>
                )}
              </div>
            )}
          </div>
        </div>
      );
    case MapMarkerType.RelicTemple: {
      const realm = realmInfo(mapMarker.metadata?.realm);
      return (
        <div className="border border-yellow-900/70 bg-neutral-950 p-3 text-sm text-neutral-200">
          <div className="mb-3 flex items-center gap-3 border-b border-yellow-900/50 pb-2">
            <img
              src={getRelicTempleImage(mapMarker.metadata?.realm)}
              alt=""
              className="h-[56px] w-[64px] object-contain"
              draggable={false}
              style={{
                filter:
                  "drop-shadow(0 0 2px rgba(255,255,255,0.45)) drop-shadow(0 0 8px rgba(250,204,21,0.45)) drop-shadow(0 2px 2px rgba(0,0,0,0.9))",
              }}
            />
            <div className="min-w-0">
              <div className={`ysabeauBold truncate text-base ${realm.text}`}>
                {mapMarker.name}
              </div>
              <div className="text-xs uppercase text-yellow-200/80">
                Relic temple
              </div>
            </div>
          </div>

          <div className="divide-y divide-neutral-800 border border-neutral-800 bg-black/55">
            <div className="flex items-center justify-between px-3 py-2">
              <span className="text-neutral-500">Realm</span>
              <span className={`ysabeauBold ${realm.text}`}>{realm.name}</span>
            </div>
            <div className="flex items-center justify-between gap-3 px-3 py-2">
              <span className="text-neutral-500">Region</span>
              <span className="truncate text-right text-neutral-100">
                {regionName ?? mapMarker.metadata?.regionId ?? "-"}
              </span>
            </div>
            <div className="flex items-center justify-between gap-3 px-3 py-2">
              <span className="text-neutral-500">Zone</span>
              <span className="truncate text-right text-neutral-100">
                {zoneName ?? mapMarker.zoneId ?? "Unknown"}
              </span>
            </div>
          </div>

          <div className="mt-3 grid grid-cols-3 gap-2 text-xs">
            <div className="border border-neutral-800 bg-black/45 p-2">
              <div className="text-neutral-500">X</div>
              <div className="text-neutral-100">{Math.round(mapMarker.x)}</div>
            </div>
            <div className="border border-neutral-800 bg-black/45 p-2">
              <div className="text-neutral-500">Y</div>
              <div className="text-neutral-100">{Math.round(mapMarker.y)}</div>
            </div>
            <div className="border border-neutral-800 bg-black/45 p-2">
              <div className="text-neutral-500">Z</div>
              <div className="text-neutral-100">
                {Number.isFinite(Number(mapMarker.z))
                  ? Math.round(Number(mapMarker.z))
                  : 0}
              </div>
            </div>
          </div>
        </div>
      );
    }
    case MapMarkerType.ClassTrainer:
      return (
        <div className="bg-neutral-900 border border-black border-opacity-50 rounded-md p-3">
          <div className="ysabeauBold text-sky-200">{mapMarker.name}</div>
          <div className="text-sm text-neutral-200">
            {mapMarker.metadata?.className
              ? `${mapMarker.metadata.className} trainer`
              : "Your class trainer"}
          </div>
          {mapMarker.metadata?.guildName && (
            <div className="text-xs text-neutral-400">
              {mapMarker.metadata.guildName}
            </div>
          )}
        </div>
      );
    case MapMarkerType.PoisonMerchant:
    case MapMarkerType.PotionMerchant:
    case MapMarkerType.ArrowMerchant:
    case MapMarkerType.VaultMerchant:
    case MapMarkerType.ArmorMerchant:
    case MapMarkerType.WeaponMerchant:
    case MapMarkerType.DyeMerchant:
    case MapMarkerType.Healer:
    case MapMarkerType.BindStone:
    case MapMarkerType.SupplyCamp:
    case MapMarkerType.ScoutCamp:
    case MapMarkerType.Recharger:
      return (
        <div className="bg-neutral-900 border border-black border-opacity-50 rounded-md p-3">
          {(mapMarker.type === MapMarkerType.SupplyCamp ||
            mapMarker.type === MapMarkerType.ScoutCamp) && (
            <div className="mb-3 flex items-center gap-3 border-b border-neutral-800 pb-2">
              <img
                src={getCampImage(mapMarker.type)}
                alt=""
                className="h-[48px] w-[48px] object-contain"
                draggable={false}
              />
              <div className="min-w-0">
                <div className="ysabeauBold truncate text-base text-yellow-200">
                  {mapMarker.name}
                </div>
                <div
                  className={`text-xs uppercase ${realmInfo(mapMarker.metadata?.realm).text}`}
                >
                  {realmInfo(mapMarker.metadata?.realm).name}
                </div>
              </div>
            </div>
          )}
          {mapMarker.type !== MapMarkerType.SupplyCamp &&
            mapMarker.type !== MapMarkerType.ScoutCamp && (
              <div className="ysabeauBold text-yellow-200">
                {mapMarker.name}
              </div>
            )}
          <div className="text-sm text-neutral-200">
            {mapMarker.metadata?.serviceType || "Merchant"}
          </div>
          {mapMarker.type === MapMarkerType.SupplyCamp && (
            <div className="mt-2 text-xs text-neutral-400">
              Supplies: {mapMarker.metadata?.currentSupplies ?? 0}/
              {mapMarker.metadata?.supplyCapacity ?? 0}
            </div>
          )}
          {mapMarker.type === MapMarkerType.ScoutCamp && (
            <div className="mt-2 text-xs text-neutral-400">
              Detection refresh radius:{" "}
              {mapMarker.metadata?.refreshRadius ?? "-"}
            </div>
          )}
          {mapMarker.metadata?.itemCount > 0 && (
            <div className="text-xs text-neutral-400">
              {mapMarker.metadata.itemCount} matching wares
            </div>
          )}
          {mapMarker.metadata?.guildName && (
            <div className="text-xs text-neutral-400">
              {mapMarker.metadata.guildName}
            </div>
          )}
        </div>
      );
    case MapMarkerType.SharedLocation:
    case MapMarkerType.Gravestone:
      return (
        <div className="border border-indigo-900/70 bg-neutral-950 p-3 text-sm text-neutral-200">
          <div className="mb-3 flex items-center gap-3 border-b border-indigo-900/50 pb-2">
            {mapMarker.type === MapMarkerType.Gravestone && (
              <img
                src="/client/maps/objects/gravestone_marker.webp"
                alt=""
                className="h-[40px] w-[40px] object-contain"
                draggable={false}
              />
            )}
            <div className="min-w-0">
              <div className="ysabeauBold truncate text-base text-lime-200">
                {mapMarker.name || "Shared Location"}
              </div>
              <div className="text-xs uppercase text-neutral-500">
                {mapMarker.type === MapMarkerType.Gravestone
                  ? "Death location"
                  : mapMarker.metadata?.tomeZoneId != null
                    ? "Tome reward NPC"
                    : "Shared chat location"}
              </div>
            </div>
          </div>
          {mapMarker.type === MapMarkerType.SharedLocation &&
            onClearLocation && (
              <button
                type="button"
                onClick={() => onClearLocation(mapMarker)}
                className="mb-3 w-full border border-neutral-700 bg-neutral-900 px-3 py-2 text-neutral-200 hover:border-neutral-500 hover:bg-neutral-800"
              >
                Clear location
              </button>
            )}
          <div className="grid grid-cols-2 gap-2 text-xs">
            <div className="border border-neutral-800 bg-black/45 p-2">
              <div className="text-neutral-500">Zone</div>
              <div className="truncate text-neutral-100">
                {zoneName ?? mapMarker.zoneId ?? "Unknown"}
              </div>
            </div>
            <div className="border border-neutral-800 bg-black/45 p-2">
              <div className="text-neutral-500">X</div>
              <div className="text-neutral-100">{Math.round(mapMarker.x)}</div>
            </div>
            <div className="border border-neutral-800 bg-black/45 p-2">
              <div className="text-neutral-500">Y</div>
              <div className="text-neutral-100">{Math.round(mapMarker.y)}</div>
            </div>
            <div className="border border-neutral-800 bg-black/45 p-2">
              <div className="text-neutral-500">Z</div>
              <div className="text-neutral-100">
                {Number.isFinite(Number(mapMarker.z))
                  ? Math.round(Number(mapMarker.z))
                  : 0}
              </div>
            </div>
          </div>
        </div>
      );
    case MapMarkerType.EmptyLot:
      return (
        <div className="border border-amber-900/70 bg-neutral-950 p-3 text-sm text-neutral-200">
          <div className="mb-3 flex items-center gap-3 border-b border-amber-900/50 pb-2">
            <img
              src="/client/maps/objects/empty_lot_marker.webp"
              alt=""
              className="h-[56px] w-[56px] object-contain"
              draggable={false}
            />
            <div className="min-w-0">
              <div className="ysabeauBold truncate text-base text-amber-100">
                Lot {mapMarker.metadata?.houseNumber ?? mapMarker.objectId}
              </div>
              <div className="text-xs uppercase text-neutral-500">
                Empty housing lot
              </div>
            </div>
          </div>

          <div className="divide-y divide-neutral-800 border border-neutral-800 bg-black/55">
            <div className="flex items-center justify-between px-3 py-2">
              <span className="text-neutral-500">Cost</span>
              <span className="ysabeauBold text-amber-100">
                {formatLotCost(mapMarker.metadata?.price)}
              </span>
            </div>
            <div className="flex items-center justify-between px-3 py-2">
              <span className="text-neutral-500">Lot Number</span>
              <span className="text-neutral-100">
                {mapMarker.metadata?.houseNumber ?? mapMarker.objectId ?? "-"}
              </span>
            </div>
            <div className="flex items-center justify-between px-3 py-2">
              <span className="text-neutral-500">Region</span>
              <span className="text-neutral-100">
                {regionName ?? mapMarker.metadata?.regionId ?? "-"}
              </span>
            </div>
            <div className="flex items-center justify-between px-3 py-2">
              <span className="text-neutral-500">Zone</span>
              <span className="truncate pl-3 text-right text-neutral-100">
                {zoneName ?? mapMarker.zoneId ?? "Unknown"}
              </span>
            </div>
          </div>

          <div className="mt-3 grid grid-cols-3 gap-2 text-xs">
            <div className="border border-neutral-800 bg-black/45 p-2">
              <div className="text-neutral-500">X</div>
              <div className="text-neutral-100">{Math.round(mapMarker.x)}</div>
            </div>
            <div className="border border-neutral-800 bg-black/45 p-2">
              <div className="text-neutral-500">Y</div>
              <div className="text-neutral-100">{Math.round(mapMarker.y)}</div>
            </div>
            <div className="border border-neutral-800 bg-black/45 p-2">
              <div className="text-neutral-500">Z</div>
              <div className="text-neutral-100">
                {Number.isFinite(Number(mapMarker.z))
                  ? Math.round(Number(mapMarker.z))
                  : 0}
              </div>
            </div>
          </div>
        </div>
      );
    case MapMarkerType.Dungeon:
      return (
        <div className="border border-neutral-800 bg-neutral-950 p-3 text-sm text-neutral-200">
          <div className="mb-3 flex items-center gap-3 border-b border-neutral-800 pb-2">
            <img
              src={getDungeonMarkerImage(mapMarker)}
              alt=""
              className="h-[56px] w-[64px] object-contain"
              draggable={false}
            />
            <div className="min-w-0">
              <div className="ysabeauBold truncate text-base text-neutral-100">
                {mapMarker.name}
              </div>
              <div className="text-xs uppercase text-neutral-500">Dungeon</div>
            </div>
          </div>
          <div className="border border-neutral-800 bg-black/55 p-3 leading-relaxed text-neutral-200">
            {mapMarker.metadata?.info || "No information available."}
          </div>
        </div>
      );
    case MapMarkerType.Town:
      const influenceData = getInfluence?.(mapMarker.name) || null;
      const reputation = influenceData?.value || 0;
      const tier = influenceData?.tier || "Stranger";
      //  const tierValue = influenceData?.tierValue || 0;

      // Calculate progress within current tier (each tier is 50 points)
      let tierProgress = 0;
      if (reputation >= 0) {
        // Calculate which 50-point range we're in and progress within that range
        const tierRemainder = reputation % 50;
        tierProgress = Math.min(100, Math.floor((tierRemainder / 50) * 100));
      }

      // Determine reputation level color based on tier
      let levelColor = "text-gray-400";
      switch (tier.toLowerCase()) {
        case "lordprotector":
          levelColor = "text-purple-300";
          break;
        case "noble":
          levelColor = "text-purple-400";
          break;
        case "patron":
          levelColor = "text-blue-400";
          break;
        case "steward":
          levelColor = "text-green-400";
          break;
        case "adventurer":
          levelColor = "text-yellow-400";
          break;
        case "stranger":
          levelColor = "text-gray-300";
          break;
        case "outlaw":
          levelColor = "text-red-400";
          break;
        default:
          levelColor = "text-gray-400";
      }

      return (
        <div className="bg-neutral-900 border border-black border-opacity-50 rounded-md p-3">
          {/*}
          <div className="flex items-center gap-3 mb-3">
            <div className="w-8 h-8 flex items-center justify-center bg-black border border-neutral-700 rounded-sm">
              <svg
                className="w-5 h-5 text-yellow-300"
                fill="currentColor"
                viewBox="0 0 20 20"
              >
                <path
                  fillRule="evenodd"
                  d="M2.166 4.999A11.954 11.954 0 0010 1.944 11.954 11.954 0 0017.834 5c.11.65.166 1.32.166 2.001 0 5.225-3.34 9.67-8 11.317C5.34 16.67 2 12.225 2 7c0-.682.057-1.35.166-2.001zm11.541 3.708a1 1 0 00-1.414-1.414L9 10.586 7.707 9.293a1 1 0 00-1.414 1.414l2 2a1 1 0 001.414 0l4-4z"
                  clipRule="evenodd"
                />
              </svg>
            </div>
            <div className="flex-1">
              <div className="text-gray-300 text-sm ysabeau uppercase">
                Reputation
              </div>
              <div className={`text-sm ysabeauBold ${levelColor}`}>{tier}</div>
            </div>
            <div className="text-yellow-300 text-xl ysabeauBold">
              {reputation}
            </div>
          </div>

          <div className="relative">
            <div className="w-full bg-black border border-neutral-800 rounded-sm h-3 overflow-hidden">
              <div
                className="h-full bg-gradient-to-r from-yellow-600 to-yellow-300 transition-all duration-500 ease-out"
                style={{ width: `${tierProgress}%` }}
              />
            </div>
            <div className="absolute inset-0 bg-gradient-to-r from-transparent via-yellow-300/20 to-transparent rounded-sm opacity-50"></div>
          </div>
          */}
        </div>
      );

    case MapMarkerType.EchoCamp:
      return (
        <div className="">
          <img
            src={`/client/maps/objects/lostsouls.webp`}
            alt="Port Camp"
            style={{
              width: "100%",
              height: "auto",
              display: "block",
            }}
          />
          <div>
            Echo Camps awaken where ancient battles once raged. Spectral
            warriors rise, trapped in endless conflict. Clear every echo and
            leave none standing, and the restless spirits fall silent. In their
            final whisper, they grant you an Echoed Blessing, a surge of power
            forged from forgotten war and hard won victory.
          </div>
        </div>
      );
  }

  return (
    <div className="border border-neutral-800 bg-neutral-950 p-3 text-sm text-neutral-300">
      <div className="ysabeauBold truncate text-yellow-100">
        {mapMarker.name || "Map Marker"}
      </div>
      <div className="mt-1 text-xs text-neutral-500">
        No detailed view is available for this marker type yet.
      </div>
    </div>
  );
}
