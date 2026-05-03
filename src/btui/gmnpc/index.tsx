import { useEffect, useMemo, useState } from "react";
import "./../shared.css";
import BTInput from "../components/BTInput";
import BTUIWindow from "../components/BTUIWindow";
import DAoCButton from "../components/DAoCButton";
import { AuthStatus } from "../../hooks/usePlayerInfo";
import { usePlayerInfo } from "../components/PlayerInfoProvider";
import icon_data from "../../data/icon_data.json";
import {
  addGmNpcAbility,
  getGmNpc,
  getSelectedGmNpc,
  GmNpcAbility,
  GmNpcAbilityKind,
  GmNpcDetails,
  removeGmNpcAbility,
  searchGmNpcAbilities,
} from "../api/gmNpc";
import { iconBgCss, WindowType, type IconVersion } from "../../util";
import { useIconVersion } from "../hooks/useIconVersion";

const SIZE = {
  Width: 980,
  Height: 660,
};

const abilityLabels: Record<
  GmNpcAbilityKind,
  { singular: string; plural: string }
> = {
  spell: { singular: "Spell", plural: "Spells" },
  style: { singular: "Style", plural: "Styles" },
};

const getNpcIdFromUrl = () => {
  const params = new URLSearchParams(window.location.search);
  const npcId = params.get("npcId") || params.get("gameNpcId") || undefined;
  console.info("[GmNpcWindow] NPC id from URL", {
    search: window.location.search,
    npcId,
  });
  return npcId;
};

const getNpcIdFromWindowExtra = () => {
  try {
    const raw = localStorage.getItem("WindowExtraData");
    if (!raw) {
      console.info("[GmNpcWindow] no WindowExtraData in localStorage");
      return undefined;
    }

    const data = JSON.parse(raw);
    const npcId =
      data?.npcId ||
      data?.gameNpcId ||
      data?.targetNpcId ||
      data?.TargetNpcId ||
      data?.NpcId ||
      data?.GameNpcId;
    const normalizedNpcId = npcId === undefined ? undefined : String(npcId);
    console.info("[GmNpcWindow] NPC id from WindowExtraData", {
      data,
      npcId: normalizedNpcId,
    });
    return normalizedNpcId;
  } catch (error) {
    console.error("[GmNpcWindow] failed to read WindowExtraData", error);
    return undefined;
  }
};

const normalizeResults = (results?: GmNpcAbility[]) => results || [];

const getAbilityKey = (ability: GmNpcAbility) =>
  String(ability.id_nb || ability.id);

const toNumericId = (value?: string | number) => {
  if (value === undefined) {
    return undefined;
  }

  const firstPart = String(value).split("|")[0];
  const parsed = Number(firstPart);
  return Number.isFinite(parsed) ? parsed : undefined;
};

const getAbilityIconLocation = (
  ability: GmNpcAbility,
  kind: GmNpcAbilityKind,
) => {
  const abilityId = toNumericId(ability.id);
  const iconId = toNumericId(ability.icon);

  if (kind === "spell") {
    return (
      icon_data.find((entry) => entry.spellId === abilityId)?.iconLocation ??
      icon_data.find((entry) => entry.spellId === iconId)?.iconLocation ??
      ability.iconLocation
    );
  }

  return (
    (
      icon_data as Array<{
        type?: string;
        styleId?: number;
        iconLocation?: number;
      }>
    ).find((entry) => entry.type === "style" && entry.styleId === abilityId)
      ?.iconLocation ??
    (ability.iconLocation !== undefined
      ? ability.iconLocation + 500
      : undefined)
  );
};

const getAbilityIconBackground = (
  ability: GmNpcAbility,
  kind: GmNpcAbilityKind,
  sizeInPx: number,
  version: IconVersion,
) => {
  const location = getAbilityIconLocation(ability, kind);
  if (location === undefined) {
    return undefined;
  }

  return iconBgCss(location, sizeInPx, version) ?? undefined;
};

