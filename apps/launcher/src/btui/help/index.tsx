import "./../shared.css";
import "./help.css";
import { QUEST_TRACKER_WINDOW, setQuestTrackerOpen } from "../api/questTracker";
import {
  useEffect,
  useMemo,
  useRef,
  useState,
  type CSSProperties,
} from "react";
import { useQuery } from "@tanstack/react-query";
import { WindowType } from "../../util";
import { isCefInGame, isTauri } from "../../http/http";
import { signalRService } from "../../services/signalRService";
import {
  getCefWindowRoute,
  hideWindow,
  openWindow,
} from "../../websockets/handlers/OpenWindowHandler";
import { invoke } from "../../runtime";
import { useListen } from "../../hooks/useListen";
import { getAvailableCommands } from "../api/commands";
import { BTSearchField, BTWindowShell } from "../design-system";
import {
  COMMAND_GROUPS,
  FAQ,
  FEATURES,
  TIPS,
  FIRST_STEPS,
  HELP_IMAGES,
  RULE_SECTIONS,
  type HelpCommand,
  type HelpFeature,
} from "./helpContent";

const SIZE = { Width: 920, Height: 640 };

type Section = "welcome" | "features" | "tips" | "commands" | "rules";

const SECTIONS: { value: Section; label: string; hint: string }[] = [
  { value: "welcome", label: "Welcome", hint: "Start here" },
  { value: "features", label: "Features", hint: "What makes Blackthorn" },
  { value: "tips", label: "Tips & FAQ", hint: "Good to know" },
  { value: "commands", label: "Commands", hint: "Slash commands" },
  { value: "rules", label: "Server Rules", hint: "Play fair" },
];

const readInitialSection = (): Section => {
  try {
    const value = new URLSearchParams(window.location.search).get("section");
    return SECTIONS.some((section) => section.value === value)
      ? (value as Section)
      : "welcome";
  } catch {
    return "welcome";
  }
};

declare global {
  interface Window {
    /** Set by the in-game host: the manifest keys of the windows on screen. */
    __btuiVisibleWindows?: string[];
  }
}

/**
 * The windows on screen, as the host reports them: manifest keys in game,
 * window names ("Map") from the desktop companion. Both arrive as the
 * `btui-visible-windows` event whenever the list changes.
 */
function useVisibleWindows() {
  const [visible, setVisible] = useState<readonly string[]>(
    () => (isCefInGame && window.__btuiVisibleWindows) || [],
  );
  useEffect(() => {
    if (!isTauri || isCefInGame) return;
    let cancelled = false;
    invoke<string[]>("get_visible_btui_windows")
      .then((names) => {
        if (!cancelled && Array.isArray(names)) setVisible(names);
      })
      .catch(() => {});
    return () => {
      cancelled = true;
    };
  }, []);
  useListen("btui-visible-windows", (event: { payload?: unknown }) => {
    if (Array.isArray(event?.payload)) setVisible(event.payload as string[]);
  });
  return (windowName: string) =>
    visible.includes(windowName) ||
    visible.includes(getCefWindowRoute(windowName)?.definition.key ?? "");
}

function useRunCommand() {
  const isUp = useVisibleWindows();
  // The in-game window has no desktop bridge, so `isTauri` alone would turn
  // every button there into a no-op.
  const live = isTauri || isCefInGame;
  const run = (command: string, windowName?: string) => {
    if (!live) return;
    if (windowName && isUp(windowName)) {
      void hideWindow(windowName);
      if (windowName === QUEST_TRACKER_WINDOW) void setQuestTrackerOpen(false);
      return;
    }
    if (windowName) {
      if (windowName === QUEST_TRACKER_WINDOW) void setQuestTrackerOpen(true);
      // Open the window here, the way the BT menu does, rather than asking the
      // server to: forceShow raises it even when the player hid it earlier
      // (a hidden BT menu, say) instead of treating the click as a toggle.
      void openWindow({ WindowName: windowName }, undefined, {
        forceShow: true,
      }).catch(() => {});
      return;
    }
    void signalRService.sendCommandCenterCommand(command).catch(() => {});
  };
  const label = (windowName: string) => (isUp(windowName) ? "Hide" : "Open");
  return { run, label };
}

