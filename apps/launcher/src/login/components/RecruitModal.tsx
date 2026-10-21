import React, { CSSProperties } from "react";
import { CONFIG } from "../../config";
import { httpGet } from "../../http/http";
import { openExternal as openShell } from "../../runtime";

interface RecruitTier {
  count: number;
  title: string;
}

interface RecruitEntry {
  name: string;
  level: number;
  realm: number;
  qualified: boolean;
  pending: boolean;
}

interface RecruitStatus {
  code: string;
  qualifyingLevel: number;
  bonusDaysPerRecruit: number;
  maxBonusDays: number;
  qualifiedCount: number;
  bonusExpiresAt: string | null;
  tiers: RecruitTier[];
  recruits: RecruitEntry[];
}

// Matches the website: square edges, hairline borders, Imperator small caps, muted gold.
const GOLD = "#c39d48";
const GOLD_BRIGHT = "#f1c76d";
const TEXT = "#f7f2e9";
const MUTED = "rgba(185, 175, 155, 0.72)";
const HAIRLINE = "rgba(255, 255, 255, 0.08)";
const DISPLAY = '"Imperator", Georgia, serif';
const SMALL_CAPS = '"ImperatorSmallCaps", "Imperator", Georgia, serif';

const REALM_COLORS: Record<number, string> = {
  1: "#c0504d",
  2: "#5b8db8",
  3: "#4f9a6e",
};

const eyebrow: CSSProperties = {
  fontFamily: SMALL_CAPS,
  fontSize: 10,
  letterSpacing: "0.24em",
  textTransform: "uppercase",
  color: "rgba(241,199,109,0.72)",
};

// Invite links live on the website, which shares an origin with its launcher-token endpoint.
function getWebsiteOrigin(): string {
  try {
    return new URL(CONFIG.WEBSITE_AUTH_URL).origin;
  } catch {
    return "https://blackthorn-daoc.com";
  }
}

function daysLeft(expiresAt: string | null): number {
  if (!expiresAt) return 0;
  const ms = new Date(expiresAt).getTime() - Date.now();
  return ms > 0 ? Math.ceil(ms / 86_400_000) : 0;
}