export function GmNpcContent() {
  const { iconVersion } = useIconVersion();
  const [activeKind, setActiveKind] = useState<GmNpcAbilityKind>("spell");
  const [npc, setNpc] = useState<GmNpcDetails>();
  const [isLoadingNpc, setIsLoadingNpc] = useState(true);
  const [npcError, setNpcError] = useState("");
  const [query, setQuery] = useState("");
  const [results, setResults] = useState<GmNpcAbility[]>([]);
  const [isSearching, setIsSearching] = useState(false);
  const [isAddingId, setIsAddingId] = useState<string | number>();
  const [isRemovingId, setIsRemovingId] = useState<string | number>();
  const [isRefreshingTarget, setIsRefreshingTarget] = useState(false);
  const [actionError, setActionError] = useState("");

  const npcId = npc?.id || getNpcIdFromUrl() || getNpcIdFromWindowExtra();

  useEffect(() => {
    let cancelled = false;

    const loadNpc = async () => {
      setIsLoadingNpc(true);
      setNpcError("");

      try {
        const targetNpcId = getNpcIdFromUrl() || getNpcIdFromWindowExtra();
        console.info("[GmNpcWindow] loading NPC", { targetNpcId });
        const response = targetNpcId
          ? await getGmNpc(targetNpcId)
          : await getSelectedGmNpc();

        console.info("[GmNpcWindow] NPC load response", {
          targetNpcId,
          success: response.success,
          hasNpc: Boolean(response.npc),
          error: response.error,
        });

        if (cancelled) {
          return;
        }

        if (response.success && response.npc) {
          setNpc(response.npc);
        } else {
          setNpcError(response.error || "No selected GameNPC was found.");
        }
      } catch (_error) {
        if (!cancelled) {
          setNpcError("Could not load the selected GameNPC.");
        }
      } finally {
        if (!cancelled) {
          setIsLoadingNpc(false);
        }
      }
    };

    loadNpc();

    return () => {
      cancelled = true;
    };
  }, []);

  const refreshSelectedNpc = async () => {
    setIsRefreshingTarget(true);
    setNpcError("");
    setActionError("");

    try {
      console.info("[GmNpcWindow] refreshing selected NPC");
      const response = await getSelectedGmNpc();
      if (response.success && response.npc) {
        setNpc(response.npc);
      } else {
        setNpcError(response.error || "No selected GameNPC was found.");
      }
    } catch (_error) {
      setNpcError("Could not refresh the selected GameNPC.");
    } finally {
      setIsRefreshingTarget(false);
    }
  };

  useEffect(() => {
    let cancelled = false;
    const searchText = query.trim();

    const runSearch = async () => {
      if (searchText.length < 2) {
        setResults([]);
        return;
      }

      setIsSearching(true);
      setActionError("");

      try {
        const response = await searchGmNpcAbilities(activeKind, searchText);
        if (!cancelled) {
          if (response.success) {
            setResults(normalizeResults(response.results));
          } else {
            setResults([]);
            setActionError(response.error || "Search failed.");
          }
        }
      } catch (_error) {
        if (!cancelled) {
          setResults([]);
          setActionError("Search failed.");
        }
      } finally {
        if (!cancelled) {
          setIsSearching(false);
        }
      }
    };

    const timeout = window.setTimeout(runSearch, 250);

    return () => {
      cancelled = true;
      window.clearTimeout(timeout);
    };
  }, [activeKind, query]);

  const statRows = useMemo(() => {
    const stats = npc?.stats || {};
    return Object.entries(stats).filter(([, value]) => value !== undefined);
  }, [npc]);
  const strongestStat = useMemo(() => {
    const values = statRows
      .map(([, value]) => Number(value))
      .filter((value) => Number.isFinite(value));
    return Math.max(1, ...values);
  }, [statRows]);

  const addAbility = async (ability: GmNpcAbility) => {
    if (!npcId) {
      setActionError("No GameNPC is selected.");
      return;
    }

    const abilityId = ability.id_nb || ability.id;
    setIsAddingId(abilityId);
    setActionError("");

    try {
      const response = await addGmNpcAbility(npcId, activeKind, abilityId);

      if (response.success) {
        if (response.npc) {
          setNpc(response.npc);
        } else {
          const refreshed = await getGmNpc(npcId);
          if (refreshed.success && refreshed.npc) {
            setNpc(refreshed.npc);
          }
        }
      } else {
        setActionError(response.error || "Could not add ability.");
      }
    } catch (_error) {
      setActionError("Could not add ability.");
    } finally {
      setIsAddingId(undefined);
    }
  };

  const removeAbility = async (
    kind: GmNpcAbilityKind,
    ability: GmNpcAbility,
  ) => {
    if (!npcId) {
      setActionError("No GameNPC is selected.");
      return;
    }

    const abilityId = ability.id_nb || ability.id;
    if (!window.confirm(`Remove ${ability.name} from this NPC template?`)) {
      return;
    }

    setIsRemovingId(abilityId);
    setActionError("");

    try {
      const response = await removeGmNpcAbility(npcId, kind, abilityId);
      if (response.success && response.npc) {
        setNpc(response.npc);
      } else {
        setActionError(response.error || "Could not remove ability.");
      }
    } catch (_error) {
      setActionError("Could not remove ability.");
    } finally {
      setIsRemovingId(undefined);
    }
  };

  const assignedAbilities =
    activeKind === "spell" ? npc?.spells || [] : npc?.styles || [];
  const assignedKeys = useMemo(
    () => new Set(assignedAbilities.map(getAbilityKey)),
    [assignedAbilities],
  );

  return (
    <div className="h-full w-full select-none px-[18px] pb-[18px] pt-[34px] text-left text-[#eadfbf]">
      <div className="flex h-full flex-col gap-3 overflow-hidden border border-[#57441d] bg-[rgba(9,7,4,0.86)] p-3 shadow-[inset_0_0_28px_rgba(0,0,0,0.85)]">
        <Header
          npc={npc}
          activeKind={activeKind}
          isRefreshingTarget={isRefreshingTarget}
          onKindChange={(kind) => {
            setActiveKind(kind);
            setQuery("");
            setResults([]);
            setActionError("");
          }}
          onRefreshTarget={refreshSelectedNpc}
        />

        {isLoadingNpc && (
          <div className="flex h-full items-center justify-center border border-[#5b4a27] bg-black/35 text-sm text-[#b8a77e]">
            Loading GameNPC...
          </div>
        )}

        {!isLoadingNpc && npcError && (
          <div className="flex h-full items-center justify-center border border-[#5b4a27] bg-black/35 px-8 text-center text-sm text-[#d5b47a]">
            {npcError}
          </div>
        )}

        {!isLoadingNpc && npc && (
          <OverviewPage
            npc={npc}
            statRows={statRows}
            strongestStat={strongestStat}
            activeKind={activeKind}
            assignedAbilities={assignedAbilities}
            assignedKeys={assignedKeys}
            query={query}
            results={results}
            isSearching={isSearching}
            isAddingId={isAddingId}
            isRemovingId={isRemovingId}
            iconVersion={iconVersion}
            actionError={actionError}
            onQueryChange={setQuery}
            onAdd={addAbility}
            onRemove={(ability) => removeAbility(activeKind, ability)}
          />
        )}
      </div>
    </div>
  );
}