function CommandChip({
  command,
  onRun,
  label,
}: {
  command: HelpCommand;
  onRun: (command: string, windowName?: string) => void;
  label: (windowName: string) => string;
}) {
  return (
    <span className="help-chip" title={command.description}>
      <code>{command.command}</code>
      {command.window && (
        <button
          type="button"
          className="help-chip-open"
          onClick={() => onRun(command.command, command.window)}
        >
          {label(command.window)}
        </button>
      )}
    </span>
  );
}

function Welcome({
  onNavigate,
  onRun,
  label,
}: {
  onNavigate: (section: Section, feature?: string) => void;
  onRun: (command: string, windowName?: string) => void;
  label: (windowName: string) => string;
}) {
  return (
    <div className="help-page">
      <div
        className="help-hero"
        style={{ backgroundImage: `url(${HELP_IMAGES.hero})` }}
      >
        <div className="help-hero-text">
          <span className="help-eyebrow">Dark Age of Camelot</span>
          <h1>Welcome to Blackthorn</h1>
          <p>
            Classic DAoC, kept true to its spirit, with modern tools around it.
            This guide covers what is new, the commands worth knowing and the
            rules of the realm.
          </p>
        </div>
      </div>

      <h2 className="help-heading">First steps</h2>
      <div className="help-steps">
        {FIRST_STEPS.map((step, index) => (
          <div key={step.title} className="help-step">
            <span className="help-step-number">{index + 1}</span>
            <div className="help-step-body">
              <h3>{step.title}</h3>
              <p>{step.body}</p>
              <CommandChip command={step.command} onRun={onRun} label={label} />
            </div>
          </div>
        ))}
      </div>

      <div className="help-heading-row">
        <h2 className="help-heading">Explore Blackthorn</h2>
        <button
          type="button"
          className="help-link"
          onClick={() => onNavigate("features")}
        >
          All features
        </button>
      </div>
      <div className="help-tiles">
        {FEATURES.slice(1, 5).map((feature) => (
          <button
            key={feature.id}
            type="button"
            className="help-tile"
            onClick={() => onNavigate("features", feature.id)}
          >
            <img src={feature.image} alt="" />
            <span className="help-tile-text">
              <strong>{feature.title}</strong>
              <span>{feature.tagline}</span>
            </span>
          </button>
        ))}
      </div>
    </div>
  );
}

function FeatureCard({
  feature,
  onRun,
  label,
}: {
  feature: HelpFeature;
  onRun: (command: string, windowName?: string) => void;
  label: (windowName: string) => string;
}) {
  return (
    <article className="help-feature" id={`help-feature-${feature.id}`}>
      <div
        className="help-feature-image"
        style={{ backgroundImage: `url(${feature.image})` }}
      />
      <div className="help-feature-body">
        <span className="help-eyebrow">{feature.tagline}</span>
        <h3>{feature.title}</h3>
        {feature.body.map((line) => (
          <p key={line}>{line}</p>
        ))}
        {feature.commands && (
          <div className="help-chips">
            {feature.commands.map((command) => (
              <CommandChip
                key={command.command}
                command={command}
                onRun={onRun}
                label={label}
              />
            ))}
          </div>
        )}
      </div>
    </article>
  );
}

