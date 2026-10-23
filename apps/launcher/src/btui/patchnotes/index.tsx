import { CSSProperties, useEffect, useState } from "react";

import BTUIWindow from "../components/BTUIWindow";
import { BTText } from "../design-system";
import { WindowType } from "../../util";
import { isBTUIRuntime } from "../../http/http";
import { openExternal } from "../../runtime";
import { readWindowExtraData } from "../windowExtraData";
import "../shared.css";

const SIZE = {
  Width: 600,
  Height: 700,
};
const FRAME_BORDER = 9;

const MOCK_NOTES = [
  "Patch 1.42",
  "",
  "**General Notes**",
  "- Added the Patch Notes window.",
  "- Fixed a bug where loot rolls could regenerate too quickly.",
  "",
  "**Crafting**",
  "- Craft search now resets when switching tradeskills.",
  "- Removed LFG postings from the world map.",
];

interface PatchNoteChannel {
  Id?: string;
  id?: string;
  GuildId?: string;
  guildId?: string;
  Name?: string;
  name?: string;
}

interface PatchNotesData {
  notes: string[];
  channels: Record<string, PatchNoteChannel>;
}

// A launcher host — Electron or an in-game CEF surface — is opened with real
// window data behind it, so it never falls back to the mock. An in-game surface
// has no `window.blackthorn`, so `isTauri` alone would mock it out.
function canUseMockData() {
  const search = new URLSearchParams(window.location.search);
  return search.get("mock") === "1" || (!isBTUIRuntime && import.meta.env.DEV);
}

// Pulls the notes array out of a window extra-data payload of the shape
// {"PatchNotes":["line","line",...]}, tolerating a missing/malformed payload.
function parseNotes(source: any): PatchNotesData {
  const payload =
    source?.payload && typeof source.payload === "object"
      ? source.payload
      : source;
  const notes = payload?.PatchNotes ?? payload?.patchNotes;
  if (!Array.isArray(notes)) {
    return { notes: [], channels: {} };
  }

  const lines = notes.map((line) => String(line ?? ""));

  // Group lines into blank-line-separated sections, then reverse the section
  // order so the latest patch shows first while each section keeps its own
  // lines in reading order (header above its bullets).
  const sections: string[][] = [];
  let current: string[] = [];
  for (const line of lines) {
    if (line === "") {
      if (current.length > 0) {
        sections.push(current);
        current = [];
      }
    } else {
      current.push(line);
    }
  }
  if (current.length > 0) {
    sections.push(current);
  }

  const channelsSource =
    payload?.PatchNoteChannels ?? payload?.patchNoteChannels;
  const channels: Record<string, PatchNoteChannel> = {};

  if (
    channelsSource &&
    typeof channelsSource === "object" &&
    !Array.isArray(channelsSource)
  ) {
    for (const [id, channel] of Object.entries(channelsSource)) {
      if (channel && typeof channel === "object") {
        channels[id] = channel as PatchNoteChannel;
      }
    }
  }

  return {
    notes: sections
      .reverse()
      .flatMap((section, index) => (index === 0 ? section : ["", ...section])),
    channels,
  };
}

function readNotes(): PatchNotesData {
  if (canUseMockData()) {
    return { notes: MOCK_NOTES, channels: {} };
  }

  return parseNotes(readWindowExtraData());
}

