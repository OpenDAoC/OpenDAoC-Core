import { CSSProperties, useEffect, useState } from "react";

import BTUIWindow from "../components/BTUIWindow";
import { BTText } from "../design-system";
import { WindowType } from "../../util";
import { isBTUIRuntime } from "../../http/http";
import { readWindowExtraData } from "../windowExtraData";
import "../shared.css";

const SIZE = {
  Width: 600,
  Height: 700,
};
const FRAME_BORDER = 8;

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

// A launcher host — Electron or an in-game CEF surface — is opened with real
// window data behind it, so it never falls back to the mock. An in-game surface
// has no `window.blackthorn`, so `isTauri` alone would mock it out.
function canUseMockData() {
  const search = new URLSearchParams(window.location.search);
  return search.get("mock") === "1" || (!isBTUIRuntime && import.meta.env.DEV);
}

// Pulls the notes array out of a window extra-data payload of the shape
// {"PatchNotes":["line","line",...]}, tolerating a missing/malformed payload.
function parseNotes(source: any): string[] {
  const notes = source?.PatchNotes ?? source?.patchNotes;
  if (!Array.isArray(notes)) {
    return [];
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

  return sections
    .reverse()
    .flatMap((section, index) => (index === 0 ? section : ["", ...section]));
}

function readNotes(): string[] {
  if (canUseMockData()) {
    return MOCK_NOTES;
  }

  return parseNotes(readWindowExtraData());
}

export default function PatchNotesWindow() {
  const [notes, setNotes] = useState<string[]>(() => readNotes());

  useEffect(() => {
    const applyExtraData = (event: Event) => {
      setNotes(parseNotes((event as CustomEvent).detail));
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
          {notes.length === 0 ? (
            <div className="flex h-full items-center justify-center text-[13px] text-[#bba987]">
              No patch notes to show.
            </div>
          ) : (
            notes.map((line, index) => {
              if (line === "") {
                return <div key={index} className="h-[8px]" />;
              }
              const header = line.match(/^\*\*(.+)\*\*$/);
              if (header) {
                return (
                  <BTText key={index} as="div" size="text-lg" bold>
                    {header[1]}
                  </BTText>
                );
              }
              return (
                <BTText key={index} as="div" size="text-base">
                  {line}
                </BTText>
              );
            })
          )}
        </div>
      </div>
    </BTUIWindow>
  );
}
