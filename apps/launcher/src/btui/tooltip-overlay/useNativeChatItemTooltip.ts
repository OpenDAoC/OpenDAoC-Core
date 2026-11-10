import { useEffect, useRef } from "react";
import type { TooltipShowPayload } from "../components/OverlayTooltip";
import { usePlayerInfo } from "../components/PlayerInfoProvider";
import {
  createChatLink,
  insertChatLink,
  openChatLink,
  resolveChatLink,
  type LinkResult,
} from "../chat-links/api";

interface Hover {
  nativeChatItem: string;
  action?: "hover" | "open" | "create-item";
  validateOnly?: boolean;
  validationId?: number;
  x: number;
  y: number;
  width: number;
  height: number;
}
const cache = new Map<
  string,
  { request: Promise<LinkResult>; expires: number }
>();
let active = 0;
const queue: Array<() => void> = [];
export function getNativeChatItem(
  id: string,
  character = "",
): Promise<LinkResult> {
  const key = `${character}:${id}`;
  const existing = cache.get(key);
  if (existing && Date.now() < existing.expires) return existing.request;
  if (queue.length >= 128)
    return Promise.reject(new Error("Chat links are busy."));
  if (cache.size >= 512) cache.delete(cache.keys().next().value!);
  const entry = {
    request: Promise.resolve<LinkResult>({ success: false }),
    expires: Infinity,
  };
  entry.request = new Promise((resolve, reject) => {
    const run = () => {
      active++;
      void resolveChatLink(id)
        .then(
          (result) => {
            entry.expires = result.success ? Infinity : Date.now() + 60_000;
            resolve(result);
          },
          (error) => {
            entry.expires = Date.now() + 60_000;
            reject(error);
          },
        )
        .finally(() => {
          active--;
          queue.shift()?.();
        });
    };
    if (active < 4) run();
    else queue.push(run);
  });
  cache.set(key, entry);
  return entry.request;
}

export function useNativeChatItemTooltip(
  show: (request: TooltipShowPayload | null) => void,
) {
  const { playerInfo } = usePlayerInfo();
  const consumedAction = useRef<Hover | undefined>(undefined);
  const character = `${playerInfo?.name ?? ""}:${playerInfo?.realm ?? ""}:${playerInfo?.level ?? ""}`;
  useEffect(() => {
    let disposed = false,
      generation = 0,
      lastHover = "",
      creating = false;
    let timer: ReturnType<typeof setTimeout> | undefined;
    const receive = (payload?: Hover) => {
      if (!payload || typeof payload.nativeChatItem !== "string") return;
      if (payload.action === "create-item" || payload.action === "open") {
        if (payload === consumedAction.current) return;
        consumedAction.current = payload;
      }
      if (payload.action === "create-item") {
        if (creating || !Number.isInteger(payload.x)) return;
        creating = true;
        void createChatLink({
          kind: "item",
          slot: payload.x,
          expectedName: payload.nativeChatItem,
        })
          .then((link) => {
            if (!disposed) insertChatLink(link, false, payload.y);
          })
          .catch((error) =>
            console.warn("[ChatLink] Item snapshot failed", error),
          )
          .finally(() => {
            creating = false;
          });
        return;
      }
      const id = payload.nativeChatItem;
      if (payload.validateOnly) {
        void getNativeChatItem(id, character).then(
          (result) => {
            if (!disposed)
              window.btuiHost?.resolveChatLink?.(
                id,
                payload.validationId!,
                !!result.success && !!result.link,
              );
          },
          () => {
            if (!disposed)
              window.btuiHost?.resolveChatLink?.(
                id,
                payload.validationId!,
                false,
              );
          },
        );
        return;
      }
      if (payload.action === "open") {
        void getNativeChatItem(id, character)
          .then((result) => {
            if (!disposed && result.success && result.link) {
              if (payload.x === 1) insertChatLink(result.link);
              else return openChatLink(result.link);
            }
          })
          .catch((error) => console.warn("[ChatLink] Open failed", error));
        return;
      }
      const key = JSON.stringify(payload);
      if (key === lastHover) return;
      lastHover = key;
      const current = ++generation;
      clearTimeout(timer);
      show(null);
      if (!id) return;
      const anchor = {
        x: payload.x,
        y: payload.y,
        width: payload.width,
        height: payload.height,
      };
      if (!Object.values(anchor).every(Number.isFinite)) return;
      timer = setTimeout(() => {
        void getNativeChatItem(id, character)
          .then((result) => {
            if (
              disposed ||
              current !== generation ||
              !result.success ||
              !result.link
            )
              return;
            const link = result.link;
            show({
              anchor,
              placement: "top",
              content:
                link.kind === "item" && link.item
                  ? {
                      kind: "item",
                      item: link.item,
                      playerLevel: result.playerLevel ?? 1,
                      showIcon: true,
                    }
                  : {
                      kind: "text",
                      text: `${link.label}\nClick to open ${link.kind === "wiki" ? "Wiki" : link.kind === "patchnotes" ? "Patch Notes" : "BTMap"}.`,
                    },
            });
          })
          .catch((error) => console.warn("[ChatLink] Lookup failed", error));
      }, 150);
    };
    const listener = (event: Event) =>
      receive((event as CustomEvent<Hover>).detail);
    window.addEventListener("btui-window-extra-data", listener);
    receive(
      (window as unknown as { __btuiWindowExtraData?: Hover })
        .__btuiWindowExtraData,
    );
    return () => {
      disposed = true;
      ++generation;
      clearTimeout(timer);
      window.removeEventListener("btui-window-extra-data", listener);
    };
  }, [show, character]);
}
