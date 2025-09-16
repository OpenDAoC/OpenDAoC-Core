import "./../shared.css";
import "./../components/tooltip.css";

import "react-toastify/dist/ReactToastify.css";
import { getCurrentWebviewWindow } from "@tauri-apps/api/webviewWindow";
import BTUIWindow from "../components/BTUIWindow";
import { WindowType } from "../../util";
import RealmHonorTreeSkill from "../components/RealmHonorTreeSkill";
import { RealmHonorSkill, useGetRealmHonorSkills } from "../../hooks/useGetRealmHonorSkills";
import { useState } from "react";
import RealmHonorTree from "./tree";
function RealmHonorMenu() {
    const { allCategories, refetchSkills } = useGetRealmHonorSkills();
    const onWebsocketMessage = (_message: any) => {};
    const SIZE = {
        Width: 461,
        Height: 790,
    };
    const [chosenCategory, setChosenCategory] = useState<string>("");
    const renderContent = () => {
        if (chosenCategory) {
            return (
                <RealmHonorTree category={chosenCategory} goBack={() => setChosenCategory("")} />
            );
        }

        return (
            <div className=" w-full m-1 mt-2 ysabeau">
                <div className="  hf-[570px]   rounded-md fw-[900px] p-2">
                    <div className="mb-8 text-left px-2 pt-4 leading-none">
                        <div className="ysabeauBold text-2xl">Realm Honor</div>
                        <div>A short description of what Realm Honor is</div>
                    </div>
                    <div className="">
                        {allCategories?.map((category, categoryIndex: number) => (
                            <button
                                onClick={() => setChosenCategory(category.key.toString())}
                                className="hover:bg-neutral-800 hover:text-yellow-500 bg-neutral-900 w-full mb-4 p-2 rounded border border-neutral-700 text-left  leading-none"
                            >
                                <div className=" flex justify-start items-center">
                                    <div className="whitespace-nowrap pr-2 text-lg font-bold  ysabeauBold uppercase  leading-none ">
                                        {category.name}
                                    </div>
                                    {/*<div className="flex-grow h-[1px] bg-neutral-500 w-full"></div>*/}
                                </div>
                                <div className="text-neutral-100">
                                    A short description explaining what this path contains
                                </div>

                                <div className="flex justify-start items-center gap-4 mt-4 pb-4 w-full overflow-hidden">
                                    {/*slots.map((slot) => (
                        <div className="border border-neutral-700 rounded-lg w-16 h-16">
                        </div>
                      ))*/}
                                    {category.skills?.map(
                                        (skill: RealmHonorSkill, index: number) => (
                                            <RealmHonorTreeSkill
                                                isPreview={true}
                                                skill={skill}
                                                model={
                                                    225 * (categoryIndex * 30) +
                                                    index * index +
                                                    categoryIndex * 20
                                                }
                                                has={skill.playerSkill !== undefined}
                                                refetchSkills={refetchSkills}
                                            />
                                        ),
                                    )}
                                </div>
                            </button>
                        ))}
                    </div>
                </div>
            </div>
        );
    };
    return (
        <BTUIWindow
            width={SIZE.Width}
            height={SIZE.Height}
            containerClassName={` w-[${SIZE.Width}px] h-[${SIZE.Height}px]`}
            type={WindowType.RealmHonor}
            onWebsocketMessage={onWebsocketMessage}
        >
            <div id="mainBTUI">
                <div
                    className={`bg_61p w-[${SIZE.Width}px] h-[790px]   pl-[10px] pr-[33px]  select-none pt-[35px] select-none bg-blafck  overflow-y-auto  text-white text-base flex flex-col justify-start items-start gap-4`}
                >
                    <button
                        data-tauri-drag-region
                        className="absolute left-[0px] top-0 w-[20px] h-[20px] cursor-move"
                    ></button>
                    <button
                        onClick={() => getCurrentWebviewWindow().minimize()}
                        className="absolute right-[0px] top-0 w-[30px] h-[30px]"
                    ></button>

                    {renderContent()}
                </div>
            </div>
        </BTUIWindow>
    );
}
export default RealmHonorMenu;
