import type { ReactNode } from "react";
import { openExternal } from "../../runtime";
import {
  normalizeId,
  safeUrl,
  wikiLinkTarget,
  type RichText,
  type WikiArticle,
} from "./api";

export default function Article({
  article,
  onNavigate,
}: {
  article: WikiArticle;
  onNavigate: (id: string) => void;
}) {
  function link(url: string, content: ReactNode, key?: number) {
    const safe = safeUrl(url);
    if (!safe) return <span key={key}>{content}</span>;
    const target = wikiLinkTarget(safe, article.links);
    return (
      <a
        key={key}
        href={safe}
        className="text-sky-200 underline hover:text-white"
        onClick={(event) => {
          event.preventDefault();
          if (target) onNavigate(target);
          else void openExternal(safe);
        }}
      >
        {content}
      </a>
    );
  }

  function rich(segments?: RichText): ReactNode {
    return segments?.map(([text, annotations], index) => {
      let node: ReactNode = text;
      for (const [kind, value] of annotations ?? []) {
        if (kind === "b") node = <strong>{node}</strong>;
        if (kind === "i") node = <em>{node}</em>;
        if (kind === "s") node = <s>{node}</s>;
        if (kind === "_") node = <u>{node}</u>;
        if (kind === "c")
          node = (
            <code className="rounded bg-neutral-800 px-1 font-mono text-xs">
              {node}
            </code>
          );
        if (kind === "a" && value) node = link(value, node);
        if (kind === "p" && value) {
          const target = article.links.find(
            (item) => item.id === normalizeId(value),
          );
          if (target)
            node = (
              <button
                className="text-sky-200 underline"
                onClick={() => onNavigate(target.id)}
              >
                {target.title}
              </button>
            );
        }
      }
      return <span key={index}>{node}</span>;
    });
  }

  function block(
    rawId: string,
    ancestors: Set<string>,
    ordinal = 1,
  ): ReactNode {
    const id = normalizeId(rawId);
    const value = article.blocks[id];
    if (!value || ancestors.has(id) || ancestors.size > 40) return null;
    const next = new Set(ancestors).add(id);
    let number = 0;
    const children = value.content?.map((child) => {
      number =
        article.blocks[normalizeId(child)]?.type === "numbered_list"
          ? number + 1
          : 0;
      return block(child, next, number || 1);
    });
    const text = rich(value.properties?.title);
    const source =
      value.format?.display_source ?? value.properties?.source?.[0]?.[0];
    const safe = safeUrl(source);
    const caption = rich(value.properties?.caption);
    let node: ReactNode;
    switch (value.type) {
      case "header":
        node = (
          <h2 className="mb-3 mt-6 text-xl font-semibold text-white">{text}</h2>
        );
        break;
      case "sub_header":
        node = (
          <h3 className="mb-2 mt-5 text-lg font-semibold text-neutral-100">
            {text}
          </h3>
        );
        break;
      case "sub_sub_header":
        node = (
          <h4 className="mb-2 mt-4 font-semibold text-neutral-100">{text}</h4>
        );
        break;
      case "divider":
        node = <hr className="my-5 border-neutral-600" />;
        break;
      case "bulleted_list":
        node = (
          <div className="my-1 pl-4">
            <span className="mr-2">•</span>
            {text}
            {children}
          </div>
        );
        break;
      case "numbered_list":
        node = (
          <ol start={ordinal} className="my-1 list-decimal pl-6">
            <li>
              {text}
              {children}
            </li>
          </ol>
        );
        break;
      case "to_do":
        node = (
          <div className="my-1">
            {value.properties?.checked?.[0]?.[0] === "Yes" ? "☑" : "☐"} {text}
            {children}
          </div>
        );
        break;
      case "quote":
      case "callout":
        node = (
          <blockquote className="my-3 border-l-2 border-neutral-500 bg-neutral-800/60 p-3">
            {text}
            {children}
          </blockquote>
        );
        break;
      case "toggle":
        node = (
          <details className="my-2 rounded border border-neutral-700 p-2">
            <summary className="cursor-pointer">{text}</summary>
            <div className="pl-3">{children}</div>
          </details>
        );
        break;
      case "code":
        node = (
          <pre className="my-3 overflow-x-auto rounded bg-neutral-950 p-3 text-xs">
            <code>{text}</code>
          </pre>
        );
        break;
      case "image":
        node = (
          <figure className="my-4">
            {safe && (
              <img
                src={safe}
                alt={
                  value.properties?.caption?.map((part) => part[0]).join("") ??
                  "Wiki illustration"
                }
                loading="lazy"
                className="h-auto max-w-full rounded"
              />
            )}
            <figcaption className="mt-1 text-xs text-neutral-400">
              {caption}
            </figcaption>
          </figure>
        );
        break;
      case "table":
        node = (
          <div className="my-3 overflow-x-auto">
            <table className="w-full border-collapse text-xs">
              <tbody>
                {value.content?.map((rowId) => {
                  const row = article.blocks[normalizeId(rowId)];
                  const columns =
                    value.format?.table_block_column_order ??
                    Object.keys(row?.properties ?? {});
                  return (
                    <tr key={rowId}>
                      {columns.map((column) => (
                        <td
                          key={column}
                          className="border border-neutral-600 px-2 py-2 align-top"
                        >
                          {rich(row?.properties?.[column])}
                        </td>
                      ))}
                    </tr>
                  );
                })}
              </tbody>
            </table>
          </div>
        );
        break;
      case "page": {
        const target = article.links.find((item) => item.id === id);
        node =
          id === article.id ? (
            children
          ) : target ? (
            <button
              className="my-2 block text-sky-200 underline"
              onClick={() => onNavigate(id)}
            >
              {target.title}
            </button>
          ) : (
            <p>{text}</p>
          );
        break;
      }
      case "bookmark":
      case "embed":
      case "video":
      case "audio":
      case "file":
      case "pdf":
        node = (
          <div className="my-3 rounded border border-neutral-700 p-3">
            {safe && link(safe, text || source || "Open attachment")}
            {caption}
          </div>
        );
        break;
      default:
        node = (
          <div className="my-2 whitespace-pre-wrap">
            {text}
            {children}
          </div>
        );
    }
    return <div key={id}>{node}</div>;
  }

  return (
    <article className="select-text break-words text-sm leading-relaxed text-neutral-200">
      <h1 className="mb-5 border-b border-neutral-700 pb-3 text-2xl font-semibold text-white">
        {article.title}
      </h1>
      {block(article.id, new Set())}
    </article>
  );
}
