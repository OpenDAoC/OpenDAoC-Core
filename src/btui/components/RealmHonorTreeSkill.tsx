import Tooltip from "rc-tooltip";
import { getItemImageUrl2 } from "../../util";
import { RealmHonorSkill } from "../../hooks/useGetRealmHonorSkills";
import { buyRealmHonorSkill } from "../api/player";

interface Props {
    children?: React.ReactElement;
    skill: RealmHonorSkill; 
    model: number;
    has: boolean;
    refetchSkills: () => void;
}

export default function RealmHonorTreeSkill({ skill , model, has, refetchSkills }: Props) {

    const onClickSkill = async() => {
        if (has) return;
         await buyRealmHonorSkill(skill)
        refetchSkills();
    }
    return (
        <Tooltip overlayClassName='pop-in pointer-events-none' destroyTooltipOnHide={true} placement="top" trigger={['hover']} overlay={<RealmHonorTreeSkillTooltip name={skill.name} description={skill.description} />}>
            <button onClick={onClickSkill} className=" ">
                <div className={` cursor-pointer rounded-xl w-12 h-12 bg-neutral-900 border-2 border border-yellow-800 relative shadow-xl`} style={{ background: getItemImageUrl2(model, 1.5), filter: has ? '' : `brightness(0.5)` }}>
                    <div className="absolute bottom-[-3px] right-[-1px] font-bold text-xl blackshadow">1</div>
                </div>
            </button>
        </Tooltip>

    )

}

export function RealmHonorTreeSkillTooltip({ description, name }: { name: string, description: string }) {

    return (
        <div className="px-2 py-1 bg-black border border-gray-500 rounded-md w-42 text-left">
            <div className="text-sm font-bold">{name}</div>
            <div>{description}</div>
        </div>
    )
}