function Features({
  focus,
  onRun,
  label,
}: {
  focus: string | null;
  onRun: (command: string, windowName?: string) => void;
  label: (windowName: string) => string;
}) {
  useEffect(() => {
    if (!focus) return;
    document
      .getElementById(`help-feature-${focus}`)
      ?.scrollIntoView({ block: "start" });
  }, [focus]);
  return (
    <div className="help-page">
      <header className="help-page-header">
        <h1>Blackthorn Features</h1>
        <p>What is different from the DAoC you remember.</p>
      </header>
      {FEATURES.map((feature) => (
        <FeatureCard
          key={feature.id}
          feature={feature}
          onRun={onRun}
          label={label}
        />
      ))}
    </div>
  );
}

function Commands({
  onRun,
  label,
}: {
  onRun: (command: string, windowName?: string) => void;
  label: (windowName: string) => string;
}) {
  const [query, setQuery] = useState("");
  const all = useQuery({
    queryKey: ["help-commands"],
    queryFn: getAvailableCommands,
    // Live in game too, where `isTauri` is false; the preview has no server.
    enabled: isTauri || isCefInGame,
    staleTime: 5 * 60 * 1000,
  });
  const needle = query.trim().toLowerCase().replace(/^\//, "");
  const matches = (command: string, description: string) =>
    !needle ||
    command.toLowerCase().includes(needle) ||
    description.toLowerCase().includes(needle);

  const groups = COMMAND_GROUPS.map((group) => ({
    ...group,
    commands: group.commands.filter((command) =>
      matches(command.command, command.description),
    ),
  })).filter((group) => group.commands.length > 0);

  const curated = useMemo(
    () =>
      new Set(
        COMMAND_GROUPS.flatMap((group) =>
          group.commands.map((command) => command.command.toLowerCase()),
        ),
      ),
    [],
  );
  // Every other command the server lets this player use, so the list is
  // complete rather than only the highlights above.
  const others = (all.data?.commands ?? [])
    .filter(
      (command) =>
        !curated.has(command.command.toLowerCase()) &&
        matches(command.command, command.description ?? ""),
    )
    .sort((left, right) => left.command.localeCompare(right.command));

  return (
    <div className="help-page">
      <header className="help-page-header">
        <h1>Commands</h1>
        <p>
          Type these in chat. Commands with an Open button can be opened from
          here.
        </p>
      </header>
      <BTSearchField
        containerClassName="help-search"
        placeholder="Search commands"
        value={query}
        onChange={(event) => setQuery(event.target.value)}
      />
      {groups.map((group) => (
        <section key={group.title} className="help-command-group">
          <h2 className="help-heading">{group.title}</h2>
          <div className="help-command-list">
            {group.commands.map((command) => (
              <div key={command.command} className="help-command-row">
                <code>{command.command}</code>
                <span>{command.description}</span>
                {command.window ? (
                  <button
                    type="button"
                    className="help-chip-open"
                    onClick={() => onRun(command.command, command.window)}
                  >
                    {label(command.window)}
                  </button>
                ) : (
                  <span />
                )}
              </div>
            ))}
          </div>
        </section>
      ))}
      {others.length > 0 && (
        <section className="help-command-group">
          <h2 className="help-heading">All other commands</h2>
          <div className="help-command-list">
            {others.map((command) => (
              <div key={command.command} className="help-command-row">
                <code>{command.command}</code>
                <span>{command.description}</span>
                <span />
              </div>
            ))}
          </div>
        </section>
      )}
      {groups.length === 0 && others.length === 0 && (
        <p className="help-empty">No command matches "{query}".</p>
      )}
      <p className="help-footnote">
        Open the command center with <code>/cmd</code> to browse every command
        with its usage.
      </p>
    </div>
  );
}

function Tips() {
  const [open, setOpen] = useState<number | null>(0);
  return (
    <div className="help-page">
      <header className="help-page-header">
        <h1>Tips & FAQ</h1>
        <p>Small things that make a big difference.</p>
      </header>
      <h2 className="help-heading">Handy tips</h2>
      <div className="help-tips">
        {TIPS.map((tip) => (
          <div key={tip.title} className="help-tip">
            <h3>{tip.title}</h3>
            <p>{tip.body}</p>
            {tip.command && <code>{tip.command}</code>}
          </div>
        ))}
      </div>
      <h2 className="help-heading">Questions</h2>
      <div className="help-faq">
        {FAQ.map((item, index) => (
          <div
            key={item.question}
            className={`help-faq-item${open === index ? " is-open" : ""}`}
          >
            <button
              type="button"
              className="help-faq-question"
              onClick={() => setOpen(open === index ? null : index)}
            >
              <span>{item.question}</span>
              <span aria-hidden>{open === index ? "−" : "+"}</span>
            </button>
            {open === index && <p>{item.answer}</p>}
          </div>
        ))}
      </div>
    </div>
  );
}

function Rules() {
  return (
    <div className="help-page">
      <div
        className="help-hero help-hero-small"
        style={{ backgroundImage: `url(${HELP_IMAGES.explore})` }}
      >
        <div className="help-hero-text">
          <span className="help-eyebrow">Before you begin</span>
          <h1>Server Rules</h1>
          <p>
            The rules posted on the Blackthorn website. Breaking them can get
            you banned.
          </p>
        </div>
      </div>
      {RULE_SECTIONS.map((section) => (
        <section key={section.title} className="help-rule-section">
          <h2 className="help-heading">{section.title}</h2>
          <p className="help-rule-subtitle">{section.subtitle}</p>
          <ol className="help-rule-list">
            {section.rules.map((rule) => (
              <li key={rule}>{rule}</li>
            ))}
          </ol>
        </section>
      ))}
      <p className="help-footnote">
        Need a GM? Use <code>/appeal</code> in game, or contact the team
        through the website and Discord.
      </p>
    </div>
  );
}

export function HelpGuide() {
  const [section, setSection] = useState<Section>(readInitialSection);
  const [focus, setFocus] = useState<string | null>(null);
  const scrollRef = useRef<HTMLDivElement>(null);
  const { run, label } = useRunCommand();

  const navigate = (next: Section, feature?: string) => {
    setSection(next);
    setFocus(feature ?? null);
    if (!feature) scrollRef.current?.scrollTo(0, 0);
  };

  return (
    <div
      className="help-window ysabeau nine-slice-frame"
      style={{ "--nine-slice-border": "9px" } as CSSProperties}
    >
      <nav className="help-nav">
        <div className="help-brand">
          <span className="help-eyebrow">Blackthorn</span>
          <strong>Player Guide</strong>
        </div>
        {SECTIONS.map((item) => (
          <button
            key={item.value}
            type="button"
            className={`help-nav-item${section === item.value ? " is-active" : ""}`}
            onClick={() => navigate(item.value)}
          >
            <span>{item.label}</span>
            <small>{item.hint}</small>
          </button>
        ))}
        <div className="help-nav-footer">
          <button
            type="button"
            className="help-link"
            onClick={() => run("/wiki", "Wiki")}
          >
            {label("Wiki") === "Hide" ? "Hide the wiki" : "Open the wiki"}
          </button>
          <span>Reopen this guide any time with /help</span>
        </div>
      </nav>
      <div className="help-content" ref={scrollRef}>
        {section === "welcome" && (
          <Welcome onNavigate={navigate} onRun={run} label={label} />
        )}
        {section === "features" && (
          <Features focus={focus} onRun={run} label={label} />
        )}
        {section === "tips" && <Tips />}
        {section === "commands" && <Commands onRun={run} label={label} />}
        {section === "rules" && <Rules />}
      </div>
    </div>
  );
}

export default function HelpWindow() {
  return (
    <BTWindowShell
      width={SIZE.Width}
      height={SIZE.Height}
      background="none"
      type={WindowType.Help}
      contentClassName="relative h-full w-full overflow-hidden p-0"
      stickyInputFocus
      showCornerIcons
    >
      <HelpGuide />
    </BTWindowShell>
  );
}
