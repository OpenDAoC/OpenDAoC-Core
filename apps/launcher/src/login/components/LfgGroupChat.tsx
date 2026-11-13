import React from "react";
import { httpPost } from "../../http/http";

// Private room for a planned group: only the leader and accepted players can
// read or post. Polls while open; the server keeps the last 200 messages.

interface ChatMessage {
  id: string;
  author: string;
  text: string;
  mine: boolean;
  leader: boolean;
  sentAt: string;
}

interface ChatReply {
  success: boolean;
  error?: string;
  messages?: ChatMessage[];
}

const POLL_MS = 5000;

function formatSent(sentAt: string): string {
  const date = new Date(sentAt);
  if (Number.isNaN(date.getTime())) return "";
  const sameDay = date.toDateString() === new Date().toDateString();
  return date.toLocaleString(
    [],
    sameDay
      ? { hour: "2-digit", minute: "2-digit" }
      : { weekday: "short", hour: "2-digit", minute: "2-digit" },
  );
}

export default function LfgGroupChat({ postingId }: { postingId: string }) {
  const [messages, setMessages] = React.useState<ChatMessage[]>([]);
  const [draft, setDraft] = React.useState("");
  const [error, setError] = React.useState("");
  const [sending, setSending] = React.useState(false);
  const [loaded, setLoaded] = React.useState(false);
  const listRef = React.useRef<HTMLDivElement>(null);
  const lastRef = React.useRef("");

  const merge = React.useCallback((incoming: ChatMessage[] | undefined) => {
    if (!incoming?.length) return;
    setMessages((current) => {
      const seen = new Set(current.map((m) => m.id));
      const next = [...current, ...incoming.filter((m) => !seen.has(m.id))];
      lastRef.current = next[next.length - 1]?.sentAt || lastRef.current;
      return next.slice(-200);
    });
  }, []);

  React.useEffect(() => {
    let alive = true;
    setMessages([]);
    lastRef.current = "";
    const poll = async () => {
      try {
        const reply = (await httpPost("/lfg/planner", {
          action: "chat",
          postingId,
          ...(lastRef.current ? { since: lastRef.current } : {}),
        })) as ChatReply;
        if (!alive) return;
        if (reply.success) {
          setError("");
          merge(reply.messages);
        } else setError(reply.error || "Unable to load the group chat.");
      } catch {
        if (alive) setError("Unable to reach the group chat.");
      } finally {
        if (alive) setLoaded(true);
      }
    };
    void poll();
    const timer = window.setInterval(() => void poll(), POLL_MS);
    return () => {
      alive = false;
      window.clearInterval(timer);
    };
  }, [postingId, merge]);

  React.useEffect(() => {
    const list = listRef.current;
    if (list) list.scrollTop = list.scrollHeight;
  }, [messages.length]);

  const send = async (event: React.FormEvent) => {
    event.preventDefault();
    const text = draft.trim();
    if (!text || sending) return;
    setSending(true);
    try {
      const reply = (await httpPost("/lfg/planner", {
        action: "chat-send",
        postingId,
        text,
        ...(lastRef.current ? { since: lastRef.current } : {}),
      })) as ChatReply;
      if (reply.success) {
        setDraft("");
        setError("");
        merge(reply.messages);
      } else setError(reply.error || "Message not sent.");
    } catch {
      setError("Message not sent. Try again in a moment.");
    } finally {
      setSending(false);
    }
  };

  return (
    <section className="li-lfg-chat">
      <div className="li-lfg-applications-header">
        <div>
          <span className="li-lfg-section-eyebrow">Group chat</span>
          <h3>Leader and accepted players</h3>
        </div>
      </div>
      <div className="li-lfg-chat-log" ref={listRef} aria-live="polite">
        {messages.length === 0 ? (
          <div className="li-lfg-detail-muted">
            {loaded ? "No messages yet. Say hello." : "Loading…"}
          </div>
        ) : (
          messages.map((message) => (
            <div
              key={message.id}
              className={`li-lfg-chat-message${message.mine ? " is-mine" : ""}`}
            >
              <div className="li-lfg-chat-meta">
                <strong>{message.author}</strong>
                {message.leader && <span>Leader</span>}
                <time>{formatSent(message.sentAt)}</time>
              </div>
              <p>{message.text}</p>
            </div>
          ))
        )}
      </div>
      <form className="li-lfg-chat-form" onSubmit={send}>
        <input
          maxLength={500}
          placeholder="Write a message"
          value={draft}
          onChange={(e) => setDraft(e.target.value)}
        />
        <button
          type="submit"
          className="li-lfg-primary-btn"
          disabled={sending || !draft.trim()}
        >
          Send
        </button>
      </form>
      {error && (
        <div className="li-lfg-feedback li-lfg-feedback-error" role="alert">
          {error}
        </div>
      )}
    </section>
  );
}