function GmNpcWindow() {
  const { playerInfo, authStatus } = usePlayerInfo();
  const isCheckingAccess = authStatus === AuthStatus.NotChecked || !playerInfo;
  const canUseGmNpc = Boolean(
    playerInfo?.isGm || (playerInfo?.privLevel ?? 0) >= 8,
  );

  return (
    <BTUIWindow
      authStatus={authStatus}
      width={SIZE.Width}
      height={SIZE.Height}
      type={WindowType.GmNpc}
      stickyInputFocus
      containerClassName={`bg_152p w-[${SIZE.Width}px] h-[${SIZE.Height}px]`}
      style={{ width: SIZE.Width, height: SIZE.Height }}
    >
      {isCheckingAccess ? (
        <GmNpcAccessState
          title="Checking Access"
          message="Verifying GM permissions..."
        />
      ) : canUseGmNpc ? (
        <GmNpcContent />
      ) : (
        <GmNpcAccessState
          title="GM Only"
          message="This tool is only available to GM accounts."
        />
      )}
    </BTUIWindow>
  );
}

function GmNpcAccessState({
  title,
  message,
}: {
  title: string;
  message: string;
}) {
  return (
    <div className="h-full w-full select-none px-[18px] pb-[18px] pt-[34px] text-left text-[#eadfbf]">
      <div className="flex h-full flex-col items-center justify-center border border-[#5b4a27] bg-[rgba(8,6,3,0.78)] text-center">
        <div className="ysabeauBold text-[18px] text-[#f6efb2]">{title}</div>
        <div className="mt-2 text-[13px] text-[#b8a77e]">{message}</div>
      </div>
    </div>
  );
}

