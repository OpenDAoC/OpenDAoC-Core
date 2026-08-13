import { useMemo, useState } from "react";
import { useQuery } from "@tanstack/react-query";
import { AuthStatus } from "../../hooks/usePlayerInfo";
import { httpGet } from "../../http/http";
import { getRealmName } from "../../util";
import { PlayerInfo } from "../api/player";
import BTMap from "../map/BTMap";
import { BTTooltip } from "../design-system";

interface Props {
  playerInfo?: PlayerInfo;
  authStatus: AuthStatus;
}

interface BGInfo {
  Name: string;
  CurrentRealm: string;
  UnderSiege: number;
}

interface RelicInfo {
  Name?: string;
  Type?: string;
  OriginalRealm?: string;
  CurrentRealm?: string;
  name?: string;
  type?: string;
  originalRealm?: string;
  currentRealm?: string;
}

interface RealmActivityInfo {
  Id?: string | number;
  Type?: string;
  EventType?: string;
  Action?: string;
  Message?: string;
  KeepName?: string;
  Name?: string;
  Zone?: string;
  Realm?: string;
  CurrentRealm?: string;
  NewRealm?: string;
  PreviousRealm?: string;
  OldRealm?: string;
  CapturedAt?: string;
  CreatedAt?: string;
  Timestamp?: string;
  Time?: string;
}

interface RealmWarSnapshot {
  dfOwner: string;
  bgStatus: BGInfo[];
  relics: RelicInfo[];
  activity: RealmActivityInfo[];
}

const previewSnapshot: RealmWarSnapshot = {
  dfOwner: "Albion",
  bgStatus: [
    { Name: "Thidranki Central Keep", CurrentRealm: "Albion", UnderSiege: 1 },
    { Name: "Braemar Keep", CurrentRealm: "Midgard", UnderSiege: 0 },
    { Name: "Wilton Keep", CurrentRealm: "Hibernia", UnderSiege: 0 },
    { Name: "Molvik Keep", CurrentRealm: "Albion", UnderSiege: 0 },
  ],
  relics: [
    {
      Name: "Scabbard of Excalibur",
      Type: "Strength",
      OriginalRealm: "Albion",
      CurrentRealm: "Albion",
    },
    {
      Name: "Horn of Valhalla",
      Type: "Power",
      OriginalRealm: "Midgard",
      CurrentRealm: "Albion",
    },
    {
      Name: "Cauldron of Dagda",
      Type: "Power",
      OriginalRealm: "Hibernia",
      CurrentRealm: "Hibernia",
    },
  ],
  activity: [
    {
      Realm: "Albion",
      PreviousRealm: "Midgard",
      KeepName: "Beno Keep",
      EventType: "Keep Capture",
      CapturedAt: new Date(Date.now() - 9 * 60 * 1000).toISOString(),
    },
    {
      Realm: "Midgard",
      PreviousRealm: "Hibernia",
      KeepName: "Blendrake Faste",
      EventType: "Keep Capture",
      CapturedAt: new Date(Date.now() - 27 * 60 * 1000).toISOString(),
    },
    {
      Realm: "Hibernia",
      PreviousRealm: "Albion",
      KeepName: "Dun Crimthainn",
      EventType: "Keep Capture",
      CapturedAt: new Date(Date.now() - 55 * 60 * 1000).toISOString(),
    },
  ],
};

const realms = ["Albion", "Midgard", "Hibernia"];

const normalizeArray = <T,>(value: unknown): T[] => {
  if (Array.isArray(value)) {
    return value as T[];
  }

  if (value && typeof value === "object") {
    const record = value as Record<string, unknown>;
    for (const key of [
      "items",
      "data",
      "players",
      "guilds",
      "relics",
      "keeps",
      "events",
      "activity",
      "captures",
    ]) {
      if (Array.isArray(record[key])) {
        return record[key] as T[];
      }
    }
  }

  return [];
};

const normalizeDFOwner = (value: unknown) => {
  if (typeof value === "string") {
    return value.replace(/^"|"$/g, "");
  }

  if (value && typeof value === "object") {
    const record = value as Record<string, unknown>;
    return String(record.owner || record.realm || record.dfOwner || "Unknown");
  }

  return "Unknown";
};

const fetchRealmActivity = async () => {
  const endpoints = ["realm/activity", "realm/events", "realm/keep-captures"];

  for (const endpoint of endpoints) {
    try {
      const data = await httpGet(endpoint);
      const items = normalizeArray<RealmActivityInfo>(data);
      if (items.length > 0) {
        return items;
      }
    } catch (_err) {
      // Older servers may not expose every realm-war feed route yet.
    }
  }

  return [];
};