export default function RecruitModal({ onClose }: { onClose: () => void }) {
  const [status, setStatus] = React.useState<RecruitStatus | null>(null);
  const [error, setError] = React.useState("");
  const [copied, setCopied] = React.useState(false);

  React.useEffect(() => {
    let cancelled = false;
    httpGet("account/recruit")
      .then((data: any) => {
        if (cancelled) return;
        if (data?.success && data.recruit) setStatus(data.recruit);
        else setError(data?.error || "Unable to load recruit progress.");
      })
      .catch(() => !cancelled && setError("Unable to load recruit progress."));
    return () => {
      cancelled = true;
    };
  }, []);

  const inviteUrl = status
    ? `${getWebsiteOrigin()}/join?ref=${encodeURIComponent(status.code)}`
    : "";

  const copy = async () => {
    try {
      await navigator.clipboard.writeText(inviteUrl);
      setCopied(true);
      window.setTimeout(() => setCopied(false), 2000);
    } catch {
      // Clipboard blocked; the link is still selectable.
    }
  };

  const total = status?.tiers.length
    ? status.tiers[status.tiers.length - 1].count
    : 0;
  const marks = new Set(status?.tiers.map((t) => t.count) ?? []);
  const bonusDays = status ? daysLeft(status.bonusExpiresAt) : 0;

  return (
    <div
      className="fixed inset-0 z-50 flex items-center justify-center bg-black/75"
      onClick={onClose}
    >
      <div
        role="dialog"
        aria-labelledby="recruit-title"
        onClick={(e) => e.stopPropagation()}
        style={{
          width: 560,
          maxWidth: "92vw",
          maxHeight: "90vh",
          overflowY: "auto",
          border: "1px solid rgba(255,255,255,0.14)",
          background: "#0c0a12",
          color: "#e8e2d8",
          fontFamily: '"Ysabeau", Georgia, serif',
          display: "flex",
          flexDirection: "column",
        }}
      >
        <div
          style={{
            display: "flex",
            justifyContent: "space-between",
            alignItems: "center",
            padding: "18px 24px",
            borderBottom: `1px solid ${HAIRLINE}`,
          }}
        >
          <div>
            <span style={{ ...eyebrow, display: "block" }}>
              Recruit a friend
            </span>
            <h2
              id="recruit-title"
              style={{
                margin: "6px 0 0",
                fontFamily: DISPLAY,
                fontWeight: 400,
                fontSize: 24,
                color: TEXT,
              }}
            >
              Roll of recruits
            </h2>
          </div>
          <button
            onClick={onClose}
            aria-label="Close"
            style={{
              width: 40,
              height: 40,
              background: "transparent",
              border: "1px solid rgba(255,255,255,0.1)",
              color: "rgba(232,226,216,0.7)",
              cursor: "pointer",
              display: "flex",
              alignItems: "center",
              justifyContent: "center",
            }}
          >
            <svg
              width="14"
              height="14"
              viewBox="0 0 14 14"
              fill="none"
              stroke="currentColor"
              strokeWidth="1.4"
              aria-hidden="true"
            >
              <path d="M2 2l10 10M12 2L2 12" />
            </svg>
          </button>
        </div>

        <div
          style={{
            padding: "22px 24px",
            display: "flex",
            flexDirection: "column",
            gap: 22,
          }}
        >
          {error && (
            <div style={{ fontSize: 14, color: "#e07a6a" }}>{error}</div>
          )}
          {!status && !error && (
            <div style={{ fontSize: 14, color: MUTED }}>Loading...</div>
          )}

          {status && (
            <>
              <div style={{ display: "flex" }}>
                <input
                  aria-label="Invite link"
                  readOnly
                  value={inviteUrl}
                  onFocus={(e) => e.currentTarget.select()}
                  style={{
                    flex: 1,
                    minWidth: 0,
                    height: 44,
                    boxSizing: "border-box",
                    padding: "0 14px",
                    background: "#08070b",
                    border: "1px solid rgba(255,255,255,0.14)",
                    borderRight: 0,
                    color: TEXT,
                    fontSize: 15,
                    outline: "none",
                  }}
                />
                <button
                  onClick={copy}
                  style={{
                    height: 44,
                    padding: "0 18px",
                    background: GOLD,
                    border: 0,
                    color: "#120e08",
                    fontFamily: DISPLAY,
                    fontSize: 11,
                    letterSpacing: "0.18em",
                    textTransform: "uppercase",
                    cursor: "pointer",
                  }}
                >
                  {copied ? "Copied" : "Copy link"}
                </button>
              </div>

              <div
                style={{
                  display: "grid",
                  gridTemplateColumns: "repeat(2, minmax(0, 1fr))",
                  border: `1px solid ${HAIRLINE}`,
                }}
              >
                <div
                  style={{
                    padding: "16px 18px",
                    borderRight: `1px solid ${HAIRLINE}`,
                  }}
                >
                  <div
                    style={{
                      fontFamily: DISPLAY,
                      fontSize: 38,
                      lineHeight: 1,
                      color: GOLD_BRIGHT,
                    }}
                  >
                    {status.qualifiedCount}
                  </div>
                  <div style={{ marginTop: 6, fontSize: 12, color: MUTED }}>
                    friends reached level {status.qualifyingLevel}
                  </div>
                </div>
                <div style={{ padding: "16px 18px" }}>
                  <div
                    style={{
                      fontFamily: DISPLAY,
                      fontSize: 38,
                      lineHeight: 1,
                      color: bonusDays > 0 ? TEXT : MUTED,
                    }}
                  >
                    {bonusDays}
                    <span style={{ fontSize: 16, color: MUTED }}>
                      {" "}
                      {bonusDays === 1 ? "day" : "days"}
                    </span>
                  </div>
                  <div style={{ marginTop: 6, fontSize: 12, color: MUTED }}>
                    double rested experience left
                  </div>
                </div>
              </div>

              <div
                style={{ display: "flex", flexDirection: "column", gap: 10 }}
              >
                <div
                  aria-hidden="true"
                  style={{
                    display: "grid",
                    gridTemplateColumns: `repeat(${total}, minmax(0, 1fr))`,
                    gap: 3,
                    alignItems: "end",
                  }}
                >
                  {Array.from({ length: total }, (_, i) => {
                    const filled = i < status.qualifiedCount;
                    const mark = marks.has(i + 1);
                    return (
                      <span
                        key={i}
                        style={{
                          display: "block",
                          height: mark ? 18 : 11,
                          background: filled ? GOLD : "transparent",
                          border: `1px solid ${filled ? GOLD : mark ? "rgba(241,199,109,0.5)" : "rgba(255,255,255,0.14)"}`,
                        }}
                      />
                    );
                  })}
                </div>
                {status.tiers.map((tier) => {
                  const earned = status.qualifiedCount >= tier.count;
                  return (
                    <div
                      key={tier.count}
                      style={{
                        display: "flex",
                        justifyContent: "space-between",
                        alignItems: "baseline",
                        padding: "8px 0",
                        borderBottom: "1px solid rgba(255,255,255,0.06)",
                      }}
                    >
                      <span
                        style={{
                          fontFamily: DISPLAY,
                          fontSize: 16,
                          color: earned ? TEXT : "rgba(232,226,216,0.5)",
                        }}
                      >
                        {tier.title}
                      </span>
                      <span
                        style={{
                          fontSize: 12,
                          color: earned ? GOLD_BRIGHT : MUTED,
                        }}
                      >
                        {earned
                          ? "Earned"
                          : `${tier.count - status.qualifiedCount} more`}
                      </span>
                    </div>
                  );
                })}
              </div>

              {status.recruits.length > 0 && (
                <div
                  style={{
                    display: "flex",
                    flexDirection: "column",
                    maxHeight: 160,
                    overflowY: "auto",
                  }}
                >
                  {status.recruits.map((r, i) => (
                    <div
                      key={i}
                      style={{
                        display: "flex",
                        justifyContent: "space-between",
                        alignItems: "center",
                        minHeight: 38,
                        borderBottom: "1px solid rgba(255,255,255,0.06)",
                        fontSize: 14,
                      }}
                    >
                      <span
                        style={{
                          display: "flex",
                          alignItems: "center",
                          gap: 10,
                          color: TEXT,
                        }}
                      >
                        <span
                          aria-hidden="true"
                          style={{
                            display: "inline-block",
                            width: 7,
                            height: 7,
                            transform: "rotate(45deg)",
                            background:
                              REALM_COLORS[r.realm] || "rgba(255,255,255,0.2)",
                          }}
                        />
                        {r.level > 0
                          ? `${r.name} · ${r.level}`
                          : "Awaiting character"}
                      </span>
                      <span
                        style={{
                          fontSize: 12,
                          color:
                            r.qualified && !r.pending ? GOLD_BRIGHT : MUTED,
                        }}
                      >
                        {r.pending
                          ? "Under review"
                          : r.qualified
                            ? "Counted"
                            : "Levelling"}
                      </span>
                    </div>
                  ))}
                </div>
              )}

              <button
                onClick={() => openShell(`${getWebsiteOrigin()}/account`)}
                style={{
                  alignSelf: "flex-start",
                  background: "transparent",
                  border: 0,
                  padding: 0,
                  cursor: "pointer",
                  fontFamily: SMALL_CAPS,
                  fontSize: 11,
                  letterSpacing: "0.2em",
                  textTransform: "uppercase",
                  color: GOLD_BRIGHT,
                }}
              >
                Manage on the website
              </button>
            </>
          )}
        </div>
      </div>
    </div>
  );
}
