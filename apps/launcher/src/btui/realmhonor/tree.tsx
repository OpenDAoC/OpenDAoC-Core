import "./../shared.css";
import "./../components/tooltip.css";

import "react-toastify/dist/ReactToastify.css";
import { groupByKey } from "../../util";
import RealmHonorTreeSkill from "../components/RealmHonorTreeSkill";
import {
  RealmHonorSkill,
  useGetRealmHonorSkills,
} from "../../hooks/useGetRealmHonorSkills";
import { useNavigate } from "react-router-dom";

interface Props {
  children?: React.ReactElement;
  category: string;
  goBack: () => void;
}
function RealmHonorTree({ category, goBack }: Props) {
  const { allCategories, refetchSkills, totalPoints, spentPoints } =
    useGetRealmHonorSkills();

  const navigate = useNavigate();

  const chosenCategory = allCategories?.find(
    (a) => a.key === parseInt(category!),
  );

  const groups = chosenCategory
    ? groupByKey(chosenCategory!.skills, "tier")
    : [];
  console.log("[Realm Tree] groups", groups);
  return (
    <div className=" w-full mt-2 ysabeau">
      <button
        className="absolute left-[20px] top-[55px]"
        onClick={() => goBack()}
      >
        <svg
          xmlns="http://www.w3.org/2000/svg"
          fill="none"
          viewBox="0 0 24 24"
          strokeWidth={1.5}
          stroke="currentColor"
          className="size-8"
        >
          <path
            strokeLinecap="round"
            strokeLinejoin="round"
            d="M15.75 19.5 8.25 12l7.5-7.5"
          />
        </svg>
      </button>
      <button
        className="bg-black border border-neutral-800 rounded-md px-4 py-2 absolute right-[30px] top-[55px]"
        onClick={() => navigate(-1)}
      >
        RESPEC
      </button>
      <div className="  hf-[570px]   rounded-md fw-[900px] p-2">
        <div className="flex justify-start items-center w-full text-center flex-col ysabeauBold mb-4 text-xl">
          <div>POINTS AVAILABLE</div>
          <div>{totalPoints - spentPoints}</div>
        </div>

        <div className=" text-left h-[460px] ">
          <div className="ysabeauBold text-xl  bg-black text-left px-4 py-2 mb-1   ">
            {chosenCategory?.name}
          </div>

          <div
            className="  overflow-hidden p-4 h-[420px]"
            style={{
              backgroundImage: "url('/client/card.webp')",
              backgroundSize: "contain",
            }}
          >
            {Object.keys(groups).map((tier: string, groupIndex: number) => (
              <div className="flex flex-wrap justify-center items-start gap-4 mb-4 w-full">
                {groups[tier].map((skill: RealmHonorSkill, index: number) => (
                  <RealmHonorTreeSkill
                    isPreview={false}
                    skill={skill}
                    model={250 + 250 * groupIndex + index}
                    has={skill.playerSkill !== undefined}
                    refetchSkills={refetchSkills}
                  />
                ))}
              </div>
            ))}
          </div>
        </div>
      </div>
    </div>
  );
}
export default RealmHonorTree;
