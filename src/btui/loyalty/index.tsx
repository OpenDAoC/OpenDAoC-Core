import "./../shared.css";
import "./../components/tooltip.css";

import type { CSSProperties, ReactNode } from "react";
import { useQuery } from "@tanstack/react-query";
import { getRealmName, WindowType } from "../../util";
import { getRealmLoyalty } from "../api/player";
import { usePlayerInfo } from "../components/PlayerInfoProvider";
import { FaSyncAlt } from "react-icons/fa";
import BTUIWindow from "../components/BTUIWindow";
import {
  BTChip,
  BTContentWell,
  BTEmptyState,
  BTHeaderBar,
  BTHeaderTitle,
  BTIconTextButton,
  BTPanel,
  BTProgressBar,
} from "../design-system";

const SIZE = {
  Width: 670,
  Height: 470,
};

const accentText = "text-slate-200";
const mutedText = "text-neutral-400";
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
  const { data, isLoading, isFetching, refetch } = useQuery({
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
        "Enables the third specialization page while loyal. It costs 25 gold until your second invested respec stone.",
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
      type={WindowType.Loyalty}
      containerClassName=""
      showCornerIcons
    >
      <div className="ysabeau w-full">
        <div
          className="relative nine-slice-frame select-none text-white"
          style={
            {
              width: SIZE.Width,
              height: SIZE.Height,
              "--nine-slice-border": "7px",
            } as CSSProperties
          }
        >
          <div className="h-full w-full overflow-hidden">
            <div className="grid h-full grid-cols-[251px_minmax(0,1fr)] gap-[7px]">
              <BTPanel variant="framed" className="flex h-full flex-col p-0">
                <BTHeaderBar
                  surface="solid"
                  className="h-[76px] justify-center gap-0 px-3"
                >
                  <div className="-ml-[22px] flex h-[75px] w-[75px] shrink-0 items-center justify-center bg-black/50 p-[5px] shadow-[inset_0_0_12px_rgba(0,0,0,0.75)]">
                    <img
                      src={realmAsset(
                        loyalty?.realm || loyalty?.characterRealm,
                      )}
                      alt=""
                      draggable={false}
                      className="h-full w-full object-contain opacity-90"
                    />
                  </div>
                  <div className="-ml-[3px] min-w-0 text-left">
                    <BTHeaderTitle className="text-[23px] leading-[24px]">
                      Realm Loyalty
                    </BTHeaderTitle>
                    <div className="mt-[3px] truncate text-[13px] text-neutral-500">
                      Oath status and realm locks
                    </div>
                  </div>
                </BTHeaderBar>

                <BTContentWell
                  surface="solid"
                  className="m-3 mb-0 flex-1 px-3 py-[10px] text-[14px] leading-tight"
                >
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
                </BTContentWell>

                <div className="mt-3 flex h-[50px] items-center justify-center border-t border-neutral-800 bg-black px-3">
                  <BTIconTextButton
                    height={30}
                    className="w-[120px]"
                    icon={
                      <FaSyncAlt className={isFetching ? "animate-spin" : ""} />
                    }
                    onClick={() => refetch()}
                  >
                    Refresh
                  </BTIconTextButton>
                </div>
              </BTPanel>

              <BTPanel
                variant="framed"
                className="h-full min-w-0 overflow-hidden p-3"
              >
                {isLoading && (
                  <BTEmptyState className="h-full text-[16px] text-neutral-300">
                    Reading oath records...
                  </BTEmptyState>
                )}

                {!isLoading && loyalty && (
                  <div className="grid h-full grid-rows-[44px_110px_minmax(0,1fr)] gap-[8px]">
                    {loyalty.conflictStatus && (
                      <BTContentWell
                        surface="solid"
                        className="overflow-hidden border-red-400/40 bg-red-950/35 px-[9px] py-[5px] text-[14px] leading-[16px] text-red-100"
                      >
                        Device loyalty conflict. Play warning{" "}
                        {loyalty.warningExpiresAt
                          ? `expires ${fmt(loyalty.warningExpiresAt)}`
                          : "starts only after entering another realm"}
                        .
                      </BTContentWell>
                    )}
                    {!loyalty.conflictStatus && (
                      <BTContentWell
                        surface="solid"
                        className="overflow-hidden px-[9px] py-[5px] text-[14px] leading-[16px] text-neutral-300"
                      >
                        This oath applies to the launcher device and current
                        account.
                      </BTContentWell>
                    )}

                    <div className="grid grid-cols-[minmax(0,1fr)_minmax(0,1fr)] gap-[10px]">
                      <Panel title="Declaration">
                        <Info
                          label="Declared"
                          value={fmt(loyalty.declaredAt)}
                        />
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

                    <BTContentWell
                      surface="solid"
                      className="min-h-0 overflow-hidden p-[8px] text-[14px] leading-[16px]"
                    >
                      {loyalty.isActive ? (
                        <div>
                          <span className={accentText}>
                            {loyalty.tierName || "Loyalist I"}
                          </span>{" "}
                          sworn to{" "}
                          <span className={accentText}>{realmName}</span>. Realm
                          lock active.
                        </div>
                      ) : loyalty.canDeclare ? (
                        <div>
                          Declare loyalty to{" "}
                          <span className={accentText}>{currentRealm}</span>{" "}
                          with{" "}
                          <span className={accentText}>/loyalty declare</span>.
                        </div>
                      ) : (
                        <div className="line-clamp-2">
                          {loyalty.declareBlockedReason}
                        </div>
                      )}

                      <div
                        className={`mt-[5px] text-[14px] leading-[16px] ${mutedText}`}
                      >
                        Daily points: play, group 3+ for 15 minutes, meet one
                        new player. <span className={accentText}>II: 50</span>,{" "}
                        <span className={accentText}>V: 500</span>.
                      </div>

                      <div className="mt-[4px] grid grid-cols-3 gap-[4px] text-[14px] leading-[16px]">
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

                      <div className="mt-[5px] border-t border-neutral-800 pt-[5px]">
                        <div
                          className={`ysabeauBold mb-[4px] text-[12px] leading-[13px] ${accentText}`}
                        >
                          Tier Benefits
                        </div>
                        <div className="space-y-[2px] text-[14px]">
                          {tierBenefits.map((tier) => (
                            <TierBenefitRow key={tier.tier} tier={tier} />
                          ))}
                        </div>
                      </div>
                    </BTContentWell>
                  </div>
                )}
              </BTPanel>
            </div>
          </div>
        </div>
      </div>
    </BTUIWindow>
  );
}

