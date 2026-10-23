import type {
  CSSProperties,
  KeyboardEvent as ReactKeyboardEvent,
  PointerEvent as ReactPointerEvent,
  ReactNode,
} from "react";
import { useEffect, useRef, useState } from "react";
import {
  FaCompress,
  FaExpand,
  FaGear,
  FaPause,
  FaPlay,
  FaVolumeLow,
  FaVolumeHigh,
  FaVolumeXmark,
} from "react-icons/fa6";

import BTUIWindow from "../components/BTUIWindow";
import { BTText } from "../design-system";
import { WindowType } from "../../util";
import { isBTUIRuntime } from "../../http/http";
import { openExternal } from "../../runtime";
import { readWindowExtraData } from "../windowExtraData";
import "../shared.css";

const SIZE = {
  Width: 720,
  Height: 760,
};
const FRAME_BORDER = 9;

const MOCK_NOTES = [
  "Patch 1.42",
  "",
  "**Beta Patch 186**",
  "- Added the Patch Notes window.",
  "https://cdn.discordapp.com/attachments/1128037783391449098/1563121669009182741/Screen_Recording_2026-10-23_102644.mp4?ex=6adc79ff&is=6adb287f&hm=75106029176e177c3834604be872eb579d97c1d817bf24b745106942a8edfcd4&",
  "https://cdn.discordapp.com/attachments/1128037783391449098/1563121713179398164/image.png?ex=6adc7a09&is=6adb2889&hm=61d5a6fce2b5567b0d976230faa4ea829d78eb1e4d5390d2b07bb1c85ae3d2aa&",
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

interface PatchNoteAttachment {
  kind: "image" | "video";
  name: string;
  url: string;
  consumedLines: number;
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
  /(<t:-?\d+(?::[tTdDfFR])?>|&lt;t:-?\d+(?::[tTdDfFR])?&gt;|<#\d+>|&lt;#\d+&gt;|https?:\/\/[^\s<>]+|\*\*[^*]+\*\*|~~[^~]+~~|__[^_]+__|`[^`]+`|\*[^*]+\*|_[^_]+_)/g;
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

function cleanUrl(value: string) {
  return value.replace(/[.,!?;:]+$/, "");
}

function getExtension(value: string) {
  const path = value.split(/[?#]/, 1)[0];
  return path.match(/\.([a-z0-9]+)$/i)?.[1].toLowerCase() ?? "";
}

function getMediaKind(
  name: string,
  url: string,
): PatchNoteAttachment["kind"] | null {
  const extension = getExtension(name) || getExtension(url);
  if (/^(?:png|jpe?g|gif|webp|avif|bmp|svg)$/i.test(extension)) {
    return "image";
  }
  if (/^(?:mp4|webm|mov|m4v)$/i.test(extension)) {
    return "video";
  }
  return null;
}

function isAttachmentName(value: string) {
  return /^.+\.(?:png|jpe?g|gif|webp|avif|bmp|svg|mp4|webm|mov|m4v)$/i.test(
    value.trim(),
  );
}

function parseAttachmentAt(
  lines: string[],
  index: number,
): PatchNoteAttachment | null {
  const line = lines[index].trim();
  const labelled = line.match(
    /^(.+?\.(?:png|jpe?g|gif|webp|avif|bmp|svg|mp4|webm|mov|m4v)):\s*(.*)$/i,
  );

  if (labelled) {
    const name = labelled[1].trim();
    const inlineUrl = cleanUrl(labelled[2].trim());
    const nextLine = lines[index + 1]?.trim() ?? "";
    const nextUrl = /^https?:\/\/\S+$/i.test(nextLine)
      ? cleanUrl(nextLine)
      : "";
    const url = inlineUrl || nextUrl;
    const kind = url ? getMediaKind(name, url) : null;
    if (kind && url) {
      return {
        kind,
        name,
        url,
        consumedLines: inlineUrl ? 1 : 2,
      };
    }
  }

  if (/^https?:\/\/\S+$/i.test(line)) {
    const url = cleanUrl(line);
    const kind = getMediaKind("", url);
    if (kind) {
      return {
        kind,
        name: url.split("/").pop() || "Attachment",
        url,
        consumedLines: 1,
      };
    }
  }

  // Discord's CDN URLs can omit the original extension. The filename line
  // above is therefore the authoritative type signal for signed attachments.
  // Keep this guard separate so ordinary prose ending in "image.png:" does
  // not accidentally consume a following URL.
  if (isAttachmentName(line.replace(/:$/, ""))) {
    const nextLine = lines[index + 1]?.trim() ?? "";
    if (/^https?:\/\/\S+$/i.test(nextLine)) {
      const name = line.replace(/:$/, "").trim();
      const url = cleanUrl(nextLine);
      const kind = getMediaKind(name, url);
      if (kind) {
        return { kind, name, url, consumedLines: 2 };
      }
    }
  }

  return null;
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
      className="cursor-pointer break-all text-[#c8d5e6] underline decoration-[#687b94] underline-offset-2 hover:text-white"
    >
      {children}
    </a>
  );
}

function AttachmentFallback({ name, url }: { name: string; url: string }) {
  return (
    <div className="bt-border flex items-center justify-between gap-3 bg-black/35 px-3 py-2 text-[13px] text-neutral-300">
      <span className="min-w-0 truncate">{name}</span>
      <PatchNoteLink url={url}>Open original</PatchNoteLink>
    </div>
  );
}

function PatchNoteImage({ name, url }: { name: string; url: string }) {
  const [failed, setFailed] = useState(false);

  if (failed) {
    return <AttachmentFallback name={name} url={url} />;
  }

  return (
    <img
      src={url}
      alt={name}
      loading="lazy"
      decoding="async"
      className="mx-auto block max-h-[370px] max-w-full object-contain"
      onError={() => setFailed(true)}
    />
  );
}

function formatMediaTime(value: number) {
  if (!Number.isFinite(value) || value < 0) return "0:00";
  const totalSeconds = Math.floor(value);
  const minutes = Math.floor(totalSeconds / 60);
  const seconds = String(totalSeconds % 60).padStart(2, "0");
  return `${minutes}:${seconds}`;
}

function PatchNoteVideo({ name, url }: { name: string; url: string }) {
  const videoRef = useRef<HTMLVideoElement>(null);
  const playerRef = useRef<HTMLDivElement>(null);
  const seekBarRef = useRef<HTMLDivElement>(null);
  const [failed, setFailed] = useState(false);
  const [paused, setPaused] = useState(true);
  const [muted, setMuted] = useState(false);
  const [volume, setVolume] = useState(1);
  const [duration, setDuration] = useState(0);
  const [currentTime, setCurrentTime] = useState(0);
  const [isSeeking, setIsSeeking] = useState(false);
  const [isFullscreen, setIsFullscreen] = useState(false);
  const [showSettings, setShowSettings] = useState(false);
  const [playbackRate, setPlaybackRate] = useState(1);
  const durationRef = useRef(0);

  const syncMediaState = (video: HTMLVideoElement) => {
    const mediaDuration = video.duration;
    let seekableDuration = 0;
    try {
      if (video.seekable.length > 0) {
        seekableDuration = video.seekable.end(video.seekable.length - 1);
      }
    } catch {
      // Some embedded Chromium media implementations can expose seekable
      // while its range is still being populated.
    }

    const nextDuration =
      Number.isFinite(mediaDuration) && mediaDuration > 0
        ? mediaDuration
        : Number.isFinite(seekableDuration) && seekableDuration > 0
          ? seekableDuration
          : 0;
    if (nextDuration > 0) {
      durationRef.current = nextDuration;
      setDuration(nextDuration);
    }

    if (Number.isFinite(video.currentTime)) {
      setCurrentTime(video.currentTime);
    }
  };

  const togglePlayback = () => {
    const video = videoRef.current;
    if (!video) return;
    syncMediaState(video);
    if (video.paused) {
      void video.play().catch(() => setFailed(true));
    } else {
      video.pause();
    }
  };

  const toggleMuted = () => {
    const video = videoRef.current;
    if (!video) return;
    video.muted = !video.muted;
    setMuted(video.muted);
  };

  const changeVolume = (value: string) => {
    const video = videoRef.current;
    if (!video) return;
    const nextVolume = Math.max(0, Math.min(1, Number(value)));
    if (!Number.isFinite(nextVolume)) return;
    video.volume = nextVolume;
    video.muted = nextVolume === 0;
    setVolume(nextVolume);
    setMuted(video.muted);
  };

  const seekToTime = (time: number) => {
    const video = videoRef.current;
    const mediaDuration = durationRef.current || duration;
    if (!video || !mediaDuration || !Number.isFinite(time)) return;
    const nextTime = Math.max(0, Math.min(mediaDuration, time));
    video.currentTime = nextTime;
    setCurrentTime(nextTime);
  };

  const seekFromPointer = (clientX: number) => {
    const seekBar = seekBarRef.current;
    const mediaDuration = durationRef.current || duration;
    if (!seekBar || !mediaDuration) return;
    const bounds = seekBar.getBoundingClientRect();
    if (!bounds.width) return;
    seekToTime(((clientX - bounds.left) / bounds.width) * mediaDuration);
  };

  const handleSeekPointerDown = (event: ReactPointerEvent<HTMLDivElement>) => {
    const video = videoRef.current;
    if (!video) return;
    syncMediaState(video);
    if (!(durationRef.current || duration)) return;
    event.preventDefault();
    event.stopPropagation();
    event.currentTarget.setPointerCapture(event.pointerId);
    setIsSeeking(true);
    seekFromPointer(event.clientX);
  };

  const handleSeekPointerMove = (event: ReactPointerEvent<HTMLDivElement>) => {
    if (!isSeeking) return;
    event.preventDefault();
    seekFromPointer(event.clientX);
  };

  const handleSeekPointerUp = (event: ReactPointerEvent<HTMLDivElement>) => {
    if (event.currentTarget.hasPointerCapture(event.pointerId)) {
      event.currentTarget.releasePointerCapture(event.pointerId);
    }
    setIsSeeking(false);
  };

  const handleSeekKeyDown = (event: ReactKeyboardEvent<HTMLDivElement>) => {
    const mediaDuration = durationRef.current || duration;
    if (!mediaDuration) return;
    if (event.key === "ArrowLeft") {
      event.preventDefault();
      seekToTime(currentTime - 5);
    } else if (event.key === "ArrowRight") {
      event.preventDefault();
      seekToTime(currentTime + 5);
    } else if (event.key === "Home") {
      event.preventDefault();
      seekToTime(0);
    } else if (event.key === "End") {
      event.preventDefault();
      seekToTime(mediaDuration);
    }
  };

  const toggleFullscreen = () => {
    const player = playerRef.current;
    if (!player) return;
    if (document.fullscreenElement === player) {
      void document.exitFullscreen();
    } else {
      void player.requestFullscreen?.();
    }
  };

  const changePlaybackRate = (rate: number) => {
    const video = videoRef.current;
    if (!video) return;
    video.playbackRate = rate;
    setPlaybackRate(rate);
    setShowSettings(false);
  };

  useEffect(() => {
    const handleFullscreenChange = () => {
      setIsFullscreen(document.fullscreenElement === playerRef.current);
    };
    document.addEventListener("fullscreenchange", handleFullscreenChange);
    return () =>
      document.removeEventListener("fullscreenchange", handleFullscreenChange);
  }, []);

  useEffect(() => {
    if (paused || isSeeking) return;
    let frame = 0;
    const updateProgress = () => {
      const video = videoRef.current;
      if (!video || video.paused) return;
      setCurrentTime(video.currentTime);
      frame = requestAnimationFrame(updateProgress);
    };
    frame = requestAnimationFrame(updateProgress);
    return () => cancelAnimationFrame(frame);
  }, [isSeeking, paused]);

  if (failed) {
    return <AttachmentFallback name={name} url={url} />;
  }

  return (
    <figure className="bt-border overflow-hidden bg-[#171819] shadow-[0_5px_14px_rgba(0,0,0,0.35)]">
      <div
        ref={playerRef}
        className={`patch-notes-youtube-player group relative overflow-hidden bg-black ${
          isFullscreen ? "is-fullscreen" : "aspect-video"
        }`}
      >
        <video
          ref={videoRef}
          src={url}
          playsInline
          preload="metadata"
          aria-label="Patch note video"
          className="block h-full w-full cursor-pointer bg-black object-contain"
          onClick={togglePlayback}
          onDoubleClick={toggleFullscreen}
          onError={() => setFailed(true)}
          onLoadedMetadata={(event) => syncMediaState(event.currentTarget)}
          onDurationChange={(event) => syncMediaState(event.currentTarget)}
          onLoadedData={(event) => syncMediaState(event.currentTarget)}
          onCanPlay={(event) => syncMediaState(event.currentTarget)}
          onProgress={(event) => syncMediaState(event.currentTarget)}
          onTimeUpdate={(event) =>
            setCurrentTime(event.currentTarget.currentTime)
          }
          onPlay={() => setPaused(false)}
          onPause={() => setPaused(true)}
        />

        {paused && (
          <button
            type="button"
            aria-label="Play video"
            onClick={togglePlayback}
            className="absolute left-1/2 top-1/2 flex h-16 w-16 -translate-x-1/2 -translate-y-1/2 items-center justify-center rounded-full bg-black/75 text-white shadow-[0_2px_12px_rgba(0,0,0,0.6)] transition-colors hover:bg-black/95"
          >
            <FaPlay aria-hidden="true" className="ml-1 text-xl" />
          </button>
        )}

        <div
          className={`absolute inset-x-0 bottom-0 bg-gradient-to-t from-black/95 via-black/75 to-transparent px-3 pb-2 pt-10 transition-opacity duration-150 ${
            paused || showSettings
              ? "opacity-100"
              : "opacity-0 group-hover:opacity-100"
          }`}
        >
          <div
            ref={seekBarRef}
            role="slider"
            tabIndex={0}
            aria-label="Video progress"
            aria-valuemin={0}
            aria-valuemax={duration}
            aria-valuenow={Math.min(currentTime, duration || 0)}
            aria-valuetext={`${formatMediaTime(currentTime)} of ${formatMediaTime(duration)}`}
            className={`patch-notes-youtube-scrubber ${isSeeking ? "is-seeking" : ""}`}
            onPointerDown={handleSeekPointerDown}
            onPointerMove={handleSeekPointerMove}
            onPointerUp={handleSeekPointerUp}
            onPointerCancel={handleSeekPointerUp}
            onKeyDown={handleSeekKeyDown}
          >
            <span className="patch-notes-youtube-scrubber-track" />
            <span
              className="patch-notes-youtube-scrubber-progress"
              style={{
                width: `${
                  duration ? Math.min(100, (currentTime / duration) * 100) : 0
                }%`,
              }}
            />
            <span
              className="patch-notes-youtube-scrubber-thumb"
              style={{
                left: `${
                  duration ? Math.min(100, (currentTime / duration) * 100) : 0
                }%`,
              }}
            />
          </div>
          <div className="flex h-8 items-center gap-1 text-[12px] text-white">
            <button
              type="button"
              aria-label={paused ? "Play video" : "Pause video"}
              title={paused ? "Play" : "Pause"}
              onClick={togglePlayback}
              className="youtube-player-control"
            >
              {paused ? (
                <FaPlay aria-hidden="true" />
              ) : (
                <FaPause aria-hidden="true" />
              )}
            </button>
            <div className="group/volume flex items-center">
              <button
                type="button"
                aria-label={muted ? "Unmute video" : "Mute video"}
                title={muted ? "Unmute" : "Mute"}
                onClick={toggleMuted}
                className="youtube-player-control"
              >
                {muted || volume === 0 ? (
                  <FaVolumeXmark aria-hidden="true" />
                ) : volume < 0.5 ? (
                  <FaVolumeLow aria-hidden="true" />
                ) : (
                  <FaVolumeHigh aria-hidden="true" />
                )}
              </button>
              <input
                type="range"
                min={0}
                max={1}
                step={0.05}
                value={muted ? 0 : volume}
                aria-label="Video volume"
                onChange={(event) => changeVolume(event.currentTarget.value)}
                className="patch-notes-youtube-volume w-0 opacity-0 transition-all duration-150 group-hover/volume:ml-1 group-hover/volume:w-[64px] group-hover/volume:opacity-100"
              />
            </div>
            <span className="ml-1 min-w-[76px] tabular-nums text-[12px] text-white/90">
              {formatMediaTime(currentTime)} / {formatMediaTime(duration)}
            </span>
            <span className="flex-1" />
            <button
              type="button"
              aria-label="Video settings"
              title="Settings"
              onClick={() => setShowSettings((visible) => !visible)}
              className="youtube-player-control"
            >
              <FaGear aria-hidden="true" />
            </button>
            <button
              type="button"
              aria-label={isFullscreen ? "Exit fullscreen" : "Fullscreen video"}
              title={isFullscreen ? "Exit fullscreen" : "Fullscreen"}
              onClick={toggleFullscreen}
              className="youtube-player-control"
            >
              {isFullscreen ? (
                <FaCompress aria-hidden="true" />
              ) : (
                <FaExpand aria-hidden="true" />
              )}
            </button>
          </div>

          {showSettings && (
            <div className="absolute bottom-[50px] right-3 z-10 w-[170px] bg-[#212121] p-2 text-[12px] text-white shadow-[0_4px_18px_rgba(0,0,0,0.75)]">
              <div className="border-b border-white/10 px-2 pb-2 text-[11px] uppercase tracking-[0.08em] text-white/60">
                Playback speed
              </div>
              <div className="pt-1">
                {[0.5, 1, 1.5, 2].map((rate) => (
                  <button
                    key={rate}
                    type="button"
                    className="flex w-full items-center justify-between px-2 py-1.5 text-left text-white/90 hover:bg-white/10 hover:text-white"
                    onClick={() => changePlaybackRate(rate)}
                  >
                    <span>{rate === 1 ? "Normal" : `${rate}×`}</span>
                    {playbackRate === rate ? <span>✓</span> : null}
                  </button>
                ))}
              </div>
            </div>
          )}
        </div>
      </div>
    </figure>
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
        <span key={index} title={part} className="text-[#b5c3d2]">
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
        <span key={index} aria-label={part} className="text-[#b5c3d2]">
          {label}
        </span>
      );
    }

    if (/^https?:\/\//.test(part)) {
      const url = cleanUrl(part);
      const mediaKind = getMediaKind("", url);
      if (mediaKind === "video") {
        return (
          <span key={index}>
            <PatchNoteVideo
              name={url.split("/").pop()?.split(/[?#]/, 1)[0] || "Video"}
              url={url}
            />
            {part.slice(url.length)}
          </span>
        );
      }
      return (
        <span key={index}>
          <PatchNoteLink url={url}>{url}</PatchNoteLink>
          {part.slice(url.length)}
        </span>
      );
    }

    const bold = part.match(/^\*\*(.+)\*\*$/);
    if (bold) return <strong key={index}>{bold[1]}</strong>;
    const strike = part.match(/^~~(.+)~~$/);
    if (strike) return <s key={index}>{strike[1]}</s>;
    const underline = part.match(/^__(.+)__$/);
    if (underline) return <u key={index}>{underline[1]}</u>;
    const code = part.match(/^`(.+)`$/);
    if (code)
      return (
        <code
          key={index}
          className="bg-black/45 px-1 font-mono text-[12px] text-[#d5c69d]"
        >
          {code[1]}
        </code>
      );
    const italic = part.match(/^(?:\*|_)(.+)(?:\*|_)$/);
    if (italic) return <em key={index}>{italic[1]}</em>;

    return part;
  });
}

function renderPatchNoteLines(
  lines: string[],
  channels: Record<string, PatchNoteChannel>,
) {
  const rendered: ReactNode[] = [];

  for (let index = 0; index < lines.length; index += 1) {
    const line = lines[index];
    if (line === "") {
      rendered.push(<div key={`space-${index}`} className="h-2" />);
      continue;
    }

    const attachment = parseAttachmentAt(lines, index);
    if (attachment) {
      const Attachment =
        attachment.kind === "image" ? PatchNoteImage : PatchNoteVideo;
      rendered.push(
        <div key={`attachment-${index}`} className="my-2">
          <Attachment name={attachment.name} url={attachment.url} />
        </div>,
      );
      index += attachment.consumedLines - 1;
      continue;
    }

    const header = line.match(/^\*\*(.+)\*\*$/);
    if (header) {
      rendered.push(
        <div
          key={`header-${index}`}
          className="mt-3 border-b border-white/15 pb-1 first:mt-0"
        >
          <BTText as="div" size="text-lg" bold>
            {renderPatchNoteText(header[1], channels)}
          </BTText>
        </div>,
      );
      continue;
    }

    const bullet = line.match(/^\s*[-*]\s+(.+)$/);
    rendered.push(
      <div
        key={`line-${index}`}
        className="flex items-start gap-2 py-[2px] text-left leading-[1.35]"
      >
        {bullet ? (
          <span className="mt-[2px] shrink-0 text-[#9eabb9]">•</span>
        ) : null}
        <BTText as="div" size="text-base" className="min-w-0 break-words">
          {renderPatchNoteText(bullet?.[1] ?? line, channels)}
        </BTText>
      </div>,
    );
  }

  return rendered;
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
        <div className="relative flex h-[48px] shrink-0 items-center justify-center border-b border-white/10 px-4">
          <div className="pointer-events-none absolute inset-0 flex flex-col items-center justify-center">
            <div className="ysabeauBold text-xl text-white outlineText">
              Patch Notes
            </div>
            <div className="mt-[-2px] text-[11px] uppercase tracking-[0.22em] text-neutral-400">
              Blackthorn updates
            </div>
          </div>
        </div>

        <div className="custom-scrollbar min-h-0 flex-1 overflow-y-auto overflow-x-hidden bg-black/25 px-[14px] py-[10px]">
          {data.notes.length === 0 ? (
            <div className="flex h-full items-center justify-center text-[13px] text-neutral-400">
              No patch notes to show.
            </div>
          ) : (
            <div className="space-y-1">
              {renderPatchNoteLines(data.notes, data.channels)}
            </div>
          )}
        </div>
      </div>
    </BTUIWindow>
  );
}
