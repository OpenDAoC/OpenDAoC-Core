import { CSSProperties, useEffect, useState } from "react";
import { listen } from "../../runtime";
import BTUIWindow from "../components/BTUIWindow";
import { usePlayerInfo } from "../components/PlayerInfoProvider";
import {
  REALM_BACKGROUND_CLASS,
  REALM_BORDER_CLASS,
} from "../components/realmColors";
import { readWindowExtraData } from "../windowExtraData";
import { WindowType, getRealmName } from "../../util";
import { isBTUIRuntime, isTauri } from "../../http/http";
import "../shared.css";

const SIZE = {
  Width: 320,
  Height: 320,
};

const AGE_REFRESH_MS = 15_000;

interface EnemySighting {
  GroupSizeDescription: string;
  Direction: string;
  Distance: string;
  Landmark?: string;
  EnemyRealm: number;
  PostName: string;
}

interface ScoutReport {
  ReceivedAtUtc?: string;
  ObserverGroupSize?: number;
  NearestPostName?: string;
  PlayerDistance?: string;
  PlayerDirection?: string;
  Sightings?: EnemySighting[] | null;
}

const MOCK_REPORT: ScoutReport = {
  ReceivedAtUtc: new Date(Date.now() - 95_000).toISOString(),
  ObserverGroupSize: 1,
  NearestPostName: "Hadrian's Watch",
  PlayerDistance: "close",
  PlayerDirection: "south",
  Sightings: [
    {
      GroupSizeDescription: "a full group",
      Direction: "northeast",
      Distance: "moderate distance",
      Landmark: "near Midgard keep",
      EnemyRealm: 2,
      PostName: "Hadrian's Watch",
    },
    {
      GroupSizeDescription: "a pair",
      Direction: "west",
      Distance: "far",
      EnemyRealm: 3,
      PostName: "Stonehenge Barrows",
    },
    {
      GroupSizeDescription: "a lone enemy",
      Direction: "east",
      Distance: "very far",
      Landmark: "approaching Albion territory",
      EnemyRealm: 2,
      PostName: "Hadrian's Watch",
    },
  ],
};

function canUseMockData() {
  const search = new URLSearchParams(window.location.search);
  return search.get("mock") === "1" || (!isBTUIRuntime && import.meta.env.DEV);
}

function readReport(): ScoutReport | null {
  if (canUseMockData()) {
    return MOCK_REPORT;
  }
  return readWindowExtraData<ScoutReport>();
}

const hasReport = (
  report: ScoutReport | null,
): report is ScoutReport & { Sightings: EnemySighting[] } =>
  Array.isArray(report?.Sightings);

const capitalize = (text: string) =>
  text.length === 0 ? text : text[0].toUpperCase() + text.slice(1);

function formatAge(receivedAtUtc: string | undefined, now: number) {
  if (!receivedAtUtc) return "";
  const received = new Date(receivedAtUtc).getTime();
  if (Number.isNaN(received)) return "";

  const seconds = Math.max(0, Math.floor((now - received) / 1000));
  if (seconds < 60) return "just now";
  const minutes = Math.floor(seconds / 60);
  if (minutes < 60) return `${minutes}m ago`;
  const hours = Math.floor(minutes / 60);
  return `${hours}h ${minutes % 60}m ago`;
}

function formatClockTime(receivedAtUtc: string | undefined) {
  if (!receivedAtUtc) return "";
  const received = new Date(receivedAtUtc);
  if (Number.isNaN(received.getTime())) return "";
  return received.toLocaleTimeString([], {
    hour: "numeric",
    minute: "2-digit",
  });
}

function SightingRow({ sighting }: { sighting: EnemySighting }) {
  const realm = sighting.EnemyRealm;
  return (
    <div
      className={`bt-border border-l-4 px-3 py-[6px] text-left ${
        REALM_BORDER_CLASS[realm] ?? ""
      } ${REALM_BACKGROUND_CLASS[realm] ?? "bg-black/40"}`}
    >
      <div className="flex items-baseline justify-between gap-2">
        <div className="ysabeauBold truncate text-[15px] leading-5 text-neutral-100">
          {capitalize(sighting.GroupSizeDescription)}
        </div>
        <div className="shrink-0 text-[12px] uppercase text-neutral-400">
          {getRealmName(realm)}
        </div>
      </div>
      <div className="text-[13px] leading-[18px] text-neutral-300">
        {capitalize(sighting.Distance)} to the {sighting.Direction} of{" "}
        {sighting.PostName}
      </div>
      {sighting.Landmark && (
        <div className="text-[12px] leading-4 text-neutral-400">
          {capitalize(sighting.Landmark)}
        </div>
      )}
    </div>
  );
}

