import type { CSSProperties } from "react";
import "./../shared.css";
import "./../components/tooltip.css";
import { WindowType } from "../../util";
import { usePlayerInfo } from "../components/PlayerInfoProvider";
import BTUIWindow from "../components/BTUIWindow";
import KeepReforgePanel from "./KeepReforgePanel";

// The panel is fluid. This matches the box the craft window's Keep Reforge tab
// gives it (the default craft window minus its tab strip), so the standalone
// window and the craft tab lay out identically.
const SIZE = {
  Width: 784,
  Height: 522,
};

// The shared nine-slice frame reserves a transparent border on every side for
// its art. Keep it slim (matching the other windows) so the content sits close
// to the window edge instead of behind a wide buffer.
const FRAME_BORDER = 8;
const FRAME_SIZE = {
  Width: SIZE.Width + FRAME_BORDER * 2,
  Height: SIZE.Height + FRAME_BORDER * 2,
};

export default function KeepReforgeWindow() {
  const { authStatus } = usePlayerInfo();
  const useMock =
    new URLSearchParams(window.location.search).get("mock") === "1";

  const frame = (
    <div
      className="nine-slice-frame"
      style={
        {
          width: FRAME_SIZE.Width,
          height: FRAME_SIZE.Height,
          "--nine-slice-border": `${FRAME_BORDER}px`,
        } as CSSProperties
      }
    >
      <KeepReforgePanel />
    </div>
  );

  if (useMock) return frame;

  return (
    <BTUIWindow
      authStatus={authStatus}
      width={FRAME_SIZE.Width}
      height={FRAME_SIZE.Height}
      type={WindowType.KeepReforge}
      containerClassName=""
      showCornerIcons
    >
      <div className="ysabeau w-full">{frame}</div>
    </BTUIWindow>
  );
}
