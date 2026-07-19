export {};

declare global {
  interface Window {
    btuiHost?: {
      setKeyboardCapture(capture: boolean): boolean;
      setVisible(visible: boolean): boolean;
      requestWindow(
        routePath: string,
        forceShow: boolean,
        signature: string,
      ): boolean;
    };
  }
}
