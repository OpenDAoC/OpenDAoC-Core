import "./../shared.css";
import "./../components/tooltip.css";
import Tooltip from "rc-tooltip";
import BTUIWindow from "../components/BTUIWindow";
import { BTPanel, BTTabsN, BTTextButton } from "../design-system";
import { WindowType } from "../../util";
import { CSSProperties, useEffect, useState } from "react";
import { updatePlayerBaseStats } from "../api/player";
import { usePlayerInfo } from "../components/PlayerInfoProvider";
import { httpGet, httpPost } from "../../http/http";

type StatKey =
  | "Strength"
  | "Constitution"
  | "Dexterity"
  | "Quickness"
  | "Intelligence"
  | "Piety"
  | "Empathy"
  | "Charisma";

type Stats = Record<StatKey, number>;

const FALLBACK_BASE_STATS: Stats = {
  Strength: 50,
  Constitution: 50,
  Dexterity: 70,
  Quickness: 70,
  Intelligence: 60,
  Piety: 60,
  Empathy: 60,
  Charisma: 60,
};

const STAT_ORDER: StatKey[] = [
  "Strength",
  "Constitution",
  "Dexterity",
  "Quickness",
  "Intelligence",
  "Piety",
  "Empathy",
  "Charisma",
];

const MAX_SPENDABLE_POINTS = 30;

const SIZE = {
  Width: 260,
  Height: 440,
};

const getAllocationCost = (allocatedPoints: number) => {
  if (allocatedPoints <= 0) return 0;
  if (allocatedPoints <= 10) return allocatedPoints;
  if (allocatedPoints <= 15) return 10 + (allocatedPoints - 10) * 2;
  return 20 + (allocatedPoints - 15) * 3;
};

