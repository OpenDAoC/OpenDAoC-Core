import { useEffect, useMemo, useState } from "react";
import { httpPost } from "../../http/http";
import { usePlayerInfo } from "../components/PlayerInfoProvider";
import { BTButton, BTSearchField } from "../design-system";

export interface ZoneTome {
  id: number;
  name: string;
  unlocked: boolean;
  kind: "Dungeon" | "Frontier" | "Overland";
}

type StatusFilter = "all" | "missing" | "unlocked";

export default function TomesTab() {
  const { playerInfo } = usePlayerInfo();
  const [tomes, setTomes] = useState<ZoneTome[]>([]);
  const [loading, setLoading] = useState(true);
  const [error, setError] = useState<string>();
  const [search, setSearch] = useState("");
  const [filter, setFilter] = useState<StatusFilter>("all");
  const [refresh, setRefresh] = useState(0);
  const realm = playerInfo?.realm;
  const name = playerInfo?.name;
  const progress = JSON.stringify(playerInfo?.exploreZones ?? {});

  useEffect(() => {
    if (!realm) {
      setLoading(false);
      setTomes([]);
      setError(undefined);
      return;
    }
    const controller = new AbortController();
    setLoading(true);
    setError(undefined);
    setTomes([]);
    httpPost("db/tomes", { realm }, { signal: controller.signal })
      .then((response) => {
        if (controller.signal.aborted) return;
        if (!response?.success || !Array.isArray(response.tomes))
          throw new Error(response?.error || "Unable to load your tomes.");
        setTomes(response.tomes);
      })
      .catch((reason: unknown) => {
        if (!controller.signal.aborted)
          setError(
            reason instanceof Error
              ? reason.message
              : "Unable to load your tomes.",
          );
      })
      .finally(() => {
        if (!controller.signal.aborted) setLoading(false);
      });
    return () => controller.abort();
  }, [realm, name, progress, refresh]);

  const unlocked = tomes.filter((tome) => tome.unlocked).length;
  const missing = tomes.length - unlocked;
  const visible = useMemo(() => {
    const query = search.trim().toLocaleLowerCase();
    return tomes.filter(
      (tome) =>
        (filter === "all" || (filter === "unlocked") === tome.unlocked) &&
        (!query || tome.name.toLocaleLowerCase().includes(query)),
    );
  }, [tomes, search, filter]);
  const realmName =
    realm === 1 ? "Albion" : realm === 2 ? "Midgard" : "Hibernia";

  return (
    <section
      aria-label="Zone tomes"
      className="flex h-[556px] flex-col gap-4 p-4 text-neutral-200"
    >
      <div className="flex items-start justify-between gap-4">
        <div>
          <h2 className="ysabeauBold text-left text-xl text-neutral-100">
            Your zone tomes
          </h2>
          <p className="mt-1 text-sm text-neutral-400">
            {realm ? `${realmName} and shared zones. ` : ""}Unlocks are shared
            across your account.
          </p>
        </div>
        <BTButton
          size="compact"
          disabled={loading || !realm}
          onClick={() => setRefresh((value) => value + 1)}
        >
          Refresh
        </BTButton>
      </div>

      {!loading && !error && Boolean(realm) && (
        <div className="rounded border border-neutral-700 bg-neutral-900/70 p-3">
          <div className="mb-2 flex items-center justify-between text-sm">
            <span>
              <strong className="text-neutral-100">{unlocked}</strong> /{" "}
              {tomes.length} unlocked
            </span>
            <span className="text-neutral-400">{missing} still missing</span>
          </div>
          <div
            role="progressbar"
            aria-label="Tome collection"
            aria-valuenow={unlocked}
            aria-valuemin={0}
            aria-valuemax={tomes.length || 1}
            className="h-1.5 overflow-hidden rounded bg-neutral-700"
          >
            <div
              className="h-full bg-emerald-600"
              style={{
                width: `${tomes.length ? (unlocked / tomes.length) * 100 : 0}%`,
              }}
            />
          </div>
        </div>
      )}

      <div className="flex items-center justify-between gap-3">
        <div role="group" aria-label="Filter tomes" className="flex gap-1">
          {(
            [
              ["all", "All"],
              ["missing", "Missing"],
              ["unlocked", "Unlocked"],
            ] as const
          ).map(([value, label]) => (
            <button
              key={value}
              type="button"
              aria-pressed={filter === value}
              onClick={() => setFilter(value)}
              className={`rounded border px-3 py-1.5 text-sm transition-colors ${filter === value ? "border-neutral-400 bg-neutral-700 text-white" : "border-neutral-700 bg-neutral-900/50 text-neutral-400 hover:text-neutral-100"}`}
            >
              {label}
              {!loading && !error && realm
                ? ` (${value === "all" ? tomes.length : value === "missing" ? missing : unlocked})`
                : ""}
            </button>
          ))}
        </div>
        <BTSearchField
          aria-label="Search tomes"
          placeholder="Search zones"
          value={search}
          onChange={(event) => setSearch(event.target.value)}
          containerClassName="w-[240px]"
        />
      </div>

      <div className="min-h-0 flex-1 overflow-y-auto rounded border border-neutral-700 bg-black/25">
        {loading ? (
          <p role="status" className="p-8 text-center text-neutral-400">
            Loading your tomes…
          </p>
        ) : error ? (
          <div role="alert" className="p-8 text-center">
            <p>{error}</p>
            <BTButton
              size="compact"
              className="mt-3"
              onClick={() => setRefresh((value) => value + 1)}
            >
              Try again
            </BTButton>
          </div>
        ) : !realm ? (
          <p className="p-8 text-center text-neutral-400">
            Select a character to view your tome collection.
          </p>
        ) : visible.length === 0 ? (
          <p className="p-8 text-center text-neutral-400">
            {search.trim()
              ? "No tomes match your search."
              : filter === "missing" && tomes.length > 0
                ? "You have unlocked every available tome!"
                : filter === "unlocked"
                  ? "No tomes unlocked yet."
                  : "No tomes available for this realm."}
          </p>
        ) : (
          <table className="w-full text-left text-sm">
            <thead className="sticky top-0 bg-neutral-900 text-xs uppercase tracking-wide text-neutral-400">
              <tr>
                <th className="px-4 py-2.5 font-normal">Tome / Zone</th>
                <th className="w-32 px-4 py-2.5 font-normal">Area</th>
                <th className="w-36 px-4 py-2.5 font-normal">Status</th>
              </tr>
            </thead>
            <tbody>
              {visible.map((tome) => (
                <tr
                  key={tome.id}
                  className="border-t border-neutral-800 hover:bg-white/5"
                >
                  <td className="px-4 py-3 text-neutral-100">
                    Tome of {tome.name}
                  </td>
                  <td className="px-4 py-3 text-neutral-400">{tome.kind}</td>
                  <td className="px-4 py-3">
                    <span
                      className={`inline-flex rounded border px-2 py-0.5 text-xs ${tome.unlocked ? "border-emerald-800/70 bg-emerald-950/50 text-emerald-300" : "border-neutral-600 bg-neutral-800 text-neutral-300"}`}
                    >
                      {tome.unlocked ? "Unlocked" : "Missing"}
                    </span>
                  </td>
                </tr>
              ))}
            </tbody>
          </table>
        )}
      </div>
      <p className="text-xs text-neutral-500">
        Use a zone’s tome to unlock its item drops in the Items Database.
      </p>
    </section>
  );
}
