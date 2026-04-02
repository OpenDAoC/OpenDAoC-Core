import "./../shared.css";
import BTUIWindow from "../components/BTUIWindow";
import DAoCButton from "../components/DAoCButton";
import { WindowType } from "../../util";
import { useEffect, useState } from "react";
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
  Width: 547,
  Height: 360,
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
    console.log("playerInfo", playerInfo);
    if (hasLoadedBackendDefaults || !playerInfo?.startingStats) {
      console.log("no starting stats");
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

    console.log("set startingStats");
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

  const optimizeStats = () => {
    const distributionPriority: StatKey[] = [
      "Dexterity",
      "Quickness",
      "Piety",
      "Intelligence",
      "Strength",
      "Constitution",
      "Empathy",
      "Charisma",
    ];

    const nextStats: Stats = { ...baseStats };
    let budgetLeft = MAX_SPENDABLE_POINTS;
    let progressed = true;

    while (budgetLeft > 0 && progressed) {
      progressed = false;
      for (const stat of distributionPriority) {
        const currentlyAllocated = nextStats[stat] - baseStats[stat];
        const costToAddOne =
          getAllocationCost(currentlyAllocated + 1) -
          getAllocationCost(currentlyAllocated);

        if (costToAddOne <= budgetLeft) {
          nextStats[stat] += 1;
          budgetLeft -= costToAddOne;
          progressed = true;
        }
      }
    }

    setStats(nextStats);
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

  return (
    <BTUIWindow
      width={SIZE.Width}
      height={SIZE.Height}
      type={WindowType.CharacterCustomiser}
      containerClassName={`bg_152p  w-[${SIZE.Width}px] h-[${SIZE.Height}px]`}
      style={{ width: SIZE.Width, height: SIZE.Height }}
    >
      <div className="h-full w-full flex items-center justify-center bg-transparent select-none">
        <div className="w-full h-full  text-[#e0e0e0]   relative overflow-hidden">
          <div className="pt-5 text-center text-[#d3bc66] text-[18px] sm:text-[22px] font-serif leading-none">
            Attributes
          </div>

          {/* Character Page toggle */}
          <div className="absolute top-3 right-3 flex flex-col items-end gap-1">
            <div className="flex gap-1">
              {([1, 2] as const).map((page) => (
                <button
                  key={page}
                  onClick={() => {
                    if (!isPageSwitching && characterPage !== page)
                      switchPage();
                  }}
                  className={`text-[11px] px-2 py-[2px] border rounded-sm font-serif transition-colors ${
                    characterPage === page
                      ? "border-[#c3a448] text-[#f0d27a] bg-[rgba(195,164,72,0.15)] cursor-default"
                      : "border-[#4a4030] text-[#9a8c6a] bg-transparent hover:border-[#c3a448] hover:text-[#f0d27a] cursor-pointer"
                  } ${isPageSwitching ? "opacity-50 pointer-events-none" : ""}`}
                >
                  P{page}
                </button>
              ))}
            </div>
            {pageError && (
              <div className="text-[9px] text-[#d46b6b] text-right max-w-[100px] leading-tight">
                {pageError}
              </div>
            )}
          </div>

          <div className="px-10 mt-4">
            <div className="flex flex-col gap-2 text-[18px] sm:text-[20px] font-serif leading-[1] ml-[60px]">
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
                    className="grid grid-cols-[20px_52px_20px_1fr] items-center"
                  >
                    <button
                      className={`text-[17px] leading-none font-bold drop-shadow-[0_0_2px_#000] ${
                        canDecrease
                          ? "text-[#f0d27a] hover:text-[#ffe8a8]"
                          : "text-[#8a7c60] cursor-not-allowed"
                      }`}
                      onClick={() => updateStat(stat, -1)}
                      disabled={!canDecrease}
                      aria-label={`Decrease ${stat}`}
                    >
                      ◀
                    </button>
                    <div className="text-right pr-3">{value}</div>
                    <button
                      className={`text-[17px] leading-none font-bold drop-shadow-[0_0_2px_#000] ${
                        canIncrease
                          ? "text-[#f0d27a] hover:text-[#ffe8a8]"
                          : "text-[#8a7c60] cursor-not-allowed"
                      }`}
                      onClick={() => updateStat(stat, 1)}
                      disabled={!canIncrease}
                      aria-label={`Increase ${stat}`}
                    >
                      ▶
                    </button>
                    <div
                      className={`pl-4 ${
                        hasAllocatedPoints ? "text-[#cba91d]" : "text-[#f1f1f1]"
                      }`}
                    >
                      {stat}
                    </div>
                  </div>
                );
              })}
            </div>
          </div>

          <div
            className={`text-center mt-2 text-[12px] ${
              saveError ? "text-[#d46b6b]" : "text-[#9aa38d]"
            }`}
          >
            {saveMessage || " "}
          </div>

          <div className=" mt-[20px] left-0 right-0 px-4 flex items-center justify-between w-full">
            <DAoCButton type="ingame" onClick={resetStats}>
              Reset
            </DAoCButton>

            <div className="text-center   text-[17px] sm:text-[20px] font-serif text-[#f1f1f1] leading-none ">
              {remainingPoints} Points Remaining
            </div>
            <DAoCButton
              type="ingame"
              onClick={saveStats}
              disabled={isSaving || remainingPoints !== 0}
            >
              {isSaving ? "Saving..." : "Apply"}
            </DAoCButton>
          </div>
        </div>
      </div>
    </BTUIWindow>
  );
}

export default CharacterCustomiser;