export default function ScoutReportWindow() {
  const { authStatus } = usePlayerInfo();
  const [report, setReport] = useState<ScoutReport | null>(readReport);
  const [now, setNow] = useState(() => Date.now());

  useEffect(() => {
    const applyReport = (next: unknown) => {
      if (next) {
        setReport(next as ScoutReport);
        setNow(Date.now());
      }
    };
    const applyExtraData = (event: Event) =>
      applyReport((event as CustomEvent).detail ?? readWindowExtraData());
    const applyUpdate = (event: Event) =>
      applyReport((event as CustomEvent).detail);

    window.addEventListener("btui-window-extra-data", applyExtraData);
    window.addEventListener("scoutreportupdate", applyUpdate);

    let unlisten: (() => void) | undefined;
    let disposed = false;
    if (isTauri) {
      listen("scoutreportupdate", (event) => applyReport(event.payload)).then(
        (dispose) => {
          if (disposed) dispose();
          else unlisten = dispose;
        },
      );
    }

    return () => {
      disposed = true;
      window.removeEventListener("btui-window-extra-data", applyExtraData);
      window.removeEventListener("scoutreportupdate", applyUpdate);
      unlisten?.();
    };
  }, []);

  useEffect(() => {
    const timer = window.setInterval(() => setNow(Date.now()), AGE_REFRESH_MS);
    return () => window.clearInterval(timer);
  }, []);

  const sightings = hasReport(report) ? report.Sightings : [];

  return (
    <BTUIWindow
      authStatus={authStatus}
      width={SIZE.Width}
      height={SIZE.Height}
      type={WindowType.ScoutReport}
      containerClassName=""
      showCornerIcons
    >
      <div
        className="ysabeau relative nine-slice-frame select-none text-neutral-100"
        style={
          {
            width: SIZE.Width,
            height: SIZE.Height,
            "--nine-slice-border": "9px",
          } as CSSProperties
        }
      >
        <div className="relative flex h-full w-full flex-col overflow-hidden">
          <div className="relative flex h-[34px] shrink-0 items-center justify-center px-8">
            <div className="ysabeauBold truncate text-center text-lg text-white outlineText">
              Scouting Report
            </div>
          </div>

          {hasReport(report) ? (
            <>
              <div className="shrink-0 px-4 pb-2 text-center text-[13px] leading-[18px] text-neutral-400">
                <div>
                  Received {formatAge(report.ReceivedAtUtc, now)}
                  {formatClockTime(report.ReceivedAtUtc) &&
                    ` (${formatClockTime(report.ReceivedAtUtc)})`}
                  {" · "}
                  Groups of {report.ObserverGroupSize ?? 1}+
                </div>
                {report.NearestPostName && (
                  <div className="text-neutral-300">
                    You were {report.PlayerDistance} to the{" "}
                    {report.PlayerDirection} of {report.NearestPostName}
                  </div>
                )}
              </div>

              <div className="custom-scrollbar min-h-0 flex-1 space-y-[6px] overflow-y-auto px-3">
                {sightings.length === 0 ? (
                  <div className="flex h-full items-center justify-center text-sm text-neutral-500">
                    No threats detected.
                  </div>
                ) : (
                  sightings.map((sighting, index) => (
                    <SightingRow key={index} sighting={sighting} />
                  ))
                )}
              </div>

              <div className="flex h-[28px] shrink-0 items-center justify-center text-[13px] text-neutral-400">
                {sightings.length} enemy group
                {sightings.length === 1 ? "" : "s"} detected
              </div>
            </>
          ) : (
            <div className="flex flex-1 items-center justify-center px-8 pb-6 text-center text-sm leading-5 text-neutral-500">
              No scouting report yet. Use a friendly scouting post to gather
              intel on nearby enemies.
            </div>
          )}
        </div>
      </div>
    </BTUIWindow>
  );
}