const getRealmTone = (realm?: string) => {
  switch (realm) {
    case "Albion":
      return "border-red-300/35 bg-red-950/50 text-red-100";
    case "Midgard":
      return "border-sky-300/35 bg-sky-950/50 text-sky-100";
    case "Hibernia":
      return "border-emerald-300/35 bg-emerald-950/50 text-emerald-100";
    default:
      return "border-amber-200/25 bg-black/25 text-amber-100";
  }
};

const getRealmIconPath = (realm?: string) => {
  switch (realm) {
    case "Albion":
      return "/client/realm/albion.webp";
    case "Midgard":
      return "/client/realm/midgard.webp";
    case "Hibernia":
      return "/client/realm/hibernia.webp";
    default:
      return undefined;
  }
};

const getActivityRealm = (entry: RealmActivityInfo) =>
  entry.NewRealm || entry.CurrentRealm || entry.Realm || "Unknown";

const getActivityTitle = (entry: RealmActivityInfo) =>
  entry.Message ||
  `${entry.KeepName || entry.Name || entry.Zone || "Frontier objective"} ${
    entry.Action || entry.EventType || entry.Type || "changed hands"
  }`;

const getRelicName = (relic: RelicInfo) =>
  relic.Name || relic.name || "Unknown Relic";

const getRelicType = (relic: RelicInfo) =>
  relic.Type || relic.type || "Ancient";

const getRelicOriginalRealm = (relic: RelicInfo) =>
  relic.OriginalRealm || relic.originalRealm || "Unknown";

const getRelicCurrentRealm = (relic: RelicInfo) =>
  relic.CurrentRealm || relic.currentRealm || "Unknown";

const getActivityDetail = (entry: RealmActivityInfo) => {
  const realm = getActivityRealm(entry);
  const previousRealm = entry.PreviousRealm || entry.OldRealm;

  if (previousRealm && realm !== "Unknown") {
    return `${previousRealm} to ${realm}`;
  }

  return realm !== "Unknown" ? `Held by ${realm}` : "Realm status updated";
};

const getActivityTime = (entry: RealmActivityInfo) => {
  const raw =
    entry.CapturedAt || entry.CreatedAt || entry.Timestamp || entry.Time || "";
  const date = new Date(raw);

  if (!raw || Number.isNaN(date.getTime())) {
    return "recently";
  }

  const diffMinutes = Math.max(
    0,
    Math.floor((Date.now() - date.getTime()) / 60000),
  );

  if (diffMinutes < 1) {
    return "just now";
  }

  if (diffMinutes < 60) {
    return `${diffMinutes}m ago`;
  }

  const diffHours = Math.floor(diffMinutes / 60);
  if (diffHours < 24) {
    return `${diffHours}h ago`;
  }

  return date.toLocaleDateString();
};

function RealmBadge({ realm }: { realm?: string }) {
  const iconPath = getRealmIconPath(realm);

  return (
    <BTTooltip tooltip={realm || "Unknown realm"}>
      <span
        className={`realm-war-badge inline-flex h-[22px] min-w-[22px] items-center justify-center border px-2 text-[11px] ysabeauBold ${getRealmTone(
          realm,
        )}`}
      >
        {iconPath ? (
          <img
            src={iconPath}
            alt={realm || "Realm"}
            className="realm-war-badge-icon"
            draggable={false}
          />
        ) : (
          "?"
        )}
      </span>
    </BTTooltip>
  );
}

function SectionTitle({ title, detail }: { title: string; detail?: string }) {
  return (
    <div className="flex items-end justify-between gap-3">
      <div className="text-left">
        <div className="realm-war-section-title text-lg ysabeauBold text-white">
          {title}
        </div>
        {detail && <div className="lfg-mini-label mt-1">{detail}</div>}
      </div>
    </div>
  );
}

