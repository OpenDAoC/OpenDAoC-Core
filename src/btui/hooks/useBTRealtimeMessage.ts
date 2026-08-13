import { useEffect, useRef } from "react";
import type { MessageType } from "../../websockets/MessageType";
import { getBTRealtimeEventName } from "../../services/cefRealtimeBridge";

export type BTRealtimeMessage<T = unknown> = {
  Type: MessageType | string;
  Data: T;
  ExtraData?: unknown;
};

/** Subscribe to one normalized server message type in the current BTUI. */
export function useBTRealtimeMessage<T = unknown>(
  type: MessageType | string,
  handler: (message: BTRealtimeMessage<T>) => void,
): void {
  const handlerRef = useRef(handler);
  handlerRef.current = handler;

  useEffect(() => {
    const eventName = getBTRealtimeEventName(type);
    const listener = (event: Event) => {
      handlerRef.current((event as CustomEvent<BTRealtimeMessage<T>>).detail);
    };
    window.addEventListener(eventName, listener);
    return () => window.removeEventListener(eventName, listener);
  }, [type]);
}
