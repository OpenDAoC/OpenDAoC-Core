export {};

declare global {
  interface Window {
    btuiHost?: {
      setKeyboardCapture(capture: boolean): boolean;
      requestWindow(
        routePath: string,
        forceShow: boolean,
        signature: string,
      ): boolean;
    };
  }
}