function Header({
  npc,
  activeKind,
  isRefreshingTarget,
  onKindChange,
  onRefreshTarget,
}: {
  npc?: GmNpcDetails;
  activeKind: GmNpcAbilityKind;
  isRefreshingTarget: boolean;
  onKindChange: (kind: GmNpcAbilityKind) => void;
  onRefreshTarget: () => void;
}) {
  return (
    <div className="grid h-[76px] min-w-0 grid-cols-[minmax(0,1fr)_352px] items-stretch gap-3">
      <div className="min-w-0 border border-[#4c3b18] bg-[linear-gradient(180deg,rgba(32,23,10,0.86),rgba(7,5,3,0.9))] px-3 py-2 shadow-[inset_0_1px_0_rgba(255,226,143,0.16)]">
        <div className="flex h-[28px] min-w-0 items-center gap-2">
          <div className="h-[18px] w-[4px] shrink-0 bg-[#a3170b]" />
          <div className="truncate ysabeauBold text-[21px] leading-none text-[#f5e6a3]">
            {npc?.name || "GameNPC"}
          </div>
        </div>
        <div className="mt-2 grid h-[22px] grid-cols-[70px_110px_minmax(0,1fr)] gap-2 text-[11px]">
          <InfoPill label="Level" value={npc?.level ?? "-"} />
          <InfoPill label="Realm" value={npc?.realm ?? "-"} />
          <InfoPill
            label="Zone"
            value={npc?.zone || npc?.region || "Unknown"}
          />
        </div>
      </div>
      <div className="border border-[#4c3b18] bg-black/35 px-3 py-2">
        <div className="mb-2 h-[16px] text-center text-[11px] uppercase text-[#b8a77e]">
          Edit Template
        </div>
        <div className="grid grid-cols-[104px_104px_104px] gap-2">
          <DAoCButton
            type="ingame"
            className={`w-[104px] ${activeKind === "spell" ? "brightness-125" : ""}`}
            onClick={() => onKindChange("spell")}
          >
            Spells
          </DAoCButton>
          <DAoCButton
            type="ingame"
            className={`w-[104px] ${activeKind === "style" ? "brightness-125" : ""}`}
            onClick={() => onKindChange("style")}
          >
            Styles
          </DAoCButton>
          <DAoCButton
            type="ingame"
            className="w-[104px]"
            disabled={isRefreshingTarget}
            onClick={onRefreshTarget}
          >
            {isRefreshingTarget ? "..." : "Target"}
          </DAoCButton>
        </div>
      </div>
    </div>
  );
}

function InfoPill({ label, value }: { label: string; value: string | number }) {
  return (
    <div className="min-w-0 border border-[#3b2e14] bg-black/35 px-2 py-[3px]">
      <span className="mr-1 text-[#8f805f]">{label}</span>
      <span className="truncate text-[#f2df9b]">{value}</span>
    </div>
  );
}