function Info({ label, value }: { label: string; value: string }) {
  return (
    <div className="grid min-h-[22px] grid-cols-[minmax(0,1fr)_auto] items-center gap-[8px] border-b border-neutral-900/75 last:border-b-0">
      <span className={`min-w-0 text-left ${mutedText}`}>{label}</span>
      <span className="min-w-0 whitespace-nowrap text-right text-neutral-100">
        {value}
      </span>
    </div>
  );
}

function Panel({ title, children }: { title: string; children: ReactNode }) {
  return (
    <BTContentWell surface="solid" className="h-[110px] p-[7px]">
      <div
        className={`ysabeauBold mb-[4px] border-b border-neutral-800 pb-[3px] text-[14px] leading-[15px] ${accentText}`}
      >
        {title}
      </div>
      <div className="space-y-[2px] text-[14px]">{children}</div>
    </BTContentWell>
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
    <div className="grid min-h-[18px] grid-cols-[62px_minmax(0,1fr)_54px] items-center gap-[5px]">
      <span
        className={`truncate text-left leading-[16px] ${
          tier.isUnlocked ? "text-neutral-100" : "text-neutral-500"
        }`}
      >
        {tier.tierName}
      </span>
      <span className="min-w-0 truncate text-left leading-[16px] text-neutral-500">
        {tier.benefits.join(", ")}
      </span>
      <BTChip
        surface="flat"
        tone={tier.isUnlocked ? "highlight" : "soft"}
        className="inline-flex justify-center px-[5px] py-[1px] text-[14px] leading-[16px]"
      >
        {tier.isUnlocked ? "Open" : "Locked"}
      </BTChip>
    </div>
  );
}

function DailyPoint({ label, earned }: { label: string; earned?: boolean }) {
  return (
    <BTChip
      surface="flat"
      tone={earned ? "highlight" : "soft"}
      className={`inline-flex w-full justify-center px-[4px] py-[2px] text-[14px] leading-[16px] ${
        earned
          ? "!border-green-400/35 !bg-green-950/35 !text-green-100"
          : "!border-neutral-700/45 !bg-black/30 !text-neutral-500"
      }`}
    >
      {label}
    </BTChip>
  );
}

function ProgressBar({ percent }: { percent: number }) {
  return (
    <BTProgressBar
      percent={percent}
      surface="flat"
      className="mt-[6px] h-[10px] p-[2px]"
      fillClassName="!bg-slate-400 shadow-[0_0_7px_rgba(148,163,184,0.28)]"
    />
  );
}

export default LoyaltyWindow;
