import "../shared.css";
import { useState } from "react";

import { WindowType } from "../../util";
import {
  BTPanel,
  BTWindowShell,
  BTTabs,
  BTVerticalTabs,
  type BTUITabItem,
} from "../design-system";

const SIZE = {
  Width: 943,
  Height: 700,
};

const iconBase = "/client/btui/tabs/icons";

const defaultTabs: BTUITabItem[] = [
  { value: "quests", label: "Quests", icon: `${iconBase}/icon_quest.png` },
  { value: "journal", label: "Journal", icon: `${iconBase}/icon_journal.png` },
  { value: "crafting", label: "Crafting", icon: `${iconBase}/icon_craft.png` },
  { value: "skills", label: "Skills", icon: `${iconBase}/icon_skills.png` },
  { value: "realm", label: "Realm", icon: `${iconBase}/icon_realm.png` },
  { value: "options", label: "Options", icon: `${iconBase}/icon_options.png` },
];

const primaryTabs = defaultTabs.slice(0, 5);

const manyTabs: BTUITabItem[] = [
  "General",
  "Combat",
  "Skills",
  "Inventory",
  "Crafting",
  "Quests",
  "Journal",
  "Realm",
  "Social",
  "Options",
  "Help",
].map((label) => ({ value: label.toLowerCase(), label }));

function SectionLabel({ children }: { children: string }) {
  return (
    <div className="px-[2px] font-['Ysabeau_Office',Georgia,serif] text-[13px] font-semibold uppercase tracking-[3px] text-[#cbb994]">
      {children}
    </div>
  );
}

function UITest() {
  const [activeDefaultTab, setActiveDefaultTab] = useState("quests");
  const [activeCompactTab, setActiveCompactTab] = useState("quests");
  const [activeManyTab, setActiveManyTab] = useState("general");
  const [activeVerticalTab, setActiveVerticalTab] = useState("quests");

  return (
    <BTWindowShell
      background="primary"
      width={SIZE.Width}
      height={SIZE.Height}
      type={WindowType.UITest}
      containerClassName={`bg_152p w-[${SIZE.Width}px] h-[${SIZE.Height}px]`}
      contentClassName="h-full w-full p-[34px_36px_30px_28px] text-white"
    >
      <div className="grid h-full w-full grid-rows-[auto_auto_1fr] gap-[18px] overflow-hidden">
        <div className="flex items-start justify-between">
          <div>
            <h1 className="font-['Ysabeau_Office',Georgia,serif] text-[28px] font-semibold uppercase leading-none tracking-[4px] text-[#e8d6b8]">
              BTTabs
            </h1>
            <div className="mt-[7px] text-[14px] text-[#aaa39b]">
              Classic BTUI tab chrome, sliced for flexible window layouts.
            </div>
          </div>
          <div className="text-right text-[12px] uppercase tracking-[3px] text-[#8c847b]">
            UITest
          </div>
        </div>

        <div className="grid gap-[8px]">
          <SectionLabel>Default</SectionLabel>
          <BTTabs
            barLength="long"
            tabs={primaryTabs}
            value={activeDefaultTab}
            onValueChange={setActiveDefaultTab}
            onClose={() => setActiveDefaultTab("quests")}
          />
        </div>

        <div className="grid min-h-0 grid-rows-[auto_auto_auto_auto_1fr] gap-[12px] overflow-hidden">
          <div className="grid gap-[8px]">
            <SectionLabel>Compact</SectionLabel>
            <BTTabs
              size="compact"
              barLength="long"
              tabs={primaryTabs}
              value={activeCompactTab}
              onValueChange={setActiveCompactTab}
              onClose={() => setActiveCompactTab("quests")}
            />
          </div>

          <div className="grid gap-[8px]">
            <SectionLabel>Bare Container</SectionLabel>
            <BTTabs
              size="compact"
              barLength="long"
              tabs={primaryTabs}
              value={activeDefaultTab}
              onValueChange={setActiveDefaultTab}
              onClose={() => setActiveDefaultTab("quests")}
            />
          </div>

          <div className="grid grid-cols-[minmax(0,1fr)_300px] gap-[14px]">
            <div className="grid gap-[8px]">
              <SectionLabel>Disabled</SectionLabel>
              <BTTabs
                barLength="medium"
                tabs={[
                  { value: "quests", label: "Quests" },
                  { value: "journal", label: "Journal", disabled: true },
                  { value: "skills", label: "Skills" },
                ]}
                value="quests"
                onValueChange={() => {}}
              />
            </div>
            <div className="grid gap-[8px]">
              <SectionLabel>Short</SectionLabel>
              <BTTabs
                size="compact"
                barLength="short"
                className="w-[300px]"
                tabs={[
                  { value: "wide", label: "Wide" },
                  { value: "short", label: "Short" },
                ]}
                value="wide"
                onValueChange={() => {}}
              />
            </div>
          </div>

          <div className="grid gap-[8px]">
            <SectionLabel>Scalable</SectionLabel>
            <BTTabs
              size="compact"
              barLength="long"
              tabs={manyTabs.slice(0, 6)}
              value={activeManyTab}
              onValueChange={setActiveManyTab}
              onClose={() => setActiveManyTab("general")}
            />
          </div>

          <BTPanel
            variant="framed"
            className="min-h-0 overflow-hidden border-[#3f3932]/70 bg-black/35 p-[14px]"
          >
            <div className="grid h-full grid-cols-[188px_minmax(0,1fr)] gap-[14px]">
              <div className="border-r border-[#3b3530]/70 pr-[14px]">
                <BTVerticalTabs
                  size="compact"
                  tabs={[
                    ...primaryTabs.slice(0, 4),
                    { value: "options", label: "Options", disabled: true },
                  ]}
                  value={activeVerticalTab}
                  onValueChange={setActiveVerticalTab}
                />
              </div>
              <div className="min-w-0">
                <div className="flex items-center gap-[12px]">
                  <div className="h-[42px] w-[42px] border border-[#4d463f] bg-black/50" />
                  <div className="min-w-0">
                    <div className="text-[18px] font-semibold text-[#e8d9c0]">
                      {primaryTabs.find(
                        (tab) => tab.value === activeVerticalTab,
                      )?.label ?? "Quests"}
                    </div>
                    <div className="text-[13px] text-[#aaa098]">
                      Vertical tab navigation for narrow BTUI surfaces
                    </div>
                  </div>
                </div>
                <div className="mt-[18px] border-t border-[#2b2723] pt-[14px] text-[14px] leading-[1.55] text-[#bbb2a8]">
                  Vertical tabs use the same item model, active state, disabled
                  state, icons, and 9-sliced button chrome as BTTabs.
                </div>
              </div>
            </div>
          </BTPanel>
        </div>
      </div>
    </BTWindowShell>
  );
}

export default UITest;