function RealmWarWindow({ playerInfo, authStatus }: Props) {
  const [realmFilter, setRealmFilter] = useState<"All" | string>("All");

  const warQuery = useQuery({
    queryKey: ["realm-war-command-board"],
    queryFn: async (): Promise<RealmWarSnapshot> => {
      const [dfOwner, bgStatus, relics, activity] = await Promise.all([
        httpGet("realm/df"),
        httpGet("realm/bg"),
        httpGet("relic"),
        fetchRealmActivity(),
      ]);

      return {
        dfOwner: normalizeDFOwner(dfOwner),
        bgStatus: normalizeArray<BGInfo>(bgStatus),
        relics: normalizeArray<RelicInfo>(relics),
        activity: normalizeArray<RealmActivityInfo>(activity),
      };
    },
    retry: false,
    refetchInterval: 30000,
    staleTime: 30000,
  });

  const snapshot = warQuery.data || previewSnapshot;
  const usingPreviewData = !warQuery.data;
  const playerRealm =
    playerInfo?.realm && getRealmName(playerInfo.realm) !== "Unknown"
      ? getRealmName(playerInfo.realm)
      : "Unbound";

  const filteredBGStatus = useMemo(
    () =>
      snapshot.bgStatus.filter(
        (keep) => realmFilter === "All" || keep.CurrentRealm === realmFilter,
      ),
    [realmFilter, snapshot.bgStatus],
  );

  const filteredRelics = useMemo(
    () =>
      snapshot.relics.filter(
        (relic) =>
          realmFilter === "All" || getRelicCurrentRealm(relic) === realmFilter,
      ),
    [realmFilter, snapshot.relics],
  );

  const relicControlCounts = useMemo(
    () =>
      realms.map((realm) => ({
        realm,
        count: snapshot.relics.filter(
          (relic) => getRelicCurrentRealm(relic) === realm,
        ).length,
      })),
    [snapshot.relics],
  );

  const activityFeed = useMemo(
    () =>
      (snapshot.activity.length > 0
        ? snapshot.activity
        : previewSnapshot.activity
      )
        .slice()
        .sort((a, b) => {
          const aTime = new Date(
            a.CapturedAt || a.CreatedAt || a.Timestamp || a.Time || 0,
          ).getTime();
          const bTime = new Date(
            b.CapturedAt || b.CreatedAt || b.Timestamp || b.Time || 0,
          ).getTime();

          return (
            (Number.isNaN(bTime) ? 0 : bTime) -
            (Number.isNaN(aTime) ? 0 : aTime)
          );
        })
        .slice(0, 10),
    [snapshot.activity],
  );

  return (
    <div className="realm-war-shell w-full h-full flex flex-col lfg-window-shell">
      <div className="realm-war-topbar px-5 pt-4 pb-3">
        <div className="lfg-reference-header">
          <div className="lfg-reference-title-row">
            <div className="text-left">
              <div className="realm-war-title text-xl ysabeauBold text-white">
                Realm War Command
              </div>
              <div className="realm-war-subtitle lfg-mini-label mt-1">
                Frontiers map, relics, Darkness Falls, and recent captures
              </div>
            </div>
          </div>
          <div className="flex items-center gap-2">
            {usingPreviewData && (
              <span className="lfg-reference-preview">Preview Data</span>
            )}
            <span className="lfg-chip">You: {playerRealm}</span>
            <button
              type="button"
              onClick={() => warQuery.refetch()}
              className="realm-war-button"
            >
              Refresh
            </button>
          </div>
        </div>
      </div>

      <div className="realm-war-grid flex-1 min-h-0 p-5 grid grid-cols-[220px_588px_minmax(0,1fr)] gap-4">
        <div className="realm-war-left-column min-h-0 space-y-4">
          <div className="realm-war-panel frameminimal2 p-4 text-left">
            <div className="lfg-mini-label">Darkness Falls</div>
            <div className="mt-2 flex items-center gap-3">
              <RealmBadge realm={snapshot.dfOwner} />
              <div>
                <div className="text-2xl ysabeauBold text-white">
                  {snapshot.dfOwner}
                </div>
                <div className="text-xs text-amber-100/65">controls access</div>
              </div>
            </div>
          </div>

          <div className="realm-war-panel frameminimal2 p-4 text-left">
            <SectionTitle title="War Filter" detail="Current owner" />
            <div className="mt-3 grid grid-cols-2 gap-2">
              {(["All", ...realms] as Array<"All" | string>).map((realm) => (
                <button
                  key={realm}
                  type="button"
                  onClick={() => setRealmFilter(realm)}
                  className={`realm-war-filter-button lfg-schedule-preset ${
                    realmFilter === realm ? "is-active" : ""
                  }`}
                >
                  {realm === "All" ? (
                    "All"
                  ) : (
                    <img
                      src={getRealmIconPath(realm)}
                      alt={realm}
                      className="realm-war-filter-icon"
                      draggable={false}
                    />
                  )}
                </button>
              ))}
            </div>
          </div>

          <div className="realm-war-panel frameminimal2 p-4 text-left">
            <SectionTitle title="Relic Control" detail="Held by realm" />
            <div className="mt-3 space-y-2">
              {relicControlCounts.map((entry) => (
                <div
                  key={entry.realm}
                  className="realm-war-row lfg-subpanel p-2 flex items-center justify-between"
                >
                  <div className="flex items-center gap-2">
                    <RealmBadge realm={entry.realm} />
                    <span className="text-sm text-white">{entry.realm}</span>
                  </div>
                  <span className="text-amber-100 ysabeauBold">
                    {entry.count}
                  </span>
                </div>
              ))}
            </div>
          </div>

          <button
            type="button"
            onClick={() => {
              window.location.href = "/btui/lfg";
            }}
            className="realm-war-button w-full"
          >
            Open LFG
          </button>
        </div>

        <div className="realm-war-panel realm-war-map-panel frameminimal2 min-h-0 flex flex-col overflow-hidden">
          <div className="realm-war-panel-header p-4">
            <SectionTitle
              title="Frontiers"
              detail="Live keeps and frontier zones"
            />
          </div>

          <div className="realm-war-map-frame h-[588px] w-[588px] overflow-hidden">
            <BTMap playerInfo={playerInfo} />
          </div>
        </div>

        <div className="realm-war-right-column min-h-0 flex flex-col gap-4">
          <div className="realm-war-panel frameminimal2 min-h-0 flex-[1.1] flex flex-col overflow-hidden">
            <div className="realm-war-panel-header p-4">
              <SectionTitle
                title="Activity Feed"
                detail="Latest realm events"
              />
            </div>
            <div className="flex-1 min-h-0 overflow-y-auto p-3 space-y-2">
              {activityFeed.map((entry, index) => (
                <div
                  key={`${entry.Id || entry.KeepName || entry.Name || index}`}
                  className="realm-war-feed-row lfg-subpanel p-3 text-left"
                >
                  <div className="flex items-start justify-between gap-2">
                    <div className="min-w-0">
                      <div className="font-bold text-white truncate">
                        {getActivityTitle(entry)}
                      </div>
                      <div className="text-xs text-amber-100/70 truncate">
                        {getActivityDetail(entry)}
                      </div>
                    </div>
                    <RealmBadge realm={getActivityRealm(entry)} />
                  </div>
                  <div className="mt-2 text-xs text-amber-100/65">
                    {getActivityTime(entry)}
                  </div>
                </div>
              ))}
            </div>
          </div>

          <div className="realm-war-panel frameminimal2 min-h-0 flex-1 flex flex-col overflow-hidden">
            <div className="realm-war-panel-header p-4">
              <SectionTitle
                title="Frontier Situation"
                detail="Battleground keeps and relic locations"
              />
            </div>
            <div className="flex-1 min-h-0 overflow-y-auto p-3 space-y-4">
              <div>
                <div className="lfg-mini-label mb-2 text-left">
                  Battlegrounds
                </div>
                <div className="space-y-2">
                  {filteredBGStatus.map((keep) => (
                    <div
                      key={keep.Name}
                      className="realm-war-feed-row lfg-subpanel p-3 text-left"
                    >
                      <div className="flex items-start justify-between gap-2">
                        <div className="min-w-0">
                          <div className="font-bold text-white truncate">
                            {keep.Name}
                          </div>
                          <div className="text-xs text-amber-100/70">
                            Held by {keep.CurrentRealm}
                          </div>
                        </div>
                        <RealmBadge realm={keep.CurrentRealm} />
                      </div>
                      <div
                        className={`mt-2 text-xs ${
                          keep.UnderSiege ? "text-red-300" : "text-emerald-300"
                        }`}
                      >
                        {keep.UnderSiege ? "Under siege" : "Quiet"}
                      </div>
                    </div>
                  ))}
                </div>
                {filteredBGStatus.length === 0 && (
                  <div className="lfg-empty-state">
                    No battleground keeps found.
                  </div>
                )}
              </div>

              <div>
                <div className="lfg-mini-label mb-2 text-left">Relics</div>
                <div className="space-y-2">
                  {filteredRelics.map((relic) => (
                    <div
                      key={`${getRelicName(relic)}-${getRelicType(relic)}`}
                      className="realm-war-relic-row lfg-subpanel lfg-reference-row p-3"
                    >
                      <div className="lfg-reference-crest">
                        <div className="lfg-reference-crest-mark">
                          {getRelicType(relic).charAt(0)}
                        </div>
                      </div>
                      <div className="min-w-0 flex-1 text-left">
                        <div className="font-bold text-white truncate">
                          {getRelicName(relic)}
                        </div>
                        <div className="text-xs text-amber-100/70">
                          {getRelicType(relic)} relic from{" "}
                          {getRelicOriginalRealm(relic)}
                        </div>
                      </div>
                      <div className="flex items-center gap-2 shrink-0">
                        <span className="text-xs text-amber-100/65">Held</span>
                        <RealmBadge realm={getRelicCurrentRealm(relic)} />
                      </div>
                    </div>
                  ))}
                </div>
                {filteredRelics.length === 0 && (
                  <div className="lfg-empty-state">
                    No relics match the filter.
                  </div>
                )}
              </div>
            </div>
          </div>

          <div className="text-xs text-amber-100/65 text-left min-h-[18px]">
            {authStatus === AuthStatus.Valid
              ? warQuery.isFetching
                ? "Updating command board..."
                : "Command board ready."
              : "Log in to view live character context."}
          </div>
        </div>
      </div>
    </div>
  );
}

export default RealmWarWindow;
