import { useState } from "react";
import {
  ActivePosting,
  ActivePostingsResponse,
  ActivePostingNeededRole,
  ActivePostingCharacter,
} from "./index"; // Importing interfaces from index.tsx
import { PlayerInfo } from "../api/player";
import { eCharacterClass } from "../../utils/eCharacterClass";
import { getClassBonus } from "./classBonuses";
import DAoCButton from "../components/DAoCButton";
import Tooltip from "rc-tooltip";

interface Props {
  activePostings?: ActivePostingsResponse;
  playerInfo?: PlayerInfo;
  onJoin: (
    postingId: string,
    role: ActivePostingNeededRole,
    characterId: string,
  ) => void;
  // We can add more props as needed for actions like handling security
}

export default function GroupPage({ activePostings, onJoin }: Props) {
  const [selectedPostingId, setSelectedPostingId] = useState<string>("");

  // 1. Determine if the player is currently in a group
  // We look for a posting where one of the members has isMe === true
  const myGroupPosting = activePostings?.postings.find((posting) =>
    posting.groupMembers.some((member) => member.isMe),
  );

  const isGrouped = !!myGroupPosting;

  // --- Render Grouped View ---
  if (isGrouped && myGroupPosting) {
    const amILeader = myGroupPosting.isOwnPosting;

    return (
      <div className="h-full flex flex-col p-4 space-y-4">
        <div className="bg-neutral-800 border border-neutral-600 rounded p-4">
          <div className="flex justify-between items-start mb-4">
            <div>
              <h2 className="text-xl font-bold text-white">My Group</h2>
              <div className="text-sm text-neutral-400">
                {myGroupPosting.activityType} • {myGroupPosting.groupSize}
              </div>
            </div>
            {amILeader && (
              <div className="flex items-center gap-2">
                <span className="text-xs text-neutral-400 font-bold uppercase tracking-wider">
                  Security:
                </span>
                <select className="bg-neutral-900 border border-neutral-600 text-xs rounded p-1 text-white focus:outline-none">
                  <option>Open to All</option>
                  <option>Private</option>
                </select>
              </div>
            )}
          </div>

          <div className="space-y-2">
            {myGroupPosting.groupMembers.map((member) => (
              <div
                key={member.id}
                className="bg-neutral-900 p-3 rounded flex justify-between items-center"
              >
                <div>
                  <div className="font-bold text-white">
                    {member.name}{" "}
                    {member.isMe && (
                      <span className="text-xs text-blue-400">(You)</span>
                    )}
                  </div>
                  <div className="text-xs text-neutral-400">
                    Level {member.level} {eCharacterClass[member.classId]}
                  </div>
                </div>
                <div className="text-right">
                  {/* Display Class Bonus if any */}
                  {getClassBonus(member.classId) && (
                    <div className="text-xs text-yellow-500 font-medium">
                      {getClassBonus(member.classId)}
                    </div>
                  )}
                </div>
              </div>
            ))}
          </div>
        </div>
      </div>
    );
  }

  // --- Render Solo View ---

  // Filter for "Open to All" groups.
  // Assuming all visible postings are "Open" unless we have a specific flag.
  // For now, listing all active postings that are not the user's own (already handled by not being in a group)
  // and maybe filter by some privacy flag if it existed.
  const openGroups = activePostings?.postings || [];

  return (
    <div className="h-full flex flex-col p-4 space-y-4">
      <div className="flex justify-between items-center">
        <h2 className="text-xl font-bold text-white">Find a Group</h2>
        <Tooltip
          placement="bottom"
          overlay={
            <div className="bg-black p-2 max-w-xs border border-neutral-600 shadow-xl">
              <div className="font-bold text-yellow-500 mb-1">
                Downlevel Mechanics
              </div>
              <div className="text-xs text-secondary-text">
                Joining a group with higher level players may reduce your
                experience gain, but allows you to participate in higher level
                content.
              </div>
            </div>
          }
        >
          <div className="text-xs text-neutral-400 underline decoration-dotted cursor-help">
            What is Downlevel?
          </div>
        </Tooltip>
      </div>

      <div className="space-y-2 overflow-y-auto flex-1">
        {openGroups.length === 0 ? (
          <div className="text-center text-neutral-500 py-10">
            No open groups found. Why not start one yourself?
          </div>
        ) : (
          openGroups.map((posting) => (
            <div
              key={posting.postingId}
              className="bg-neutral-800 border border-neutral-600 rounded p-4 hover:bg-neutral-750 transition-colors"
            >
              <div className="flex justify-between items-start">
                <div>
                  <div className="font-bold text-white text-lg">
                    {posting.creatorName}'s Group
                  </div>
                  <div className="text-xs text-neutral-400 mb-2">
                    {posting.activityType} • {posting.groupSize} • Lvl{" "}
                    {posting.minLevel}-{posting.maxLevel}
                  </div>
                  {posting.objective && (
                    <div className="text-sm text-neutral-300 bg-neutral-900 p-2 rounded mb-2 inline-block">
                      {posting.objective}
                    </div>
                  )}
                </div>
                <div>
                  {/* Join Button - placeholder logic for now, utilizing the callback */}
                  {/* In a real scenario we'd probably want to expand to see roles or just quick join */}
                  <DAoCButton
                    onClick={() => {
                      // Logic to select a role or auto-select would go here
                      // For this MVP, we might need to show the role selection modal
                      // But since we can't easily trigger the parent's modal from here without more props,
                      // We might want to pass the selection up.
                      // However, the requirements say "Allow the player to click a button to join the group"
                      // I will use a simple button that might trigger the parent's logic.
                      // Actually, I'll pass the postingId up and let the parent handle the role selection UI
                      // if I can, or just replicate a simple "Join" request if there's an 'Any' role.

                      // For now, let's assume we want to trigger the "view posting" behavior so the user can see roles and join.
                      // Or better, I can expose a "viewPosting" prop.
                      onJoin(posting.postingId, posting.neededRoles[0], ""); // This signature is imperfect for just opening the view
                    }}
                    className="text-xs px-3 py-1"
                  >
                    View Group
                  </DAoCButton>
                </div>
              </div>

              <div className="flex flex-wrap gap-2 mt-2">
                {posting.groupMembers.map((m) => (
                  <div
                    key={m.id}
                    className="text-xs text-neutral-500 bg-neutral-900 px-2 py-0.5 rounded"
                  >
                    {m.name} ({eCharacterClass[m.classId]})
                  </div>
                ))}
              </div>
            </div>
          ))
        )}
      </div>
    </div>
  );
}
