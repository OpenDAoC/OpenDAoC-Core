import { useEffect, useState } from "react";
import BTUIWindow from "../components/BTUIWindow";
import { GetShortString, WindowType } from "../../util";
import { getCurrentWebviewWindow } from "@tauri-apps/api/webviewWindow";
import { ToastContainer, toast } from "react-toastify";
import { httpGet } from "../../http/http";
import "./../shared.css";
import "react-toastify/dist/ReactToastify.css";

interface Badge {
  key: string;
  name: string;
  description: string;
  dateAwarded: string | null;
  earned: boolean;
  requirements: {
    name: string;
    required: number;
    current: number;
    completed: boolean;
  }[];
}

interface Achievement {
  AchievementName: string;
  Count: number;
  Realm: number;
}

function BadgesPage() {
  const [activeTab, setActiveTab] = useState<"achievements" | "badges">(
    "badges",
  );

  const [badges, setBadges] = useState<Badge[]>([]);
  const [achievements, setAchievements] = useState<Achievement[]>([]);

  const [loadingBadges, setLoadingBadges] = useState<boolean>(true);
  const [loadingAchievements, setLoadingAchievements] = useState<boolean>(true);

  const SIZE = {
    Width: 800,
    Height: 600,
  };

  useEffect(() => {
    fetchBadges();
    fetchAchievements();
  }, []);

  const fetchBadges = async () => {
    setLoadingBadges(true);
    try {
      const response = await httpGet("badges/get");
      if (response && response.success && response.badges) {
        setBadges(response.badges);
      }
    } catch (e) {
      console.error("[Badges] Error fetching badges", e);
    } finally {
      setLoadingBadges(false);
    }
  };

  const fetchAchievements = async () => {
    setLoadingAchievements(true);
    try {
      const response = await httpGet("achievements/get");
      console.log("[Achievements] response", response);
      if (response && response.success && response.achievements) {
        setAchievements(response.achievements);
      }
    } catch (e) {
      console.error("[Achievements] Error fetching achievements", e);
    } finally {
      setLoadingAchievements(false);
    }
  };

  const renderContent = () => {
    if (activeTab === "badges") {
      if (loadingBadges) {
        return (
          <div className="flex-1 flex items-center justify-center text-[#ffd700]">
            Loading Badges...
          </div>
        );
      }
      return (
        <div className="flex-1 overflow-y-auto custom-scrollbar p-2 space-y-1">
          {badges.length === 0 ? (
            <div className="text-center text-gray-400 mt-20">
              No badges found.
            </div>
          ) : (
            badges.map((badge, idx) => (
              <div
                key={idx}
                className={`relative min-h-[80px] w-full group overflow-hidden ${!badge.earned ? "grayscale opacity-75" : ""}`}
              >
                <div className="absolute inset-0  border border-[#6b5536] rounded text-left opacity-90 group-hover:brightness-110 transition-all"></div>
                <div className="relative h-full flex items-start p-2 gap-3">
                  <div className="w-[56px] h-[56px] border border-[#666] bg-black shadow-inner flex-shrink-0 relative mt-1">
                    <img
                      src="/badges/beta.webp"
                      alt="Badge Icon"
                      className="w-full h-full object-cover"
                    />
                  </div>
                  <div className="flex-1 flex flex-col justify-center min-h-[64px]">
                    <div className="flex justify-between items-start">
                      <div
                        className={`font-bold leading-none tracking-wide group-hover:text-white transition-colors ${badge.earned ? "text-[#ffd700]" : "text-gray-400"}`}
                      >
                        {badge.name}
                      </div>
                    </div>
                    <div className="text-sm text-left text-[#b0a090]  line-clamp-2 leading-relaxed">
                      {badge.description}
                    </div>

                    {/* Requirements / Progress */}
                    <div className=" space-y-1">
                      {badge.requirements.map((req, rIdx) => (
                        <div
                          key={rIdx}
                          className="text-[12px] text-gray-400 flex items-center gap-2"
                        >
                          <span
                            className={
                              req.completed ? "text-green-500" : "text-gray-500"
                            }
                          >
                            {req.name}: {req.current} / {req.required}
                          </span>
                          {/* Simple bar */}
                          <div className="w-[100px] h-[4px] bg-[#333] rounded-full overflow-hidden mt-px">
                            <div
                              className={`h-full ${req.completed ? "bg-green-600" : "bg-blue-600"}`}
                              style={{
                                width: `${Math.min(100, (req.current / req.required) * 100)}%`,
                              }}
                            />
                          </div>
                        </div>
                      ))}
                    </div>
                  </div>
                </div>
              </div>
            ))
          )}
        </div>
      );
    }

    // Achievements Tab (Unchanged)
    if (loadingAchievements) {
      return (
        <div className="flex-1 flex items-center justify-center text-[#ffd700]">
          Loading Achievements...
        </div>
      );
    }

    return (
      <div className="flex-1 overflow-y-auto custom-scrollbar p-2 space-y-1">
        {achievements.length === 0 ? (
          <div className="text-center text-gray-400 mt-20">
            No achievements earned yet.
          </div>
        ) : (
          achievements.map((ach, idx) => (
            <div key={idx} className="relative h-[60px] w-full group">
              {/* Slightly different style for simpler achievements */}
              <div className="absolute inset-0 border border-[#6b5536] bg-gradient-to-r from-[#2a2218] to-transparent rounded text-left opacity-90 group-hover:brightness-110 transition-all"></div>

              <div className="relative h-full flex items-center px-3 gap-3">
                {/* Placeholder Icon for Achievement */}
                <div className="w-[40px] h-[40px] border border-[#555] bg-black/50 flex-shrink-0 flex items-center justify-center">
                  <div className="text-[#666] text-xs">ACH</div>
                </div>

                <div className="flex-1 flex items-center justify-between">
                  <div className="font-bold text-[#ffd700] text-sm group-hover:text-white transition-colors">
                    {ach.AchievementName}
                  </div>

                  {ach.Count > 0 && (
                    <div className="bg-[#b8860b]/20 border border-[#b8860b]/40 px-2 py-0.5 rounded textxs text-[#ffd700]">
                      x{ach.Count}
                    </div>
                  )}
                </div>
              </div>
            </div>
          ))
        )}
      </div>
    );
  };

  return (
    <BTUIWindow
      width={SIZE.Width}
      height={SIZE.Height}
      type={WindowType.Badges}
      containerClassName={`bg_152p w-[${SIZE.Width}px] h-[${SIZE.Height}px]`}
    >
      <div
        id="mainBTUI"
        className="relative w-full h-full text-white select-none overflow-hidden"
      >
        <ToastContainer />

        {/* Header / Drag Area */}
        <div className="absolute top-0 left-0 w-full h-[50px] flex items-center justify-between px-2 z-10">
          <div
            data-tauri-drag-region
            className="w-full h-full absolute top-0 left-0 cursor-move"
          />
          <div
            className="z-20 ml-auto cursor-pointer"
            onClick={() => getCurrentWebviewWindow().hide()}
          ></div>
        </div>
        <button
          onClick={() => getCurrentWebviewWindow().hide()}
          className="absolute right-[0px] top-0 w-[40px] h-[40px] z-50 cursor-pointer hover:bg-white/10"
        ></button>

        <div className="pt-2 px-6 h-full flex flex-col">
          {/* Top Title Bar Area mimicking the frame */}
          <div className="h-[60px] flex items-end justify-center pb-2 relative gap-4">
            {/* Tabs */}
            {/*<div 
                onClick={() => setActiveTab("achievements")}
                className={`cursor-pointer pb-1 text-lg font-bold outlineText tracking-wider transition-colors border-b-2 ${activeTab === "achievements" ? "text-[#ffd700] border-[#ffd700]" : "text-gray-500 border-transparent hover:text-gray-300"}`}
             >
               Achievements
             </div>*/}
            <div
              onClick={() => setActiveTab("badges")}
              className={`cursor-pointer pb-1 text-lg font-bold outlineText tracking-wider transition-colors border-b-2 ${activeTab === "badges" ? "text-[#ffd700] border-[#ffd700]" : "text-gray-500 border-transparent hover:text-gray-300"}`}
            >
              Badges
            </div>
          </div>

          <div className="mt-2 flex-1 flex flex-row overflow-hidden border-t border-[#444]">
            {/* Sidebar (Fake for now to match look)  
            <div className="w-[200px] bg-black/40 border-r border-[#444] flex flex-col gap-1 p-2 pt-4 hidden md:flex">
               {["Summary", "Character", "Quests", "Exploration", "PvP", "Dungeons", "Professions"].map(cat => (
                  <div key={cat} className={`px-4 py-1 text-sm ${cat === "Summary" ? "text-white bg-[#b8860b]/20 border border-[#b8860b]/30 rounded" : "text-[#9d9d9d] hover:text-[#ffd700]"}`}>
                    {cat}
                  </div>
               ))}
            </div>*/}

            {/* Main List Area */}
            <div className="flex-1 flex flex-col bg-f[#111]">
              {/* Search/Filter Bar */}
              <div className="h-[40px] bg-[#1a1a1a] border-b border-[#333] flex items-center px-4 justify-between">
                <div className="text-[#ffd700] text-sm">
                  {activeTab === "achievements"
                    ? "My Achievements"
                    : "My Badges"}
                </div>
                <div className="bg-black border border-[#444] rounded px-2 py-0.5 text-xs text-gray-500 w-[150px]">
                  Search...
                </div>
              </div>

              {renderContent()}
            </div>
          </div>
        </div>
      </div>
    </BTUIWindow>
  );
}

export default BadgesPage;
