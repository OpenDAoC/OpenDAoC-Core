import "./../shared.css";
import "./../components/tooltip.css";

import type { ReactNode } from "react";
import { useQuery } from "@tanstack/react-query";
import BTUIWindow from "../components/BTUIWindow";
import DAoCButton from "../components/DAoCButton";
import { getRealmName, WindowType } from "../../util";
import { getRealmLoyalty } from "../api/player";
import { usePlayerInfo } from "../components/PlayerInfoProvider";

const SIZE = {
  Width: 720,
  Height: 520,
};

const panelClass =
  "border border-[#4a3f2d] bg-[linear-gradient(180deg,rgba(20,18,15,0.86),rgba(7,7,7,0.72))] shadow-[inset_0_1px_0_rgba(255,255,255,0.055),inset_0_0_0_1px_rgba(0,0,0,0.72)]";
const brassText = "text-[#d5bb78]";
const mutedText = "text-[#a99f8e]";
const monthNames = [
  "January",
  "February",
  "March",
  "April",
  "May",
  "June",
  "July",
  "August",
  "September",
  "October",
  "November",
  "December",
];

const ordinalSuffix = (day: number) => {
  const remainder = day % 100;
  if (remainder >= 11 && remainder <= 13) return "th";
  switch (day % 10) {
    case 1:
      return "st";
    case 2:
      return "nd";
    case 3:
      return "rd";
    default:
      return "th";
  }
};

const fmt = (value?: string) => {
  if (!value) return "-";
  const date = new Date(value);
  if (Number.isNaN(date.getTime())) return "-";
  const day = date.getDate();
  return `${day}${ordinalSuffix(day)} ${monthNames[date.getMonth()]}`;
};

const realmAsset = (realm?: number) => {
  if (realm === 1) return "/client/realm/albion.png";
  if (realm === 2) return "/client/realm/midgard.png";
  if (realm === 3) return "/client/realm/hibernia.png";
  return "/client/realm/albion.png";
};