function OverviewPage({
  npc,
  statRows,
  strongestStat,
  activeKind,
  assignedAbilities,
  assignedKeys,
  query,
  results,
  isSearching,
  isAddingId,
  isRemovingId,
  iconVersion,
  actionError,
  onQueryChange,
  onAdd,
  onRemove,
}: {
  npc: GmNpcDetails;
  statRows: [string, string | number | undefined][];
  strongestStat: number;
  activeKind: GmNpcAbilityKind;
  assignedAbilities: GmNpcAbility[];
  assignedKeys: Set<string>;
  query: string;
  results: GmNpcAbility[];
  isSearching: boolean;
  isAddingId?: string | number;
  isRemovingId?: string | number;
  iconVersion: IconVersion;
  actionError: string;
  onQueryChange: (query: string) => void;
  onAdd: (ability: GmNpcAbility) => void;
  onRemove: (ability: GmNpcAbility) => void;
}) {
  const label = abilityLabels[activeKind];

  return (
    <div className="grid min-h-0 min-w-0 flex-1 grid-cols-[238px_342px_minmax(0,1fr)] gap-3 overflow-hidden">
      <NpcDossier npc={npc} statRows={statRows} strongestStat={strongestStat} />

      <div className="flex min-h-0 min-w-0 flex-col border border-[#5b4a27] bg-[rgba(0,0,0,0.42)] shadow-[inset_0_0_18px_rgba(0,0,0,0.75)]">
        <div className="redbar flex h-[28px] items-center justify-between px-2 text-[12px] font-bold text-white">
          <span>Assigned {label.plural}</span>
          <span className="text-[#f6e6a4]">{assignedAbilities.length}</span>
        </div>
        <div className="h-[32px] border-b border-[#3d321f] bg-[#0f0b05] px-2 py-2 text-[11px] text-[#9f8f6e]">
          Template entries currently on this GameNPC.
        </div>
        <div className="custom-scrollbar min-h-0 flex-1 overflow-y-auto p-2">
          {assignedAbilities.length === 0 && (
            <EmptyState
              title="None assigned"
              detail={`Search and add ${label.plural.toLowerCase()} on the right.`}
            />
          )}
          {assignedAbilities.map((ability) => (
            <AbilityRow
              key={`${activeKind}-${getAbilityKey(ability)}-${ability.name}`}
              ability={ability}
              kind={activeKind}
              iconVersion={iconVersion}
              actionLabel="Remove"
              busy={isRemovingId === (ability.id_nb || ability.id)}
              onAction={() => onRemove(ability)}
            />
          ))}
        </div>
      </div>

      <div className="flex min-h-0 min-w-0 flex-col border border-[#6d521d] bg-[rgba(4,3,1,0.56)] shadow-[inset_0_0_22px_rgba(0,0,0,0.86)]">
        <div className="redbar flex h-[28px] items-center justify-between px-2 text-[12px] font-bold text-white">
          <span>Search {label.plural}</span>
          <span className="text-[#f6e6a4]">
            {isSearching ? "..." : results.length}
          </span>
        </div>
        <div className="border-b border-[#3d321f] bg-[#0f0b05] p-2">
          <BTInput
            className="h-[36px] w-full border border-[#8b6b25] bg-black/70 px-3 text-[13px] text-[#fff8d6] outline-none placeholder:text-[#756747] focus:border-[#d0aa42]"
            value={query}
            autoFocus
            placeholder={
              activeKind === "spell"
                ? "Name, type, line, class, e.g. Thane"
                : "Name, spec, opener, id"
            }
            onChange={(event) => onQueryChange(event.target.value)}
          />
          <div className="mt-2 grid h-[20px] grid-cols-[1fr_1fr] gap-2 text-[10px] text-[#b8a77e]">
            <div className="truncate border border-[#332814] bg-black/35 px-2 py-[2px]">
              {isSearching ? "Searching..." : `${results.length} results`}
            </div>
            <div className="truncate border border-[#332814] bg-black/35 px-2 py-[2px] text-right">
              {activeKind === "spell"
                ? "name / type / class line"
                : "name / spec / opener"}
            </div>
          </div>
        </div>

        {actionError && (
          <div className="mx-2 mt-2 min-h-[28px] border border-[#7b2d2d] bg-[#2a0f0f] px-3 py-1 text-[12px] text-[#ffb7a8]">
            {actionError}
          </div>
        )}

        <div className="custom-scrollbar min-h-0 flex-1 overflow-y-auto p-2">
          {query.trim().length < 2 && (
            <EmptyState
              title="Ready to search"
              detail="Try Thane, heal, direct damage, sword, opener, or an ID."
            />
          )}

          {query.trim().length >= 2 &&
            !isSearching &&
            results.length === 0 &&
            !actionError && (
              <EmptyState
                title="No matches"
                detail={`No ${label.plural.toLowerCase()} matched that search.`}
              />
            )}

          {results.map((ability) => (
            <AbilityRow
              key={`result-${activeKind}-${getAbilityKey(ability)}-${ability.name}`}
              ability={ability}
              kind={activeKind}
              iconVersion={iconVersion}
              actionLabel={
                assignedKeys.has(getAbilityKey(ability))
                  ? "Assigned"
                  : `Add ${label.singular}`
              }
              disabled={assignedKeys.has(getAbilityKey(ability))}
              busy={isAddingId === (ability.id_nb || ability.id)}
              onAction={() => onAdd(ability)}
            />
          ))}
        </div>
      </div>
    </div>
  );
}