const DISCORD_TOKEN_PATTERN =
  /(<t:-?\d+(?::[tTdDfFR])?>|&lt;t:-?\d+(?::[tTdDfFR])?&gt;|<#\d+>|&lt;#\d+&gt;|https?:\/\/[^\s<>]+)/g;
const DISCORD_DATE_FORMATS: Record<string, Intl.DateTimeFormatOptions> = {
  t: { hour: "numeric", minute: "2-digit" },
  T: { hour: "numeric", minute: "2-digit", second: "2-digit" },
  d: { year: "numeric", month: "numeric", day: "numeric" },
  D: { year: "numeric", month: "long", day: "numeric" },
  f: {
    year: "numeric",
    month: "long",
    day: "numeric",
    hour: "numeric",
    minute: "2-digit",
  },
  F: {
    weekday: "long",
    year: "numeric",
    month: "long",
    day: "numeric",
    hour: "numeric",
    minute: "2-digit",
  },
};

function formatDiscordTimestamp(value: string, style = "f") {
  const date = new Date(Number(value) * 1000);
  if (!Number.isFinite(date.getTime())) return value;

  if (style === "R") {
    const seconds = date.getTime() / 1000 - Date.now() / 1000;
    const units: [Intl.RelativeTimeFormatUnit, number][] = [
      ["year", 31_536_000],
      ["month", 2_592_000],
      ["week", 604_800],
      ["day", 86_400],
      ["hour", 3_600],
      ["minute", 60],
      ["second", 1],
    ];
    const [unit, divisor] =
      units.find(([, size]) => Math.abs(seconds) >= size) ??
      units[units.length - 1];
    return new Intl.RelativeTimeFormat(undefined, { numeric: "always" }).format(
      Math.round(seconds / divisor),
      unit,
    );
  }

  return new Intl.DateTimeFormat(
    undefined,
    DISCORD_DATE_FORMATS[style] ?? DISCORD_DATE_FORMATS.f,
  ).format(date);
}

function PatchNoteLink({ url, children }: { url: string; children: string }) {
  const handleClick = (event: React.MouseEvent<HTMLAnchorElement>) => {
    event.preventDefault();
    void openExternal(url).catch((error) =>
      console.error("[PatchNotes] failed to open external link", error),
    );
  };

  return (
    <a
      href={url}
      target="_blank"
      rel="noreferrer"
      aria-label={url}
      onClick={handleClick}
      className="cursor-pointer text-[#d9b770] no-underline hover:text-[#f1d08a]"
    >
      {children}
    </a>
  );
}

function PatchNoteVideo({ url }: { url: string }) {
  const [failed, setFailed] = useState(false);

  if (failed) {
    return <PatchNoteLink url={url}>Open video</PatchNoteLink>;
  }

  return (
    <video
      src={url}
      controls
      playsInline
      preload="none"
      aria-label="Patch note video"
      className="my-2 block max-h-[360px] w-full rounded border border-white/20 bg-black"
      onError={() => setFailed(true)}
    />
  );
}

function renderPatchNoteText(
  text: string,
  channels: Record<string, PatchNoteChannel>,
) {
  return text.split(DISCORD_TOKEN_PATTERN).map((part, index) => {
    const timestamp = part.match(
      /^(?:<|&lt;)t:(-?\d+)(?::([tTdDfFR]))?(?:>|&gt;)$/,
    );
    if (timestamp)
      return (
        <span key={index} title={part}>
          {formatDiscordTimestamp(timestamp[1], timestamp[2])}
        </span>
      );

    const channel = part.match(/^(?:<|&lt;)#(\d+)(?:>|&gt;)$/);
    if (channel) {
      const metadata = channels[channel[1]];
      const name = metadata?.Name ?? metadata?.name ?? channel[1];
      const guildId = metadata?.GuildId ?? metadata?.guildId;
      const label = `#${name}`;
      return guildId ? (
        <PatchNoteLink
          key={index}
          url={`https://discord.com/channels/${guildId}/${channel[1]}`}
        >
          {label}
        </PatchNoteLink>
      ) : (
        <span key={index} aria-label={part}>
          {label}
        </span>
      );
    }

    if (/^https?:\/\//.test(part)) {
      const url = part.replace(/[.,!?;:]+$/, "");
      // Match the path extension without discarding Discord's signed query string.
      const isMp4 = /\.mp4$/i.test(url.split(/[?#]/, 1)[0]);
      return (
        <span key={index}>
          {isMp4 ? (
            <PatchNoteVideo key={url} url={url} />
          ) : (
            <PatchNoteLink url={url}>{url}</PatchNoteLink>
          )}
          {part.slice(url.length)}
        </span>
      );
    }

    return part;
  });
}

export default function PatchNotesWindow() {
  const [data, setData] = useState<PatchNotesData>(() => readNotes());

  useEffect(() => {
    const applyExtraData = (event: Event) => {
      setData(parseNotes((event as CustomEvent).detail));
    };
    window.addEventListener("btui-window-extra-data", applyExtraData);
    return () =>
      window.removeEventListener("btui-window-extra-data", applyExtraData);
  }, []);

  return (
    <BTUIWindow
      width={SIZE.Width}
      height={SIZE.Height}
      type={WindowType.PatchNotes}
      showCornerIcons
      containerClassName="bg-transparent"
    >
      <div
        className="nine-slice-frame relative flex flex-col select-none text-white"
        style={
          {
            width: SIZE.Width,
            height: SIZE.Height,
            "--nine-slice-border": `${FRAME_BORDER}px`,
          } as CSSProperties
        }
      >
        <div className="relative flex h-[34px] shrink-0 items-center justify-center px-3">
          <div className="pointer-events-none absolute inset-0 flex items-center justify-center">
            <div className="ysabeauBold text-lg text-white outlineText">
              Patch Notes
            </div>
          </div>
        </div>

        <div className="min-h-0 flex-1 space-y-[4px] overflow-y-auto overflow-x-hidden px-[6px] py-[4px] text-left">
          {data.notes.length === 0 ? (
            <div className="flex h-full items-center justify-center text-[13px] text-[#bba987]">
              No patch notes to show.
            </div>
          ) : (
            data.notes.map((line, index) => {
              if (line === "") {
                return <div key={index} className="h-[8px]" />;
              }
              const header = line.match(/^\*\*(.+)\*\*$/);
              if (header) {
                return (
                  <BTText key={index} as="div" size="text-lg" bold>
                    {renderPatchNoteText(header[1], data.channels)}
                  </BTText>
                );
              }
              return (
                <BTText key={index} as="div" size="text-base">
                  {renderPatchNoteText(line, data.channels)}
                </BTText>
              );
            })
          )}
        </div>
      </div>
    </BTUIWindow>
  );
}
