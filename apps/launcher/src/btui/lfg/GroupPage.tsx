import { useState } from "react";
import Tooltip from "rc-tooltip";
import { ActivePosting, ActivePostingsResponse } from "./index";
import { PlayerInfo } from "../api/player";
import { eCharacterClass } from "../../utils/eCharacterClass";
import { getClassBonus } from "./classBonuses";
import DAoCButton from "../components/DAoCButton";
import { BTSelect } from "../design-system";

interface Props {
  activePostings?: ActivePostingsResponse;
  playerInfo?: PlayerInfo;
  onJoin: (postingId: string) => void;
}

function MemberCard({
  member,
}: {
  member: ActivePosting["groupMembers"][number];
}) {
  return (
    <div className="lfg-subpanel p-3 flex justify-between items-center gap-3">
      <div className="text-left">
        <div className="font-bold text-white">
          {member.name}{" "}
          {member.isMe && <span className="text-xs text-sky-300">(You)</span>}
        </div>
        <div className="text-xs text-neutral-400">
          Level {member.level} {eCharacterClass[member.classId]}
        </div>
      </div>
      {getClassBonus(member.classId) && (
        <div className="text-xs text-slate-300 font-medium text-right">
          {getClassBonus(member.classId)}
        </div>
      )}
    </div>
  );
}

export default function GroupPage({ activePostings, onJoin }: Props) {
  const [security, setSecurity] = useState("Open to All");
  const myGroupPosting = activePostings?.postings.find((posting) =>
    posting.groupMembers.some((member) => member.isMe),
  );

  if (myGroupPosting) {
    const amILeader = myGroupPosting.isOwnPosting;
    const memberCount = myGroupPosting.groupMembers.length;

    return (
      <div className="h-full flex flex-col p-5 gap-4">
        <div className="lfg-panel p-5">
          <div className="flex justify-between items-start gap-4 mb-4">
            <div className="text-left">
              <h2 className="text-xl font-bold text-white ysabeauBold">
                My Group
              </h2>
              <div className="text-sm text-neutral-200">
                {myGroupPosting.creatorName}'s party
              </div>
              <div className="mt-1 text-xs text-neutral-400">
                {myGroupPosting.activityType} • {myGroupPosting.groupSize} •{" "}
                {memberCount} member{memberCount === 1 ? "" : "s"}
              </div>
            </div>
            {amILeader && (
              <div className="lfg-subpanel px-3 py-2 flex items-center gap-2">
                <span className="text-[11px] text-slate-300 font-bold uppercase">
                  Security
                </span>
                <BTSelect
                  ariaLabel="Security"
                  className="rounded border border-neutral-600/80 bg-black/30 px-2 py-1 text-xs text-white outline-none focus:border-slate-400/60"
                  value={security}
                  options={[
                    { value: "Open to All", label: "Open to All" },
                    { value: "Private", label: "Private" },
                  ]}
                  onChange={setSecurity}
                />
              </div>
            )}
          </div>

          <div className="grid grid-cols-2 gap-3">
            {myGroupPosting.groupMembers.map((member) => (
              <MemberCard key={member.id} member={member} />
            ))}
          </div>
        </div>
      </div>
    );
  }

  const openGroups = activePostings?.postings || [];

  return (
    <div className="h-full flex flex-col p-5 gap-4">
      <div className="flex justify-between items-center">
        <h2 className="text-xl font-bold text-white ysabeauBold">
          Find a Group
        </h2>
        <Tooltip
          placement="bottom"
          overlay={
            <div className="bg-black p-2 max-w-xs border border-neutral-600 shadow-xl">
              <div className="mb-1 font-bold text-slate-200">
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
          <div className="cursor-help text-xs text-neutral-400 underline decoration-dotted">
            What is Downlevel?
          </div>
        </Tooltip>
      </div>

      <div className="space-y-3 overflow-y-auto flex-1 pr-1">
        {openGroups.length === 0 ? (
          <div className="lfg-empty-state py-10">
            No open groups found. Why not start one yourself?
          </div>
        ) : (
          openGroups.map((posting) => (
            <div
              key={posting.postingId}
              className="lfg-panel p-4 transition-colors hover:border-slate-300/25"
            >
              <div className="flex justify-between items-start gap-4">
                <div className="text-left">
                  <div className="font-bold text-white text-lg">
                    {posting.creatorName}'s Group
                  </div>
                  <div className="mb-2 text-xs text-neutral-400">
                    {posting.activityType} • {posting.groupSize} • Lvl{" "}
                    {posting.minLevel}-{posting.maxLevel}
                  </div>
                  {posting.objective && (
                    <div className="text-sm text-neutral-100 bg-black/20 p-2 rounded mb-2 inline-block">
                      {posting.objective}
                    </div>
                  )}
                </div>
                <DAoCButton
                  onClick={() => onJoin(posting.postingId)}
                  className="text-xs px-3 py-1"
                >
                  View Group
                </DAoCButton>
              </div>

              <div className="flex flex-wrap gap-2 mt-2">
                {posting.groupMembers.map((member) => (
                  <div
                    key={member.id}
                    className="rounded border border-neutral-700/60 bg-black/20 px-2 py-0.5 text-xs text-neutral-300"
                  >
                    {member.name} ({eCharacterClass[member.classId]})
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
