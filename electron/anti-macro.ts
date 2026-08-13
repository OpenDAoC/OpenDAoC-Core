import { spawn, type ChildProcess } from "node:child_process";
import { createInterface } from "node:readline";
import { legacyFetch } from "./legacy-fetch.ts";

export interface InjectedInputEvent {
  type: "injected-input";
  eventKind: "keyboard" | "mouse";
  detectedAtMs: number;
  summaryLine: string;
  keyName: string | null;
  keyDirection: "up" | "down" | null;
}
interface ActiveAlert {
  messageId: string;
  startedAtMs: number;
  totalEvents: number;
  activityLog: string;
}
const WEBHOOK =
  "https://discord.com/api/webhooks/1518521806154104852/AjOSK5JTdkgN677COc4hz_0wkEvaEHjvZrllHClAYSJwyW4mEWmNpB4c1LVIR23GjJ54";
const active = new Map<string, ActiveAlert>();

export function parseAntiMacroLine(
  line: string,
): InjectedInputEvent | { type: string; [key: string]: unknown } {
  const value = JSON.parse(line) as Record<string, unknown>;
  if (typeof value.type !== "string")
    throw new Error("Anti-macro helper message has no type.");
  if (value.type === "injected-input") {
    if (
      (value.eventKind !== "keyboard" && value.eventKind !== "mouse") ||
      typeof value.detectedAtMs !== "number" ||
      !Number.isFinite(value.detectedAtMs) ||
      typeof value.summaryLine !== "string" ||
      (value.keyDirection !== null &&
        value.keyDirection !== "up" &&
        value.keyDirection !== "down") ||
      (value.keyName !== null && typeof value.keyName !== "string")
    )
      throw new Error("Anti-macro injected-input message is malformed.");
  }
  return value as unknown as InjectedInputEvent;
}

function timeline(events: InjectedInputEvent[]): string {
  return events
    .map((event, index) => {
      const time = new Date(event.detectedAtMs).toLocaleTimeString([], {
        hour12: false,
        fractionalSecondDigits: 3,
      });
      const delta = index
        ? ` +${event.detectedAtMs - events[index - 1].detectedAtMs}ms`
        : "";
      return `${event.summaryLine} at ${time}${delta}`;
    })
    .join("\n")
    .slice(-1024);
}

export class AntiMacroSupervisor {
  private child?: ChildProcess;
  private timer?: NodeJS.Timeout;
  private events: InjectedInputEvent[] = [];
  private account = "<unknown>";
  private token = "";
  private pid = 0;

  start(helperPath: string, pid: number, account: string, token: string): void {
    this.stop();
    this.pid = pid;
    this.account = account.trim() || "<unknown>";
    this.token = token.trim();
    this.child = spawn(process.execPath, [helperPath, String(pid)], {
      env: { ...process.env, ELECTRON_RUN_AS_NODE: "1" },
      stdio: ["ignore", "pipe", "pipe"],
      windowsHide: true,
    });
    const lines = createInterface({ input: this.child.stdout! });
    lines.on("line", (line) => {
      try {
        const value = parseAntiMacroLine(line);
        if (value.type === "injected-input")
          this.enqueue(value as InjectedInputEvent);
        else if (value.type === "error")
          console.error("Anti-macro helper", value);
      } catch (error) {
        console.warn("Invalid anti-macro helper output", error);
      }
    });
    this.child.stderr?.on("data", (data) =>
      console.warn("Anti-macro helper stderr", String(data).trim()),
    );
  }

  stop(): void {
    this.child?.kill();
    this.child = undefined;
    if (this.timer) clearTimeout(this.timer);
    this.timer = undefined;
    this.events = [];
  }

  private enqueue(event: InjectedInputEvent): void {
    this.events.push(event);
    this.timer ??= setTimeout(() => void this.flush(), 30_000);
  }

  private async flush(): Promise<void> {
    this.timer = undefined;
    const events = this.events.splice(0);
    if (!events.length) return;
    let character: Record<string, unknown> | undefined;
    if (this.token) {
      const base = (
        process.env.VITE_SERVER_API_URL ||
        process.env.BT_SERVER_API_URL ||
        "https://game-prod.blackthorn-daoc.com/api"
      ).replace(/\/$/, "");
      try {
        const response = await legacyFetch(
          `${base}/account/current-character`,
          {
            headers: { BT: this.token },
          },
        );
        if (response.ok)
          character = (await response.json()) as Record<string, unknown>;
      } catch {}
    }
    const previous = active.get(this.account);
    const startedAtMs = previous?.startedAtMs ?? events[0].detectedAtMs;
    const totalEvents = (previous?.totalEvents ?? 0) + events.length;
    const activityLog =
      `${previous?.activityLog ? `${previous.activityLog}\n\n` : ""}${timeline(events)}`.slice(
        -1024,
      );
    const online = character?.isOnline === true;
    const fields = [
      { name: "Account", value: this.account, inline: true },
      {
        name: "Character",
        value: online
          ? String(character?.characterName ?? "Online (name unavailable)")
          : "Offline / no active character",
        inline: true,
      },
      {
        name: "Process",
        value: `game1127.dll (PID ${this.pid})`,
        inline: true,
      },
      {
        name: "Zone",
        value: online
          ? `${character?.zoneName ?? "Zone"}${character?.zoneId != null ? ` (${character.zoneId})` : ""}`
          : "Offline",
        inline: true,
      },
      {
        name: "Level / Class",
        value: online
          ? `Level ${character?.level ?? "?"} / ${character?.className ?? "Unavailable"}`
          : "Unavailable",
        inline: true,
      },
      {
        name: "Started",
        value: `<t:${Math.floor(startedAtMs / 1000)}:f>`,
        inline: true,
      },
      { name: "Capture Window", value: "30 seconds", inline: true },
      { name: "Injected Events", value: String(totalEvents), inline: true },
      { name: "Observed Activity", value: activityLog, inline: false },
    ];
    const body = {
      username: "Macro-Detection",
      embeds: [
        {
          title: "Macro Detection",
          description: `Injected ${events[0].eventKind} input burst detected while **DAoC** was focused.`,
          color: 15158332,
          fields,
        },
      ],
    };
    let messageId = previous?.messageId;
    if (messageId) {
      const edited = await legacyFetch(`${WEBHOOK}/messages/${messageId}`, {
        method: "PATCH",
        headers: { "content-type": "application/json" },
        body: JSON.stringify(body),
      }).catch(() => undefined);
      if (!edited?.ok) messageId = undefined;
    }
    if (!messageId) {
      const created = await legacyFetch(`${WEBHOOK}?wait=true`, {
        method: "POST",
        headers: { "content-type": "application/json" },
        body: JSON.stringify(body),
      });
      if (created.ok)
        messageId = String(((await created.json()) as { id: string }).id);
      else
        await legacyFetch(WEBHOOK, {
          method: "POST",
          headers: { "content-type": "application/json" },
          body: JSON.stringify(body),
        }).catch(() => undefined);
    }
    if (messageId)
      active.set(this.account, {
        messageId,
        startedAtMs,
        totalEvents,
        activityLog,
      });
  }
}
