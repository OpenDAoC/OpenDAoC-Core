import Tooltip from "rc-tooltip";
import { getItemImageUrl2 } from "../../util";
import { RealmHonorSkill } from "../../hooks/useGetRealmHonorSkills";
import { buyRealmHonorSkill } from "../api/player";

interface Props {
  children?: React.ReactElement;
  skill: RealmHonorSkill;
  model: number;
  has: boolean;
  isPreview: boolean;
  refetchSkills: () => void;
}

export default function RealmHonorTreeSkill({
  skill,
  model,
  has,
  refetchSkills,
  isPreview,
}: Props) {
  const onClickSkill = async () => {
    if (isPreview) return;
    if (has) return;
    await buyRealmHonorSkill(skill);
    refetchSkills();
  };

  const grayOut = !has && skill.error;
  return (
    <Tooltip
      overlayClassName={`pop-in pointer-events-none`}
      destroyTooltipOnHide={true}
      placement="top"
      trigger={!isPreview ? ["hover"] : []}
      overlay={
        <RealmHonorTreeSkillTooltip
          name={skill.name}
          description={skill.description}
          error={skill.error}
        />
      }
    >
      <button onClick={onClickSkill} className=" ">
        <div
          className={` cursor-pointer rounded-xl w-12 h-12 bg-neutral-900 border-2 border border-neutral-500 relative shadow-xl`}
          style={{
            background: getItemImageUrl2(model, 1.5),
            filter: !grayOut ? "" : `brightness(0.5)`,
          }}
        >
          {!isPreview && skill.playerSkill && (
            <div className="absolute  border border-neutral-500 rounded-md bottom-[-9px] right-[-9px] h-[24px] w-[24px] font-bold text-base blackshadow bg-black">
              <div className="alignMiddle2 font-bold">
                {skill.playerSkill?.tier}
              </div>
            </div>
          )}
        </div>
      </button>
    </Tooltip>
  );
}

export function RealmHonorTreeSkillTooltip({
  description,
  name,
  error,
}: {
  name: string;
  description: string;
  error?: string;
}) {
  return (
    <div className="px-2 py-1 bg-black border border-gray-500 rounded-md w-42 text-left">
      <div className="text-sm font-bold">{name}</div>
      <div>{description}</div>
      {error && <div className="text-red-500">{error}</div>}
    </div>
  );
}
