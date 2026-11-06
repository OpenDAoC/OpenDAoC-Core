import React from "react";
import { httpGet } from "../../http/http";

interface LfgPosting {
  postingId: string;
  creatorName: string;
  activityType: string;
  groupSize: string;
  objective: string;
  minLevel: number;
  maxLevel: number;
  realm: number;
  currentSize: number;
  isFull: boolean;
  isOnline: boolean;
  formattedAge?: string;
  formattedTimeUntil?: string;
}

interface LfgResponse {
  success: boolean;
  postings?: LfgPosting[];
  error?: string;
}

const REALM_NAMES: Record<number, string> = {
  1: "Albion",
  2: "Midgard",
  3: "Hibernia",
};

function getRealmName(realm: number): string {
  return REALM_NAMES[realm] || "Unknown realm";
}

export default function LauncherLfgListings() {
  const [postings, setPostings] = React.useState<LfgPosting[]>([]);
  const [isLoading, setIsLoading] = React.useState(true);
  const [error, setError] = React.useState("");

  React.useEffect(() => {
    let cancelled = false;

    const load = async () => {
      try {
        const response = (await httpGet("lfg/active-postings")) as LfgResponse;
        if (cancelled) return;
        setPostings(response.success ? response.postings || [] : []);
        setError(
          response.success ? "" : response.error || "Unable to load listings.",
        );
      } catch {
        if (!cancelled) setError("Unable to load listings.");
      } finally {
        if (!cancelled) setIsLoading(false);
      }
    };

    void load();
    const refreshTimer = window.setInterval(load, 30_000);

    return () => {
      cancelled = true;
      window.clearInterval(refreshTimer);
    };
  }, []);

  return (
    <section
      className="li-lfg-listings"
      aria-label="Looking For Group listings"
    >
      <header className="li-lfg-listings-header">
        <div>
          <span className="li-home-eyebrow">Find your next group</span>
          <h2>Looking For Group</h2>
        </div>
        <span className="li-lfg-listings-count">
          {postings.length} active{" "}
          {postings.length === 1 ? "listing" : "listings"}
        </span>
      </header>

      <div className="li-lfg-listings-body">
        {isLoading ? (
          <div className="li-lfg-listings-empty">
            Loading active listings...
          </div>
        ) : error ? (
          <div className="li-lfg-listings-empty li-lfg-listings-empty-error">
            {error}
          </div>
        ) : postings.length === 0 ? (
          <div className="li-lfg-listings-empty">
            No active group listings right now.
          </div>
        ) : (
          postings.map((posting) => (
            <article className="li-lfg-listing" key={posting.postingId}>
              <div className="li-lfg-listing-main">
                <div className="li-lfg-listing-kicker">
                  <span>{posting.activityType || "Group"}</span>
                  <span>{getRealmName(posting.realm)}</span>
                </div>
                <h3>{posting.objective || "Looking for group"}</h3>
                <p>
                  {posting.creatorName} · Levels {posting.minLevel}-
                  {posting.maxLevel}
                </p>
              </div>
              <div className="li-lfg-listing-meta">
                <strong>
                  {posting.currentSize || 0}/{posting.groupSize || "—"}
                </strong>
                <span>{posting.isFull ? "Full" : "Open"}</span>
                <small>
                  {posting.formattedTimeUntil ||
                    posting.formattedAge ||
                    (posting.isOnline ? "Online" : "Offline")}
                </small>
              </div>
            </article>
          ))
        )}
      </div>
    </section>
  );
}