function CharacterCustomiser() {
  const { playerInfo } = usePlayerInfo();
  const [baseStats, setBaseStats] = useState<Stats>(FALLBACK_BASE_STATS);
  const [stats, setStats] = useState<Stats>(FALLBACK_BASE_STATS);
  const [hasLoadedBackendDefaults, setHasLoadedBackendDefaults] =
    useState(false);
  const [isSaving, setIsSaving] = useState(false);
  const [saveMessage, setSaveMessage] = useState("");
  const [saveError, setSaveError] = useState(false);

  // Character page state
  const [characterPage, setCharacterPage] = useState<1 | 2>(1);
  const [isPageSwitching, setIsPageSwitching] = useState(false);
  const [pageError, setPageError] = useState("");

  useEffect(() => {
    httpGet("account/home")
      .then((response) => {
        if (response?.accountHome?.characterPage) {
          setCharacterPage(response.accountHome.characterPage as 1 | 2);
        }
      })
      .catch(() => {});
  }, []);

  const switchPage = async () => {
    const newPage: 1 | 2 = characterPage === 1 ? 2 : 1;
    setIsPageSwitching(true);
    setPageError("");
    try {
      const response = await httpPost("account/character-page", {
        page: newPage,
      });
      if (response?.success) {
        setCharacterPage((response.characterPage as 1 | 2) ?? newPage);
      } else {
        setPageError(response?.error || "Failed to switch page.");
      }
    } catch {
      setPageError("Failed to switch page.");
    } finally {
      setIsPageSwitching(false);
    }
  };

  useEffect(() => {
    if (hasLoadedBackendDefaults || !playerInfo?.startingStats) {
      return;
    }

    const startingStats: Stats = {
      Strength: playerInfo.startingStats.strength,
      Constitution: playerInfo.startingStats.constitution,
      Dexterity: playerInfo.startingStats.dexterity,
      Quickness: playerInfo.startingStats.quickness,
      Intelligence: playerInfo.startingStats.intelligence,
      Piety: playerInfo.startingStats.piety,
      Empathy: playerInfo.startingStats.empathy,
      Charisma: playerInfo.startingStats.charisma,
    };

    setBaseStats(startingStats);
    setStats(startingStats);
    setHasLoadedBackendDefaults(true);
  }, [hasLoadedBackendDefaults, playerInfo]);

  const spentPoints = STAT_ORDER.reduce((total, stat) => {
    const allocatedPoints = stats[stat] - baseStats[stat];
    return total + getAllocationCost(allocatedPoints);
  }, 0);
  const remainingPoints = MAX_SPENDABLE_POINTS - spentPoints;

  const updateStat = (stat: StatKey, delta: number) => {
    setSaveMessage("");
    setSaveError(false);
    setStats((current) => {
      const currentValue = current[stat];
      const nextValue = currentValue + delta;
      const nextStats = {
        ...current,
        [stat]: nextValue,
      };
      const nextSpentPoints = STAT_ORDER.reduce((total, currentStat) => {
        const allocatedPoints = nextStats[currentStat] - baseStats[currentStat];
        return total + getAllocationCost(allocatedPoints);
      }, 0);

      // Prevent going lower than base or spending beyond available points.
      if (nextValue < baseStats[stat]) {
        return current;
      }
      if (delta > 0 && nextSpentPoints > MAX_SPENDABLE_POINTS) {
        return current;
      }
      return nextStats;
    });
  };

  const resetStats = () => {
    setStats(baseStats);
    setSaveMessage("");
    setSaveError(false);
  };

  const saveStats = async () => {
    setIsSaving(true);
    setSaveMessage("");
    setSaveError(false);

    try {
      const response = await updatePlayerBaseStats({
        strength: stats.Strength,
        constitution: stats.Constitution,
        dexterity: stats.Dexterity,
        quickness: stats.Quickness,
        intelligence: stats.Intelligence,
        piety: stats.Piety,
        empathy: stats.Empathy,
        charisma: stats.Charisma,
      });

      if (!response?.success) {
        setSaveError(true);
        setSaveMessage(response?.error || "Could not update stats.");
        return;
      }

      setSaveMessage("Stats updated.");
    } catch (_error) {
      setSaveError(true);
      setSaveMessage("Failed to update stats.");
    } finally {
      setIsSaving(false);
    }
  };

  const renderPageTab = (page: "1" | "2") => (
    <Tooltip
      overlayClassName="pop-in pointer-events-none"
      destroyTooltipOnHide={true}
      placement="top"
      trigger={["hover"]}
      overlay={
        <div className="border border-neutral-700/70 bg-black/95 px-[9px] py-[6px] text-[13px] leading-[16px] text-neutral-300 shadow-[0_8px_18px_rgba(0,0,0,0.55)]">
          This character will show up on page {page} in character selection
        </div>
      }
    >
      <span className="inline-block">
        <BTTabsN
          bare
          value={String(characterPage)}
          onValueChange={(next) => {
            if (!isPageSwitching && String(characterPage) !== next)
              void switchPage();
          }}
          tabs={[
            { value: page, label: `Page ${page}`, disabled: isPageSwitching },
          ]}
        />
      </span>
    </Tooltip>
  );

  return (
    <BTUIWindow
      width={SIZE.Width}
      height={SIZE.Height}
      type={WindowType.CharacterCustomiser}
      containerClassName=""
      showCornerIcons
    >
      <div
        className="ysabeau relative nine-slice-frame select-none text-neutral-300"
        style={
          {
            width: SIZE.Width,
            height: SIZE.Height,
            "--nine-slice-border": "8px",
          } as CSSProperties
        }
      >
        <div className="flex h-full w-full flex-col overflow-hidden">
          <div className="relative flex h-[34px] shrink-0 items-center justify-between px-3">
            <div className="relative z-10 flex items-center" />
            <div className="pointer-events-none absolute inset-0 flex items-center justify-center">
              <div className="ysabeauBold text-lg text-white outlineText">
                Attributes
              </div>
            </div>
            <div className="relative z-10 mr-[30px] flex items-center" />
          </div>

          <div className="shrink-0 text-center ysabeauBold text-[15px] text-white outlineText">
            {remainingPoints} Points Remaining
          </div>

          <div className="flex min-h-0 flex-1 items-start gap-3 px-3 pt-2">
            <BTPanel variant="framed" className="w-[220px] px-4 py-3">
              <div className="flex flex-col gap-[6px]">
                {STAT_ORDER.map((stat) => {
                  const value = stats[stat];
                  const hasAllocatedPoints = value > baseStats[stat];
                  const canDecrease = value > baseStats[stat];
                  const currentlyAllocated = value - baseStats[stat];
                  const costToAddOne =
                    getAllocationCost(currentlyAllocated + 1) -
                    getAllocationCost(currentlyAllocated);
                  const canIncrease = remainingPoints >= costToAddOne;

                  return (
                    <div
                      key={stat}
                      className="grid grid-cols-[20px_44px_20px_1fr] items-center"
                    >
                      <button
                        className={`text-[15px] leading-none ${
                          canDecrease
                            ? "text-btgold hover:text-yellow-100"
                            : "cursor-not-allowed text-neutral-600"
                        }`}
                        onClick={() => updateStat(stat, -1)}
                        disabled={!canDecrease}
                        aria-label={`Decrease ${stat}`}
                      >
                        ◀
                      </button>
                      <div className="pr-3 text-right text-[15px]">{value}</div>
                      <button
                        className={`text-[15px] leading-none ${
                          canIncrease
                            ? "text-btgold hover:text-yellow-100"
                            : "cursor-not-allowed text-neutral-600"
                        }`}
                        onClick={() => updateStat(stat, 1)}
                        disabled={!canIncrease}
                        aria-label={`Increase ${stat}`}
                      >
                        ▶
                      </button>
                      <div
                        className={`pl-4 text-sm ${
                          hasAllocatedPoints
                            ? "ysabeauBold text-btgold"
                            : "text-neutral-200"
                        }`}
                      >
                        {stat}
                      </div>
                    </div>
                  );
                })}
              </div>
            </BTPanel>
          </div>

          <div
            className={`h-[18px] text-center text-[13px] ${
              saveError || pageError ? "text-red-400" : "text-neutral-400"
            }`}
          >
            {pageError || saveMessage || " "}
          </div>

          <div className="flex shrink-0 justify-center px-4 pb-3 pt-1">
            <div className="grid grid-cols-[80px_auto] items-center gap-x-3 gap-y-2">
              <BTTextButton
                fullWidth
                onClick={saveStats}
                disabled={isSaving || remainingPoints !== 0}
              >
                {isSaving ? "Saving..." : "Apply"}
              </BTTextButton>
              {renderPageTab("1")}

              <BTTextButton fullWidth onClick={resetStats}>
                Reset
              </BTTextButton>
              {renderPageTab("2")}
            </div>
          </div>
        </div>
      </div>
    </BTUIWindow>
  );
}

export default CharacterCustomiser;