function NpcDossier({
  npc,
  statRows,
  strongestStat,
}: {
  npc: GmNpcDetails;
  statRows: [string, string | number | undefined][];
  strongestStat: number;
}) {
  return (
    <div className="flex min-h-0 flex-col border border-[#5b4a27] bg-[rgba(0,0,0,0.46)] shadow-[inset_0_0_18px_rgba(0,0,0,0.8)]">
      <div className="redbar flex h-[28px] items-center justify-between gap-2 px-2 text-[12px] font-bold text-white">
        <span>NPC Dossier</span>
        <span className="max-w-[132px] truncate text-[10px] text-[#f6e6a4]">
          {npc.id}
        </span>
      </div>
      <div className="border-b border-[#3d321f] bg-[#0f0b05] p-2">
        <div className="grid grid-cols-2 gap-2 text-[11px]">
          <DossierField label="Model" value={npc.model ?? "-"} />
          <DossierField label="Level" value={npc.level ?? "-"} />
          <DossierField label="Package" value={npc.packageId || "-"} wide />
        </div>
      </div>
      <div className="border-b border-[#3d321f] bg-black/25 px-2 py-[7px] text-[11px] text-[#b8a77e]">
        <span className="mr-2 uppercase text-[#756747]">Guild</span>
        <span className="text-[#f6efb2]">{npc.guildName || "-"}</span>
      </div>
      <div className="px-2 pt-2 text-[10px] uppercase text-[#b8a77e]">
        Attributes
      </div>
      <div className="custom-scrollbar min-h-0 flex-1 overflow-y-auto p-2">
        {statRows.length > 0 ? (
          statRows.map(([label, value]) => {
            const numericValue = Number(value);
            const width = Number.isFinite(numericValue)
              ? Math.max(8, Math.min(100, (numericValue / strongestStat) * 100))
              : 0;

            return (
              <div key={label} className="mb-[5px]">
                <div className="mb-[1px] flex h-[13px] justify-between gap-2 text-[10px] leading-[13px]">
                  <span className="truncate text-[#cbb77c]">{label}</span>
                  <span className="text-[#f6efb2]">{value}</span>
                </div>
                <div className="h-[4px] border border-[#332814] bg-black/65">
                  <div
                    className="h-full bg-[#9b1c10]"
                    style={{ width: `${width}%` }}
                  />
                </div>
              </div>
            );
          })
        ) : (
          <EmptyState
            title="No stats"
            detail="The API did not return NPC attributes."
          />
        )}
      </div>
      <div className="border-t border-[#3d321f] bg-black/35 p-2">
        <div className="grid grid-cols-2 gap-2 text-[11px] text-[#b8a77e]">
          <DossierField label="Spells" value={npc.spells?.length ?? 0} />
          <DossierField label="Styles" value={npc.styles?.length ?? 0} />
        </div>
      </div>
    </div>
  );
}

