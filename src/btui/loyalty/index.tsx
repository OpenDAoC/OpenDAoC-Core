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
  if (realm === 1) return "/client/realm/albion.webp";
  if (realm === 2) return "/client/realm/midgard.webp";
  if (realm === 3) return "/client/realm/hibernia.webp";
  return "/client/realm/albion.webp";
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
  const loyaltyPoints = loyalty?.loyaltyPoints ?? 0;
  const nextTierRequirement =
    loyalty?.nextTierPointsRequired ??
    loyalty?.nextTierSocialContactsRequired ??
    0;
  const progressPercent =
    loyalty?.isActive && nextTierRequirement > 0
      ? Math.min(100, Math.round((loyaltyPoints / nextTierRequirement) * 100))
      : loyalty?.isActive
        ? 100
        : 0;
  const defaultPerks = [
    {
      tier: 1,
      tierName: "Loyalist I",
      name: "Realm Oath Status",
      description: "Display your active realm oath and loyalist rank.",
      isUnlocked: Boolean(loyalty?.isActive && (loyalty?.tier ?? 0) >= 1),
    },
    {
      tier: 2,
      tierName: "Loyalist II",
      name: "Loyalist Realm Channel",
      description: "Speak with Loyalist II+ realm-mates in your realm.",
      command: "/loyalist <message>",
      isUnlocked: Boolean(loyalty?.isActive && (loyalty?.tier ?? 0) >= 2),
    },
    {
      tier: 1,
      tierName: "Loyalist I",
      name: "Third Spec Swap",
      description:
        "Allows two invested respec stones to unlock the third specialization page.",
      command: "/spec swap 3",
      isUnlocked: Boolean(loyalty?.isActive && (loyalty?.tier ?? 0) >= 1),
    },
  ];
  const visiblePerkNames = new Set(defaultPerks.map((perk) => perk.name));
  const apiPerks = (loyalty?.perks ?? []).filter((perk) =>
    visiblePerkNames.has(perk.name),
  );
  const displayedPerks = defaultPerks.map(
    (defaultPerk) =>
      apiPerks.find(
        (perk) =>
          perk.tier === defaultPerk.tier && perk.name === defaultPerk.name,
      ) ?? defaultPerk,
  );
  const tierBenefits = [1, 2, 3].map((tier) => {
    const perks = displayedPerks.filter((perk) => perk.tier === tier);
    return {
      tier,
      tierName: perks[0]?.tierName || `Loyalist ${tier}`,
      benefits: perks.map((perk) => perk.name),
      isUnlocked: perks.some((perk) => perk.isUnlocked),
    };
  });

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
              <Info label="Rank" value={loyalty?.tierName || "Unsworn"} />
              <Info label="Points" value={loyaltyPoints.toString()} />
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
              <div className="grid h-full grid-rows-[34px_100px_minmax(0,1fr)] gap-[8px]">
                {loyalty.conflictStatus && (
                  <div className="overflow-hidden border border-[#8c4a3b] bg-[#2a100d]/70 px-[9px] py-[5px] text-[11px] leading-[12px] text-[#f0c3b8]">
                    Device loyalty conflict. Warning expires{" "}
                    {fmt(loyalty.warningExpiresAt)}.
                  </div>
                )}
                {!loyalty.conflictStatus && (
                  <div className="overflow-hidden border border-[#3d3628] bg-black/25 px-[9px] py-[5px] text-[11px] leading-[12px] text-[#b9ae9c]">
                    This oath applies to the launcher device and current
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

                  <Panel title="Loyalist Ladder">
                    <Info
                      label="Current"
                      value={loyalty.tierName || "Unsworn"}
                    />
                    <Info
                      label="Next"
                      value={loyalty.nextTierName || "Complete"}
                    />
                    <Info
                      label="Needed"
                      value={
                        loyalty.nextTierName
                          ? `${loyalty.pointsToNextTier ?? loyalty.socialContactsToNextTier ?? 0} pts`
                          : "-"
                      }
                    />
                    <ProgressBar percent={progressPercent} />
                  </Panel>
                </div>

                <div className="min-h-0 overflow-hidden border border-[#3c3220] bg-black/35 p-[8px] text-[13px] leading-[15px] shadow-[inset_0_1px_0_rgba(255,255,255,0.035)]">
                  {loyalty.isActive ? (
                    <div>
                      <span className={brassText}>
                        {loyalty.tierName || "Loyalist I"}
                      </span>{" "}
                      sworn to <span className={brassText}>{realmName}</span>.
                      Realm lock active.
                    </div>
                  ) : loyalty.canDeclare ? (
                    <div>
                      Declare loyalty to{" "}
                      <span className={brassText}>{currentRealm}</span> with{" "}
                      <span className={brassText}>/loyalty declare</span>.
                    </div>
                  ) : (
                    <div className="line-clamp-2">
                      {loyalty.declareBlockedReason}
                    </div>
                  )}

                  <div
                    className={`mt-[5px] text-[11px] leading-[12px] ${mutedText}`}
                  >
                    Daily points: play, group 3+ for 15 minutes, meet one new
                    player. <span className={brassText}>II: 50</span>,{" "}
                    <span className={brassText}>V: 500</span>.
                  </div>

                  <div className="mt-[4px] grid grid-cols-3 gap-[4px] text-[10px] leading-[11px]">
                    <DailyPoint
                      label="Play"
                      earned={loyalty.todayPlayedPoint}
                    />
                    <DailyPoint
                      label="Group"
                      earned={loyalty.todayGroupedPoint}
                    />
                    <DailyPoint
                      label="New"
                      earned={loyalty.todayNewContactPoint}
                    />
                  </div>

                  <div className="mt-[5px] border-t border-[#332b1f] pt-[5px]">
                    <div
                      className={`ysabeauBold mb-[4px] text-[12px] leading-[13px] ${brassText}`}
                    >
                      Tier Benefits
                    </div>
                    <div className="space-y-[2px] text-[10px]">
                      {tierBenefits.map((tier) => (
                        <TierBenefitRow key={tier.tier} tier={tier} />
                      ))}
                    </div>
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
    <div className="h-[100px] border border-[#3c3220] bg-black/35 p-[7px] shadow-[inset_0_1px_0_rgba(255,255,255,0.035)]">
      <div
        className={`ysabeauBold mb-[4px] border-b border-[#403725] pb-[3px] text-[14px] leading-[15px] ${brassText}`}
      >
        {title}
      </div>
      <div className="space-y-[2px] text-[11px]">{children}</div>
    </div>
  );
}

