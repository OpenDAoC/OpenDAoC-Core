import React from "react";
import { CONFIG } from "../../config";
import { httpGet } from "../../http/http";

interface RecruitTier {
  count: number;
  title: string;
}

interface RecruitStatus {
  code: string;
  qualifyingLevel: number;
  bonusDaysPerRecruit: number;
  maxBonusDays: number;
  qualifiedCount: number;
  tiers: RecruitTier[];
}

function getWebsiteOrigin(): string {
  try {
    return new URL(CONFIG.WEBSITE_AUTH_URL).origin;
  } catch {
    return "https://blackthorn-daoc.com";
  }
}

export default function LauncherRecruitProgress() {
  const [status, setStatus] = React.useState<RecruitStatus | null>(null);
  const [error, setError] = React.useState("");
  const [copied, setCopied] = React.useState(false);
  React.useEffect(() => {
    let cancelled = false;

    httpGet("account/recruit")
      .then((data: any) => {
        if (cancelled) return;
        if (data?.success && data.recruit) {
          setStatus(data.recruit);
        } else {
          setError(data?.error || "Invite progress unavailable.");
        }
      })
      .catch(() => {
        if (!cancelled) setError("Invite progress unavailable.");
      });

    return () => {
      cancelled = true;
    };
  }, []);

  const inviteUrl = status
    ? `${getWebsiteOrigin()}/join?ref=${encodeURIComponent(status.code)}`
    : "";
  const highestTier = status?.tiers[status.tiers.length - 1];
  const actualQualifiedCount = Math.max(status?.qualifiedCount || 0, 0);
  const qualifiedCount = actualQualifiedCount;
  const nextTier = status?.tiers.find((tier) => tier.count > qualifiedCount);
  const target = highestTier?.count || Math.max(qualifiedCount, 1);
  const progressPercent = Math.min(100, (qualifiedCount / target) * 100);

  const copyInviteLink = async () => {
    if (!inviteUrl) return;

    try {
      await navigator.clipboard.writeText(inviteUrl);
      setCopied(true);
      window.setTimeout(() => setCopied(false), 2000);
    } catch {
      setError("Copy failed. Please try again.");
    }
  };

  return (
    <section className="li-recruit-progress" aria-label="Invite a Friend">
      <span
        className="li-recruit-progress-corner li-recruit-progress-corner--top-left"
        aria-hidden="true"
      />
      <span
        className="li-recruit-progress-corner li-recruit-progress-corner--top-right"
        aria-hidden="true"
      />
      <span
        className="li-recruit-progress-corner li-recruit-progress-corner--bottom-left"
        aria-hidden="true"
      />
      <span
        className="li-recruit-progress-corner li-recruit-progress-corner--bottom-right"
        aria-hidden="true"
      />
      <div className="li-recruit-progress-heading">
        <div className="li-recruit-help" tabIndex={0} aria-describedby="li-recruit-reward-help">
          <span className="li-home-eyebrow">Recruit a friend</span>
          <strong>Invite a Friend <span aria-hidden="true">ⓘ</span></strong>
          <div className="li-recruit-help-text" id="li-recruit-reward-help" role="tooltip">
            When your friend first reaches level {status?.qualifyingLevel ?? 10}, you
            both get 7 days of improved rested bonuses across your accounts. Each
            additional qualifying friend adds {status?.bonusDaysPerRecruit ?? 7} days
            to your bonus, up to {status?.maxBonusDays ?? 30} days remaining.
            <p>While rested, earn an extra 100% on eligible XP, realm points and
              bounty points (normally 50%).</p>
            <p>While logged out, your rested pool refills twice as fast, with
              the same maximum.</p>
          </div>
        </div>
        {status && (
          <div className="li-recruit-progress-count">
            <span>{qualifiedCount}</span>
            <small>reached level {status.qualifyingLevel}</small>
          </div>
        )}
      </div>

      {status ? (
        <>
          <div
            className="li-recruit-progress-track"
            role="progressbar"
            aria-label="Recruit progress"
            aria-valuemin={0}
            aria-valuemax={target}
            aria-valuenow={qualifiedCount}
          >
            <span
              className="li-recruit-progress-fill"
              style={{ width: `${progressPercent}%` }}
            />
            {status.tiers.map((tier) => (
              <button
                type="button"
                key={tier.count}
                className={`li-recruit-progress-mark ${qualifiedCount >= tier.count ? "is-complete" : ""}`}
                style={{
                  left: `${Math.min(100, (tier.count / target) * 100)}%`,
                }}
                aria-label={`${tier.title}, ${tier.count} recruits`}
                data-tooltip={`Stage: ${Math.min(qualifiedCount, tier.count)}/${tier.count} recruits\nReward: ${tier.title}`}
              >
                <img
                  src="/diamond.png"
                  alt=""
                  aria-hidden="true"
                  draggable={false}
                />
              </button>
            ))}
          </div>
          <div className="li-recruit-progress-footer">
            <span>
              {nextTier
                ? `${nextTier.count - qualifiedCount} more for ${nextTier.title}`
                : "All recruit rewards unlocked"}
            </span>
            <div className="li-recruit-progress-actions">
              <button type="button" onClick={copyInviteLink}>
                {copied ? "Copied" : "Copy invite"}
              </button>
            </div>
          </div>
        </>
      ) : (
        <div className="li-recruit-progress-loading">
          {error || "Loading invite progress..."}
        </div>
      )}
    </section>
  );
}