function DossierField({
  label,
  value,
  wide,
}: {
  label: string;
  value: string | number;
  wide?: boolean;
}) {
  return (
    <div
      className={`min-w-0 border border-[#332814] bg-black/35 px-2 py-[4px] ${wide ? "col-span-2" : ""}`}
    >
      <div className="text-[10px] uppercase text-[#756747]">{label}</div>
      <div className="truncate text-[12px] text-[#f6efb2]">{value}</div>
    </div>
  );
}

function EmptyState({ title, detail }: { title: string; detail: string }) {
  return (
    <div className="flex h-full min-h-[120px] flex-col items-center justify-center px-5 text-center">
      <div className="mb-2 h-[1px] w-[86px] bg-[#5b4a27]" />
      <div className="ysabeauBold text-[14px] text-[#d5b47a]">{title}</div>
      <div className="mt-1 max-w-[240px] text-[11px] leading-4 text-[#8f805f]">
        {detail}
      </div>
    </div>
  );
}

function AbilityIcon({
  ability,
  kind,
  iconVersion,
}: {
  ability: GmNpcAbility;
  kind: GmNpcAbilityKind;
  iconVersion: IconVersion;
}) {
  const background = getAbilityIconBackground(ability, kind, 32, iconVersion);

  return (
    <div className="slot h-[34px] w-[34px] border border-black bg-black/60">
      {background ? (
        <div className="h-[32px] w-[32px]" style={{ background }} />
      ) : (
        <div className="flex h-[32px] w-[32px] items-center justify-center text-[9px] text-[#6f6142]">
          {kind === "spell" ? "SP" : "ST"}
        </div>
      )}
    </div>
  );
}

function AbilityRow({
  ability,
  kind,
  iconVersion,
  actionLabel,
  busy,
  disabled,
  onAction,
}: {
  ability: GmNpcAbility;
  kind: GmNpcAbilityKind;
  iconVersion: IconVersion;
  actionLabel: string;
  busy?: boolean;
  disabled?: boolean;
  onAction: () => void;
}) {
  const meta = [
    ability.line || ability.spec,
    ability.type,
    ability.target,
    ability.damageType,
  ].filter(Boolean);
  const secondaryMeta = [
    ability.classId ? `Class ${ability.classId}` : undefined,
    ability.classIdHint ? `Hint ${ability.classIdHint}` : undefined,
    ability.opening ? `Opens ${ability.opening}` : undefined,
    ability.growthRate ? `Growth ${ability.growthRate}` : undefined,
  ].filter(Boolean);

  return (
    <div className="mb-[6px] grid h-[58px] grid-cols-[38px_minmax(0,1fr)_82px] items-center gap-2 border border-[#3d321f] bg-[linear-gradient(180deg,rgba(23,17,8,0.98),rgba(7,5,3,0.98))] px-2 shadow-[inset_0_1px_0_rgba(255,226,143,0.07)]">
      <AbilityIcon ability={ability} kind={kind} iconVersion={iconVersion} />
      <div className="min-w-0 py-1">
        <div className="flex min-w-0 items-center gap-2">
          <div className="truncate text-[12px] font-bold text-[#fff4c9]">
            {ability.name}
          </div>
          <div className="shrink-0 border border-[#4c3b18] bg-black/35 px-1 text-[10px] text-[#f6efb2]">
            {ability.level ? `L${ability.level}` : ""}
          </div>
        </div>
        <div className="truncate text-[10px] text-[#9f8f6e]">
          {meta.join(" | ") || ability.id_nb || ability.id}
        </div>
        {secondaryMeta.length > 0 && (
          <div className="truncate text-[10px] text-[#d1b267]">
            {secondaryMeta.join(" | ")}
          </div>
        )}
        {ability.description && (
          <div className="truncate text-[11px] text-[#7d7358]">
            {ability.description}
          </div>
        )}
      </div>
      <DAoCButton
        type="ingame"
        className="w-[78px] text-[12px]"
        disabled={busy || disabled}
        onClick={onAction}
      >
        {busy ? "..." : actionLabel}
      </DAoCButton>
    </div>
  );
}

export default GmNpcWindow;