function TierBenefitRow({
  tier,
}: {
  tier: {
    tierName: string;
    benefits: string[];
    isUnlocked: boolean;
  };
}) {
  return (
    <div className="grid min-h-[16px] grid-cols-[9px_58px_minmax(0,1fr)] items-center gap-[5px]">
      <span
        className={`block h-[7px] w-[7px] border shadow-[inset_0_0_0_1px_rgba(0,0,0,0.7)] ${
          tier.isUnlocked
            ? "border-[#7ea36d] bg-[#476f3e]"
            : "border-[#5f584e] bg-black/70"
        }`}
      />
      <span
        className={`truncate text-left leading-[12px] ${
          tier.isUnlocked ? "text-[#eee4d0]" : "text-[#766f65]"
        }`}
      >
        {tier.tierName}
      </span>
      <span className="min-w-0 truncate text-left leading-[12px] text-[#8f8678]">
        {tier.benefits.join(", ")}
      </span>
    </div>
  );
}

function DailyPoint({ label, earned }: { label: string; earned?: boolean }) {
  return (
    <div
      className={`border px-[4px] py-[2px] text-center ${
        earned
          ? "border-[#6f8d55] bg-[#223719] text-[#d8e7c7]"
          : "border-[#3a3329] bg-black/35 text-[#756d62]"
      }`}
    >
      {label}
    </div>
  );
}

function ProgressBar({ percent }: { percent: number }) {
  return (
    <div className="mt-[6px] h-[10px] border border-[#5a4c35] bg-black/60 p-[2px]">
      <div
        className="h-full bg-[#9d7f39] shadow-[0_0_7px_rgba(213,187,120,0.28)]"
        style={{ width: `${Math.max(0, Math.min(100, percent))}%` }}
      />
    </div>
  );
}

export default LoyaltyWindow;
