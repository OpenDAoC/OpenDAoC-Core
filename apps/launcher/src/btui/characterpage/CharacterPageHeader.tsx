import { PlayerInfo } from "../api/player";
import { getRealmName } from "../../util";
import { handleOpenLink } from "../../websockets/handlers/OpenLinkHandler";

interface CharacterPageHeaderProps {
  playerInfo: PlayerInfo;
}

function CharacterPageHeader({ playerInfo }: CharacterPageHeaderProps) {
  return (
    <div className="rounded-md border border-[#5b4a27] bg-[rgba(24,17,8,0.82)] px-4 py-3 shadow-[inset_0_1px_0_rgba(255,223,140,0.08)]">
      <div className="flex items-start justify-between gap-4">
        <div>
          <div className="text-[20px] font-serif leading-none text-[#e5c56d]">
            {playerInfo.name || "Character"}
          </div>
          <div className="mt-1 text-[12px] uppercase text-[#9c8450]">
            <button
              type="button"
              title="Open character planner"
              aria-label={`Open character planner for ${playerInfo.className}`}
              className="cursor-pointer rounded-sm underline decoration-dotted underline-offset-2 hover:text-gray-100 focus-visible:outline focus-visible:outline-1 focus-visible:outline-offset-2 focus-visible:outline-gray-300"
              onClick={() =>
                void handleOpenLink({
                  Link: "charbuilder",
                  Param: String(playerInfo.classId),
                })
              }
            >
              {playerInfo.className}
            </button>{" "}
            · {getRealmName(playerInfo.realm)}
          </div>
        </div>
        <div className="grid grid-cols-3 gap-2 text-right text-[11px] text-[#d8c89a]">
          <div className="rounded border border-[#4c3d21] bg-[rgba(10,8,3,0.65)] px-2 py-1">
            <div className="text-[#8f7a49]">Level</div>
            <div className="text-[16px] leading-none text-[#f2e6bc]">
              {playerInfo.level}
            </div>
          </div>
          <div className="rounded border border-[#4c3d21] bg-[rgba(10,8,3,0.65)] px-2 py-1">
            <div className="text-[#8f7a49]">Realm Rank</div>
            <div className="text-[16px] leading-none text-[#f2e6bc]">
              {playerInfo.realmLevel ?? 0}
            </div>
          </div>
          <div className="rounded border border-[#4c3d21] bg-[rgba(10,8,3,0.65)] px-2 py-1">
            <div className="text-[#8f7a49]">Spec Page</div>
            <div className="text-[16px] leading-none text-[#f2e6bc]">
              {playerInfo.activeSpecSwapId ?? 1}
            </div>
          </div>
        </div>
      </div>
    </div>
  );
}

export default CharacterPageHeader;
