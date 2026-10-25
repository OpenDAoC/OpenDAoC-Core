import { useEffect, useState } from "react";
import { useQuery } from "@tanstack/react-query";
import BTUIWindow from "../components/BTUIWindow";
import { usePlayerInfo } from "../components/PlayerInfoProvider";
import { WindowType } from "../../util";
import { readWiki, searchWiki } from "./api";
import Article from "./Article";
import LinkInChatButton from "../chat-links/LinkInChatButton";
import "../shared.css";

export default function WikiWindow() {
  const { authStatus } = usePlayerInfo();
  const [input, setInput] = useState("");
  const [query, setQuery] = useState("");
  const [history, setHistory] = useState<string[]>([]);
  const selected = history[history.length - 1];
  useEffect(() => {
    const timer = setTimeout(() => setQuery(input.trim()), 250);
    return () => clearTimeout(timer);
  }, [input]);
  const search = useQuery({
    queryKey: ["wiki-search", query],
    queryFn: ({ signal }) => searchWiki(query, signal),
    refetchInterval: (data) =>
      data.state.data?.indexing ? 2000 : data.state.data?.error ? 15000 : false,
    staleTime: 30000,
  });
  const page = useQuery({
    queryKey: ["wiki-page", selected],
    queryFn: ({ signal }) => readWiki(selected!, signal),
    enabled: !!selected,
    staleTime: 0,
  });
  const navigate = (id: string) => setHistory((current) => [...current, id]);
  useEffect(() => {
    const apply = (payload: unknown) => {
      const id = (payload as { wikiPageId?: unknown })?.wikiPageId;
      if (typeof id === "string" && /^[a-f0-9-]{32,36}$/i.test(id))
        setHistory([id]);
    };
    const listener = (event: Event) => apply((event as CustomEvent).detail);
    apply(
      (window as unknown as { __btuiWindowExtraData?: unknown })
        .__btuiWindowExtraData,
    );
    window.addEventListener("btui-window-extra-data", listener);
    return () => window.removeEventListener("btui-window-extra-data", listener);
  }, []);
  useEffect(() => {
    document.getElementById("wiki-article-scroll")?.scrollTo(0, 0);
  }, [selected]);
  useEffect(() => {
    if (!selected) void search.refetch();
  }, [selected]);

  return (
    <BTUIWindow
      width={820}
      height={650}
      type={WindowType.Wiki}
      authStatus={authStatus}
      containerClassName=""
      showCornerIcons
    >
      <div
        className="nine-slice-frame ysabeau flex h-[650px] w-[820px] flex-col bg-neutral-950 p-5 text-left text-neutral-200"
        style={{ "--nine-slice-border": "9px" } as React.CSSProperties}
      >
        <header className="mb-4 flex items-center justify-between border-b border-neutral-700 pb-3">
          <div>
            <h1 className="text-left! text-xl font-semibold tracking-wide text-white">
              Blackthorn Wiki
            </h1>
            <p className="text-xs text-neutral-400">
              Guides, classes and knowledge of the realms
            </p>
          </div>
          {page.data && (
            <LinkInChatButton
              request={{ kind: "wiki", pageId: page.data.id }}
            />
          )}
          {selected && (
            <button
              className="rounded border border-neutral-600 px-3 py-1 text-sm hover:bg-neutral-800"
              onClick={() => setHistory((current) => current.slice(0, -1))}
            >
              ← {history.length > 1 ? "Back" : "Search"}
            </button>
          )}
        </header>
        <label
          htmlFor="wiki-search"
          className="mb-1 text-xs font-semibold uppercase tracking-wider text-neutral-400"
        >
          Search the wiki
        </label>
        <div className="mb-3 flex gap-2">
          <input
            id="wiki-search"
            type="search"
            maxLength={160}
            value={input}
            onChange={(event) => {
              setInput(event.target.value);
              setHistory([]);
            }}
            placeholder="Search titles and page contents…"
            className="w-full rounded border border-neutral-600 bg-neutral-900 px-3 py-2 text-sm text-white outline-none focus:border-neutral-300"
          />
          {input && (
            <button
              className="px-2 text-sm hover:text-white"
              onClick={() => {
                setInput("");
                setHistory([]);
              }}
            >
              Clear
            </button>
          )}
        </div>
        {search.data?.indexing && (
          <p role="status" className="mb-2 text-xs text-neutral-400">
            Updating wiki search… {search.data.loaded} /{" "}
            {search.data.total || "…"} pages. Cached pages remain available
            while updates load.
          </p>
        )}
        {search.data?.error && (
          <p role="status" className="mb-2 text-xs text-orange-200">
            {search.data.error}
          </p>
        )}
        {selected ? (
          <div
            id="wiki-article-scroll"
            className="min-h-0 flex-1 overflow-y-auto pr-3"
          >
            {page.isPending ? (
              <p role="status">Loading page…</p>
            ) : page.isError ? (
              <div role="alert">
                <p>Could not load this page.</p>
                <button
                  className="mt-2 underline"
                  onClick={() => void page.refetch()}
                >
                  Try again
                </button>
              </div>
            ) : (
              page.data && <Article article={page.data} onNavigate={navigate} />
            )}
          </div>
        ) : (
          <>
            {!!search.data?.trending.length && (
              <section className="mb-3 border-b border-neutral-700 pb-3">
                <h2 className="mb-2 text-xs font-semibold uppercase tracking-wider text-neutral-400">
                  Trending wiki pages{" "}
                  <span className="normal-case tracking-normal">
                    · unique readers in the last 24 hours
                  </span>
                </h2>
                <div className="flex flex-wrap gap-2">
                  {search.data.trending.map((item) => (
                    <button
                      key={item.id}
                      onClick={() => navigate(item.id)}
                      className="rounded border border-neutral-700 bg-neutral-900 px-2 py-1 text-xs hover:border-neutral-400 hover:bg-neutral-800"
                    >
                      {item.title}
                      <span className="ml-2 text-neutral-500">
                        {item.views ? `${item.views} readers` : "Suggested"}
                      </span>
                    </button>
                  ))}
                </div>
              </section>
            )}
            <div className="mb-2 flex justify-between text-xs text-neutral-400">
              <h2>
                {query
                  ? "Search results · title matches first"
                  : "All wiki pages"}
              </h2>
              <span>{search.data?.results.length ?? 0} pages</span>
            </div>
            <div className="min-h-0 flex-1 overflow-y-auto pr-2">
              {search.isPending && <p role="status">Loading wiki…</p>}
              {search.isError && (
                <div role="alert">
                  <p>Could not load the wiki.</p>
                  <button
                    className="mt-2 underline"
                    onClick={() => void search.refetch()}
                  >
                    Try again
                  </button>
                </div>
              )}
              {search.data?.results.length === 0 && !search.data.indexing && (
                <p className="p-4 text-sm text-neutral-400">
                  {search.data.error
                    ? "Wiki pages are temporarily unavailable."
                    : "No pages match. Try a different search."}
                </p>
              )}
              {search.data?.results.map((result) => (
                <button
                  key={result.id}
                  onClick={() => navigate(result.id)}
                  className="mb-2 block w-full rounded border border-neutral-800 bg-neutral-900/70 p-3 text-left hover:border-neutral-500 hover:bg-neutral-800"
                >
                  <div className="flex justify-between gap-2">
                    <span className="text-sm font-semibold text-neutral-100">
                      {result.title}
                    </span>
                    {query && (
                      <span className="shrink-0 text-xs text-neutral-500">
                        {result.titleMatch ? "Title match" : "Page content"}
                      </span>
                    )}
                  </div>
                  <p className="mt-1 line-clamp-2 text-xs leading-relaxed text-neutral-400">
                    {result.snippet}
                  </p>
                </button>
              ))}
            </div>
          </>
        )}
      </div>
    </BTUIWindow>
  );
}
