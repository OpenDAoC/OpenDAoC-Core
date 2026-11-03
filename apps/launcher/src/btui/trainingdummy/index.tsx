import { useEffect, useRef, useState, type CSSProperties } from "react";
import { useQuery, useQueryClient } from "@tanstack/react-query";
import { WindowType } from "../../util";
import { usePlayerInfo } from "../components/PlayerInfoProvider";
import {
  BTContentWell,
  BTListRowButton,
  BTPanel,
  BTProgressBar,
  BTText,
  BTTextButton,
  BTWindowShell,
} from "../design-system";
import { readWindowExtraData, WINDOW_EXTRA_DATA_KEY } from "../windowExtraData";
import {
  configureTrainingDummy,
  DUMMY_READ_INTERVAL_MS,
  getTrainingDummy,
  type TrainingDummyResponse,
} from "../api/trainingDummy";
import "../shared.css";

const REALMS = ["All realms", "Albion", "Midgard", "Hibernia"];
const number = (value: number) =>
  value.toLocaleString(undefined, { maximumFractionDigits: 1 });
const readDummyId = () =>
  readWindowExtraData<{ dummyId?: string }>()?.dummyId ??
  new URLSearchParams(window.location.search).get("dummyId") ??
  undefined;

export function TrainingDummyContent() {
  const [dummyId, setDummyId] = useState(readDummyId);
  const activeId = useRef(dummyId);
  const [realm, setRealm] = useState(0);
  const [chosenClass, setChosenClass] = useState("");
  const [busy, setBusy] = useState(false);
  const [actionError, setActionError] = useState("");
  const [notice, setNotice] = useState("");
  const cache = useQueryClient();
  const queryKey = ["training-dummy", dummyId];
  const { data, error, isPending, isFetching, refetch } = useQuery({
    queryKey,
    queryFn: ({ signal }) => getTrainingDummy(dummyId, signal),
    refetchInterval: DUMMY_READ_INTERVAL_MS,
    staleTime: DUMMY_READ_INTERVAL_MS,
    refetchOnWindowFocus: false,
    refetchOnReconnect: false,
    retry: false,
  });
  const d = !error && data?.success ? data.dummy : undefined;

  useEffect(() => {
    const sync = (event: Event) => {
      if (event instanceof StorageEvent && event.key !== WINDOW_EXTRA_DATA_KEY)
        return;
      const nextId = readDummyId();
      if (nextId === activeId.current) return;
      activeId.current = nextId;
      setDummyId(nextId);
      setChosenClass("");
      setActionError("");
      setNotice("");
    };
    window.addEventListener("btui-window-extra-data", sync);
    window.addEventListener("storage", sync);
    return () => {
      window.removeEventListener("btui-window-extra-data", sync);
      window.removeEventListener("storage", sync);
    };
  }, []);

  const apply = async (action: "class" | "armor" | "reset", value?: string) => {
    if (!d || !d.canConfigure || busy) return;
    setBusy(true);
    setActionError("");
    setNotice("");
    // Prevent a polling response from overwriting the newly applied profile.
    await cache.cancelQueries({ queryKey });
    try {
      const response = await configureTrainingDummy(d.id, action, value);
      if (activeId.current !== dummyId) return;
      if (!response.success) {
        setActionError(response.error || "The dummy could not be updated.");
        return;
      }
      cache.setQueryData<TrainingDummyResponse>(queryKey, response);
      setChosenClass("");
      setNotice(
        action === "reset"
          ? "Practice results reset."
          : action === "class"
            ? "Class and equipment updated."
            : "Armor updated. Class preserved.",
      );
    } catch (e) {
      setActionError(
        e instanceof Error ? e.message : "Could not update this dummy.",
      );
    } finally {
      setBusy(false);
    }
  };

  return (
    <div
      data-testid="training-dummy-panel"
      className="ysabeau nine-slice-frame relative h-full w-full text-white"
      style={{ "--nine-slice-border": "9px" } as CSSProperties}
    >
      <div className="pointer-events-none absolute inset-x-0 top-[6px] flex justify-center">
        <BTText as="div" bold size="text-lg">
          Training Dummy
        </BTText>
      </div>
      {!d ? (
        <div className="flex h-full flex-col items-center justify-center gap-3 px-10 text-center">
          <h2 className="ysabeauBold text-lg">
            {isPending ? "Reading dummy…" : "Select your practice target"}
          </h2>
          <p role="status" className="text-sm text-neutral-400">
            {error instanceof Error
              ? error.message
              : data?.error || "Right-click a nearby training dummy."}
          </p>
          <BTTextButton disabled={isFetching} onClick={() => void refetch()}>
            Reconnect target
          </BTTextButton>
        </div>
      ) : (
        <div className="absolute inset-x-0 bottom-0 top-[40px] grid grid-cols-[216px_1fr] gap-[8px]">
          <BTPanel
            variant="embedded"
            className="min-h-0 overflow-y-auto pb-1 text-left"
          >
            <aside>
              <fieldset
                disabled={!d.canConfigure || busy}
                className="space-y-[12px]"
              >
                <div>
                  <BTText
                    as="div"
                    bold
                    size="text-base"
                    className="mb-[4px] px-[6px]"
                  >
                    Armor
                  </BTText>
                  <BTContentWell surface="embedded">
                    {data?.armors?.map((armor) => (
                      <BTListRowButton
                        key={armor}
                        compact
                        surface="embedded"
                        selected={d.armor === armor}
                        aria-pressed={d.armor === armor}
                        onClick={() => void apply("armor", armor)}
                        className="!text-sm"
                      >
                        {armor}
                      </BTListRowButton>
                    ))}
                  </BTContentWell>
                </div>
                <div className="space-y-[5px] px-[3px]">
                  <BTText as="div" bold size="text-base">
                    Class
                  </BTText>
                  <label className="sr-only" htmlFor="dummy-realm">
                    Class realm
                  </label>
                  <select
                    id="dummy-realm"
                    value={realm}
                    onChange={(e) => {
                      setRealm(Number(e.target.value));
                      setChosenClass("");
                    }}
                    className="bt-border h-[29px] w-full bg-black/45 px-[6px] text-sm text-neutral-200"
                  >
                    {REALMS.map((name, i) => (
                      <option key={name} value={i}>
                        {name}
                      </option>
                    ))}
                  </select>
                  <label className="sr-only" htmlFor="dummy-class">
                    Dummy class
                  </label>
                  <select
                    id="dummy-class"
                    value={chosenClass || d.classId}
                    onChange={(e) => setChosenClass(e.target.value)}
                    className="bt-border h-[29px] w-full bg-black/45 px-[6px] text-sm text-neutral-200"
                  >
                    {data?.classes
                      ?.filter(
                        (c) =>
                          realm === 0 ||
                          c.realm === realm ||
                          c.id === d.classId,
                      )
                      .map((c) => (
                        <option key={c.id} value={c.id}>
                          {c.name} · {REALMS[c.realm]}
                        </option>
                      ))}
                  </select>
                  <BTTextButton
                    fullWidth
                    height={28}
                    disabled={
                      !chosenClass ||
                      chosenClass === d.classId ||
                      busy ||
                      !d.canConfigure
                    }
                    onClick={() => void apply("class", chosenClass)}
                  >
                    Apply class
                  </BTTextButton>
                  <p className="px-[3px] text-xs leading-tight text-neutral-400">
                    Class changes equip the usual armor.
                  </p>
                </div>
                <div className="px-[3px]">
                  <BTTextButton
                    fullWidth
                    height={28}
                    disabled={busy || !d.canConfigure}
                    onClick={() => void apply("reset")}
                  >
                    Reset practice
                  </BTTextButton>
                </div>
              </fieldset>
            </aside>
          </BTPanel>
          <BTPanel
            variant="embedded"
            className="flex min-h-0 min-w-0 flex-col text-left"
          >
            <main className="flex min-h-0 flex-1 flex-col px-[10px] pb-[6px]">
              <div className="flex items-baseline justify-between border-b border-neutral-700/60 pb-[5px]">
                <h1 className="ysabeauBold text-xl">{d.className}</h1>
                <BTText size="text-sm" tone="muted">
                  Level {d.level} · {REALMS[d.realm]} · {d.armor}
                </BTText>
              </div>
              <div className="py-[6px]">
                <div className="mb-[3px] flex justify-between text-sm">
                  <span>{d.name}</span>
                  <span>
                    Health {number(d.health)} / {number(d.maxHealth)}
                  </span>
                </div>
                <BTProgressBar
                  surface="embedded"
                  percent={(100 * d.health) / Math.max(1, d.maxHealth)}
                  className="h-[7px] overflow-hidden bg-black/50"
                  fillClassName="h-full !bg-none !bg-neutral-400"
                />
              </div>
              <div className="grid grid-cols-4 gap-[8px] border-b border-neutral-700/60 pb-[8px] text-sm">
                <div>
                  AF{" "}
                  <span className="ysabeauBold ml-[4px]">{d.armorFactor}</span>
                </div>
                <div>
                  Absorb{" "}
                  <span className="ysabeauBold ml-[4px]">{d.absorption}%</span>
                </div>
                <div>
                  Power{" "}
                  <span className="ysabeauBold ml-[4px]">
                    {d.mana}/{d.maxMana}
                  </span>
                </div>
                <div>
                  End{" "}
                  <span className="ysabeauBold ml-[4px]">
                    {d.endurance}/{d.maxEndurance}
                  </span>
                </div>
              </div>
              <div className="grid flex-1 grid-cols-2 gap-[22px] pt-[10px]">
                <div>
                  <BTText as="h2" bold size="text-base" className="mb-[5px]">
                    Attributes
                  </BTText>
                  {Object.entries(d.stats).map(([stat, value]) => (
                    <div
                      key={stat}
                      className="flex h-[25px] items-center justify-between border-b border-neutral-800/60 px-[3px] text-sm"
                    >
                      <span className="text-neutral-300">{stat}</span>
                      <span className="ysabeauBold tabular-nums">{value}</span>
                    </div>
                  ))}
                </div>
                <div>
                  <BTText as="h2" bold size="text-base" className="mb-[5px]">
                    Resistances
                  </BTText>
                  {Object.entries(d.resists).map(([type, value]) => (
                    <div
                      key={type}
                      className="flex h-[25px] items-center justify-between border-b border-neutral-800/60 px-[3px] text-sm"
                    >
                      <span className="text-neutral-300">{type}</span>
                      <span className="ysabeauBold tabular-nums">{value}%</span>
                    </div>
                  ))}
                </div>
              </div>
              <div className="mt-[6px] flex justify-between border-y border-neutral-700/60 py-[7px] text-sm">
                <span>
                  Damage{" "}
                  <b className="ysabeauBold ml-[4px]">{number(d.damage)}</b>
                </span>
                <span>
                  DPS <b className="ysabeauBold ml-[4px]">{number(d.dps)}</b>
                </span>
                <span>
                  Hits <b className="ysabeauBold ml-[4px]">{d.hits}</b>
                </span>
                <span>
                  Defeats <b className="ysabeauBold ml-[4px]">{d.kills}</b>
                </span>
              </div>
              <div
                className="mt-[6px] min-h-[34px] text-xs leading-tight text-neutral-400"
                role="status"
              >
                <span>
                  {d.canConfigure ? "Ready to configure" : d.lockReason}
                </span>
                {d.resetRemainingMs > 0 && (
                  <span className="ml-[4px]">
                    Unlocks in {Math.ceil(d.resetRemainingMs / 1000)}s without
                    damage
                  </span>
                )}
                <div>
                  {actionError ? (
                    <span role="alert" className="text-red-300">
                      {actionError}
                    </span>
                  ) : (
                    notice ||
                    (busy
                      ? "Updating…"
                      : isFetching
                        ? "Refreshing…"
                        : "Changes apply to everyone using this dummy.")
                  )}
                </div>
              </div>
            </main>
          </BTPanel>
        </div>
      )}
    </div>
  );
}

export default function TrainingDummyWindow() {
  const { authStatus } = usePlayerInfo();
  return (
    <BTWindowShell
      authStatus={authStatus}
      type={WindowType.TrainingDummy}
      width={840}
      height={572}
      background="none"
      contentClassName="relative h-full w-full overflow-hidden p-0"
      showCornerIcons
    >
      <TrainingDummyContent />
    </BTWindowShell>
  );
}
