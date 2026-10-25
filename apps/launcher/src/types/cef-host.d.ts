export {};

declare global {
  interface Window {
    btuiHost?: {
      startDragging(): boolean;
      centerWindowX(): boolean;
      setWindowAnchor(anchor: number): boolean;
      setWindowPosition(x: number, y: number): boolean;
      setKeyboardCapture(capture: boolean): boolean;
      setVisible(visible: boolean): boolean;
      resolveChatLink?(
        name: string,
        requestId: number,
        valid: boolean,
      ): boolean;
      insertChatLink?(
        text: string,
        openDraft: boolean,
        requestId: number,
      ): boolean;
      setWindowSize(width: number, height: number): boolean;
      resetWindowSize(): boolean;
      openExternal(url: string): boolean;
      requestWindow(
        routePath: string,
        forceShow: boolean,
        signature: string,
        key?: string,
        width?: number,
        height?: number,
        x?: number,
        y?: number,
        extraDataJson?: string,
      ): boolean;
    };
  }
}
