import { create } from "zustand";
import { eCraftingSkill, WindowType } from "../util";
import { MapMarker } from "../models/Quest";

interface ClientState {
    chosenCraftSkill: eCraftingSkill;
    setChosenCraftSkill: (skill: eCraftingSkill) => void;
    isWindowActive: boolean;
    setIsGameWindowActive: (state: boolean) => void;
    setIsBTUIWindowActive: (state: boolean) => void;

    token: string;
    setToken: (t: string) => void;
    messages: Array<any>;
    setMessages: (t: Array<any>) => void;
    windowScales: { window: WindowType; scale: number }[];
    config: any;
    setConfig: (config: any) => void;
    stateMarkers: MapMarker[];
    setStateMarkers: (markers: MapMarker[]) => void;

    isInInput: boolean;
    setIsInInput: (state: boolean) => void;
}
export const useClientStore = create<ClientState>((set) => ({
    chosenCraftSkill: eCraftingSkill.BasicCrafting,
    setChosenCraftSkill: (newVal: eCraftingSkill) => {
        set({ chosenCraftSkill: newVal });
    },
    config: {},
    setConfig: (config: any) => set({ config }),
    isWindowActive: true,
    setIsGameWindowActive: (newVal: boolean) => set({ isWindowActive: newVal }),
    setIsBTUIWindowActive: (newVal: boolean) => set({ isWindowActive: newVal }),
    token: "eyJ0eXAiOiJKV1QiLCJhbGciOiJSUzI1NiJ9.eyJleHAiOjE3MDY0NTE2MTYsImFjY291bnQiOiJnZXNoIiwiY2xhaW0yIjoiY2xhaW0yLXZhbHVlIn0.S2OjAAnb_vyWWB2LHBcNDcm8gn8OhS28tErRrbmUZf5Zsf1boCnfyiKn8HX9DgBhQP6pTV9keEzXO6QddRe-pAXTqrgnrYL84LcFSmfC5td99al-rafijZhNTRFKKUMseP_kPIlSTF0WXAUhjAtCwEkhhRf5CS0Ar2Dv6VUkDYMIKWZy2VkKKDEScMLwlzBmcbH0WNDDmTkLUrx-flUAUfrGNbI_sO3zY_6TpE1pkHevXzdwganI0PrwYHuRs1Cvq_i6kMOS3vBO5gUjH3F43WZAmKetQfH1XvaIJMrRx0qxCH3e26Qf0ASl2m15za6yluWYVEQ0kh-zTnpYADu26A",
    setToken: (t: string) => set({ token: t }),
    messages: [],
    setMessages: (msgs: Array<any>) => set({ messages: msgs }),
    windowScales: [
        {
            window: WindowType.Craft,
            scale: 1,
        },
    ],
    stateMarkers: [],
    setStateMarkers: (markers: MapMarker[]) => set({ stateMarkers: markers }),
    isInInput: false,
    setIsInInput: (state: boolean) => set({ isInInput: state }),
}));