function LoyaltyWindow() {
  const { authStatus } = usePlayerInfo();
  const { data, isLoading, refetch } = useQuery({
    queryKey: ["realm-loyalty"],
    queryFn: getRealmLoyalty,
    refetchInterval: 30000,
  });

  const loyalty = data?.loyalty;
  const realmName = loyalty?.realm ? getRealmName(loyalty.realm) : "None";
  const currentRealm = loyalty?.characterRealm
    ? getRealmName(loyalty.characterRealm)
    : "Unknown";

  return (
    <BTUIWindow
      authStatus={authStatus}
      width={SIZE.Width}
      height={SIZE.Height}
      containerClassName={`bg_152p w-[${SIZE.Width}px] h-[${SIZE.Height}px]`}
      type={WindowType.Loyalty}
    >
      <div className="h-full w-full select-none overflow-hidden pb-[28px] pl-[22px] pr-[42px] pt-[38px] text-white ysabeau">
        <div className="grid h-full grid-cols-[245px_minmax(0,1fr)] gap-[12px]">
          <div className={`${panelClass} h-full p-[12px]`}>
            <div className="flex h-[70px] items-center gap-[12px] border-b border-[#5d5039]/70 pb-[12px]">
              <div className="flex h-[58px] w-[58px] shrink-0 items-center justify-center border border-[#6a5a3a] bg-black/50 p-[5px] shadow-[inset_0_0_12px_rgba(0,0,0,0.75)]">
                <img
                  src={realmAsset(loyalty?.realm || loyalty?.characterRealm)}
                  alt=""
                  draggable={false}
                  className="h-full w-full object-contain opacity-90"
                />
              </div>
              <div className="min-w-0 text-left">
                <div
                  className={`ysabeauBold text-[23px] leading-[24px] ${brassText}`}
                >
                  Realm Loyalty
                </div>
                <div className="mt-[3px] truncate text-[12px] text-[#8f8678]">
                  Oath status and realm locks
                </div>
              </div>
            </div>

            <div className="mt-[15px] space-y-[9px] text-[14px] leading-tight">
              <Info label="Status" value={loyalty?.status || "Loading"} />
              <Info label="Loyal Realm" value={realmName} />
              <Info label="Current Realm" value={currentRealm} />
              <Info
                label="Launcher Device"
                value={loyalty?.hasDevice ? "Verified" : "Missing"}
              />
              <Info
                label="Character Level"
                value={loyalty ? loyalty.characterLevel.toString() : "-"}
              />
            </div>

            <div className="mt-[20px] flex h-[36px] items-center justify-center border-t border-[#30291e] pt-[14px]">
              <DAoCButton onClick={() => refetch()} className="w-[120px] py-1">
                Refresh
              </DAoCButton>
            </div>
          </div>

          <div className={`${panelClass} h-full min-w-0 p-[12px]`}>
            {isLoading && (
              <div className="pt-[120px] text-center text-[16px] text-neutral-300">
                Reading oath records...
              </div>
            )}

            {!isLoading && loyalty && (
              <div className="grid h-full grid-rows-[auto_142px_minmax(0,1fr)] gap-[10px]">
                {loyalty.conflictStatus && (
                  <div className="border border-[#8c4a3b] bg-[#2a100d]/70 p-[9px] text-[13px] leading-[15px] text-[#f0c3b8]">
                    Multiple accounts on this machine have active loyalty in
                    different realms. Warning expires{" "}
                    {fmt(loyalty.warningExpiresAt)}.
                  </div>
                )}
                {!loyalty.conflictStatus && (
                  <div className="border border-[#3d3628] bg-black/25 px-[10px] py-[8px] text-[13px] leading-[15px] text-[#b9ae9c]">
                    This record applies to the launcher device and the current
                    account.
                  </div>
                )}

                <div className="grid grid-cols-[minmax(0,1fr)_minmax(0,1fr)] gap-[10px]">
                  <Panel title="Declaration">
                    <Info label="Declared" value={fmt(loyalty.declaredAt)} />
                    <Info
                      label="Same Realm"
                      value={fmt(loyalty.canRedeclareSameRealmAt)}
                    />
                    <Info
                      label="Other Realm"
                      value={fmt(loyalty.canDeclareOtherRealmAt)}
                    />
                  </Panel>

                  <Panel title="Available Perks">
                    <Perk
                      text="Reduced /advice cooldown"
                      active={loyalty.isActive}
                    />
                    <Perk text="Loyalty title" active={loyalty.isActive} />
                    <Perk text="Crafting bonuses" active={false} />
                    <Perk text="Keep reward bonuses" active={false} />
                  </Panel>
                </div>

                <div className="border border-[#3c3220] bg-black/35 p-[10px] text-[15px] leading-[18px] shadow-[inset_0_1px_0_rgba(255,255,255,0.035)]">
                  {loyalty.isActive ? (
                    <div>
                      Your account is sworn to{" "}
                      <span className={brassText}>{realmName}</span>. Other
                      realm characters are locked while loyalty is active.
                    </div>
                  ) : loyalty.canDeclare ? (
                    <div>
                      You can declare loyalty to{" "}
                      <span className={brassText}>{currentRealm}</span> with{" "}
                      <span className={brassText}>/loyalty declare</span>.
                    </div>
                  ) : (
                    <div>{loyalty.declareBlockedReason}</div>
                  )}

                  <div className={`mt-[11px] text-[13px] ${mutedText}`}>
                    Use /loyalty break and /loyalty confirm to leave an active
                    oath. Breaking loyalty starts the realm cooldowns.
                  </div>
                </div>
              </div>
            )}
          </div>
        </div>
      </div>
    </BTUIWindow>
  );
}

function Info({ label, value }: { label: string; value: string }) {
  return (
    <div className="grid min-h-[22px] grid-cols-[minmax(0,1fr)_auto] items-center gap-[8px]">
      <span className={`min-w-0 text-left ${mutedText}`}>{label}</span>
      <span className="min-w-0 whitespace-nowrap text-right text-[#eee4d0]">
        {value}
      </span>
    </div>
  );
}

function Panel({ title, children }: { title: string; children: ReactNode }) {
  return (
    <div className="h-[142px] border border-[#3c3220] bg-black/35 p-[10px] shadow-[inset_0_1px_0_rgba(255,255,255,0.035)]">
      <div
        className={`ysabeauBold mb-[8px] border-b border-[#403725] pb-[5px] text-[16px] leading-[18px] ${brassText}`}
      >
        {title}
      </div>
      <div className="space-y-[5px] text-[12px]">{children}</div>
    </div>
  );
}

function Perk({ text, active }: { text: string; active: boolean }) {
  return (
    <div className="grid h-[20px] grid-cols-[13px_minmax(0,1fr)] items-center gap-[8px]">
      <span
        className={`block h-[10px] w-[10px] border shadow-[inset_0_0_0_1px_rgba(0,0,0,0.7)] ${
          active
            ? "border-[#7ea36d] bg-[#476f3e]"
            : "border-[#5f584e] bg-black/70"
        }`}
      />
      <span
        className={`min-w-0 text-left leading-[14px] ${
          active ? "text-[#eee4d0]" : "text-[#766f65]"
        }`}
      >
        {text}
      </span>
    </div>
  );
}

export default LoyaltyWindow;
