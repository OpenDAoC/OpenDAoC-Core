import type { Meta, StoryObj } from "@storybook/react-vite";
import { useState } from "react";

import { BTTabs, BTTabsN, BTVerticalTabs, type BTUITabItem } from "./index";

const iconBase = "/client/btui/tabs/icons";

const iconTabs: BTUITabItem[] = [
  { value: "quests", label: "Quests", icon: `${iconBase}/icon_quest.png` },
  { value: "journal", label: "Journal", icon: `${iconBase}/icon_journal.png` },
  { value: "crafting", label: "Crafting", icon: `${iconBase}/icon_craft.png` },
  { value: "skills", label: "Skills", icon: `${iconBase}/icon_skills.png` },
  { value: "realm", label: "Realm", icon: `${iconBase}/icon_realm.png` },
];

const textTabs: BTUITabItem[] = [
  "General",
  "Combat",
  "Skills",
  "Inventory",
  "Crafting",
  "Quests",
].map((label) => ({ value: label.toLowerCase(), label }));

const mockTabs: BTUITabItem[] = [
  { value: "quests", label: "Quests" },
  { value: "journal", label: "Josh you are not here" },
  { value: "crafting", label: "My Craft Orders", disabled: true },
  { value: "skills", label: "Skills" },
  { value: "realm", label: "Realm" },
  { value: "options", label: "Options" },
];

function StoryLabel({ children }: { children: string }) {
  return (
    <div className="px-[2px] font-['Ysabeau_Office',Georgia,serif] text-[13px] font-semibold uppercase tracking-[3px] text-[#cbb994]">
      {children}
    </div>
  );
}

function BTTabsGallery() {
  const [defaultTab, setDefaultTab] = useState("quests");
  const [mockTab, setMockTab] = useState("quests");
  const [bareMockTab, setBareMockTab] = useState("quests");
  const [compactTab, setCompactTab] = useState("quests");
  const [bareTab, setBareTab] = useState("quests");
  const [manyTab, setManyTab] = useState("general");
  const [verticalTab, setVerticalTab] = useState("quests");

  return (
    <div className="min-h-screen bg-[#090909] p-[32px] text-white">
      <div className="mx-auto grid w-[943px] gap-[16px] border border-[#34302b] bg_152p p-[28px] shadow-[0_18px_48px_rgba(0,0,0,0.7)]">
        <div>
          <h1 className="font-['Ysabeau_Office',Georgia,serif] text-[28px] font-semibold uppercase leading-none tracking-[4px] text-[#e8d6b8]">
            BTTabs
          </h1>
          <div className="mt-[7px] text-[14px] text-[#aaa39b]">
            BTUI tab chrome rendered through scalable 9-slice assets.
          </div>
        </div>

        <div className="grid gap-[8px]">
          <StoryLabel>Mock Variant</StoryLabel>
          <BTTabsN
            tabs={mockTabs}
            value={mockTab}
            onValueChange={setMockTab}
            onClose={() => setMockTab("quests")}
          />
        </div>

        <div className="grid gap-[8px]">
          <StoryLabel>Mock Variant Bare</StoryLabel>
          <BTTabsN
            bare
            tabs={mockTabs}
            value={bareMockTab}
            onValueChange={setBareMockTab}
            onClose={() => setBareMockTab("quests")}
          />
        </div>

        <div className="grid gap-[8px]">
          <StoryLabel>Default</StoryLabel>
          <BTTabs
            barLength="long"
            tabs={iconTabs}
            value={defaultTab}
            onValueChange={setDefaultTab}
            onClose={() => setDefaultTab("quests")}
          />
        </div>

        <div className="grid gap-[8px]">
          <StoryLabel>Compact</StoryLabel>
          <BTTabs
            size="compact"
            barLength="long"
            tabs={iconTabs}
            value={compactTab}
            onValueChange={setCompactTab}
            onClose={() => setCompactTab("quests")}
          />
        </div>

        <div className="grid gap-[8px]">
          <StoryLabel>Bare Container</StoryLabel>
          <BTTabs
            size="compact"
            barLength="long"
            tabs={iconTabs}
            value={bareTab}
            onValueChange={setBareTab}
            onClose={() => setBareTab("quests")}
          />
        </div>

        <div className="grid grid-cols-[minmax(0,1fr)_300px] gap-[14px]">
          <div className="grid gap-[8px]">
            <StoryLabel>Disabled</StoryLabel>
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
            <StoryLabel>Short</StoryLabel>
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
          <StoryLabel>Scalable</StoryLabel>
          <BTTabs
            size="compact"
            barLength="long"
            tabs={textTabs}
            value={manyTab}
            onValueChange={setManyTab}
            onClose={() => setManyTab("general")}
          />
        </div>

        <div className="grid gap-[8px]">
          <StoryLabel>Vertical</StoryLabel>
          <div className="grid grid-cols-[188px_minmax(0,1fr)] gap-[18px] border border-[#3f3932]/70 bg-black/35 p-[14px]">
            <BTVerticalTabs
              tabs={[
                ...iconTabs.slice(0, 4),
                { value: "options", label: "Options", disabled: true },
              ]}
              value={verticalTab}
              onValueChange={setVerticalTab}
            />
            <div className="min-w-0 border-l border-[#3b3530]/70 pl-[16px]">
              <div className="text-[18px] font-semibold text-[#e8d9c0]">
                {iconTabs.find((tab) => tab.value === verticalTab)?.label}
              </div>
              <div className="mt-[8px] text-[14px] leading-[1.55] text-[#bbb2a8]">
                A stacked navigation shape for narrow BTUI panels and sidebars,
                using the same tab item data as the horizontal component.
              </div>
            </div>
          </div>
        </div>
      </div>
    </div>
  );
}

const meta = {
  title: "BTUI/BTTabs",
  component: BTTabsGallery,
} satisfies Meta<typeof BTTabsGallery>;

export default meta;

type Story = StoryObj<typeof meta>;

export const Gallery: Story = {};
