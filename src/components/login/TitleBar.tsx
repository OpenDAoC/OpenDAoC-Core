import { getCurrentWindow } from "../../runtime";

export function TitleBar() {
  const minimize = () => {
    void getCurrentWindow().minimize();
  };
  const close = () => {
    void getCurrentWindow().close();
  };

  return (
    <div data-tauri-drag-region className="titlebar">
      <div
        onClick={minimize}
        className="titlebar-button"
        id="titlebar-minimize"
      >
        <svg
          xmlns="http://www.w3.org/2000/svg"
          fill="none"
          viewBox="0 0 24 24"
          strokeWidth={1.5}
          stroke="currentColor"
          className="w-6 h-6"
        >
          <path strokeLinecap="round" strokeLinejoin="round" d="M5 12h14" />
        </svg>
      </div>
      <button onClick={close} className="titlebar-button" id="titlebar-close">
        <svg
          xmlns="http://www.w3.org/2000/svg"
          fill="none"
          viewBox="0 0 24 24"
          strokeWidth={1.5}
          stroke="currentColor"
          className="w-6 h-6"
        >
          <path
            strokeLinecap="round"
            strokeLinejoin="round"
            d="M6 18 18 6M6 6l12 12"
          />
        </svg>
      </button>
    </div>
  );
}
