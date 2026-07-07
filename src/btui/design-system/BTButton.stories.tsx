import type { Meta, StoryObj } from "@storybook/react-vite";
import { useState } from "react";

import { BTButton } from "./index";

const iconBase = "/client/btui/tabs/icons";

function ChevronRightIcon() {
  return (
    <svg
      xmlns="http://www.w3.org/2000/svg"
      fill="none"
      viewBox="0 0 24 24"
      strokeWidth={1.9}
      stroke="currentColor"
      className="h-full w-full"
      aria-hidden="true"
    >
      <path
        strokeLinecap="round"
        strokeLinejoin="round"
        d="m9 6 6 6-6 6"
      />
    </svg>
  );
}

function StoryLabel({ children }: { children: string }) {
  return (
    <div className="px-[2px] font-['Ysabeau_Office',Georgia,serif] text-[13px] font-semibold uppercase tracking-[3px] text-[#cbb994]">
      {children}
    </div>
  );
}

function BTButtonGallery() {
  const [pressed, setPressed] = useState(true);

  return (
    <div className="min-h-screen bg-[#090909] p-[32px] text-white">
      <div className="mx-auto grid w-[943px] gap-[18px] border border-[#34302b] bg_152p p-[28px] shadow-[0_18px_48px_rgba(0,0,0,0.7)]">
        <div>
          <h1 className="font-['Ysabeau_Office',Georgia,serif] text-[28px] font-semibold uppercase leading-none tracking-[4px] text-[#e8d6b8]">
            BTButton
          </h1>
          <div className="mt-[7px] text-[14px] text-[#aaa39b]">
            Scalable 9-sliced BTUI button chrome with tab-matched state color.
          </div>
        </div>

        <div className="grid gap-[8px]">
          <StoryLabel>States</StoryLabel>
          <div className="flex flex-wrap items-center gap-[10px]">
            <BTButton>Idle</BTButton>
            <BTButton className="btui-button-hover">Hover</BTButton>
            <BTButton active>Active</BTButton>
            <BTButton disabled>Disabled</BTButton>
          </div>
        </div>

        <div className="grid gap-[8px]">
          <StoryLabel>Yellow Chrome</StoryLabel>
          <div className="flex flex-wrap items-center gap-[10px]">
            <BTButton colorScheme="yellow">Idle</BTButton>
            <BTButton colorScheme="yellow" className="btui-button-hover">
              Hover
            </BTButton>
            <BTButton colorScheme="yellow" active>
              Active
            </BTButton>
            <BTButton colorScheme="yellow" disabled>
              Disabled
            </BTButton>
            <BTButton
              colorScheme="yellow"
              sizing="icon"
              aria-label="Next"
              title="Next"
              icon={<ChevronRightIcon />}
            />
          </div>
        </div>

        <div className="grid gap-[8px]">
          <StoryLabel>Sizes</StoryLabel>
          <div className="flex flex-wrap items-center gap-[10px]">
            <BTButton size="compact">Compact</BTButton>
            <BTButton>Default</BTButton>
            <BTButton size="large">Large</BTButton>
          </div>
        </div>

        <div className="grid gap-[8px]">
          <StoryLabel>Icons</StoryLabel>
          <div className="flex flex-wrap items-center gap-[10px]">
            <BTButton icon={`${iconBase}/icon_quest.png`}>
              Accept Quest
            </BTButton>
            <BTButton icon={`${iconBase}/icon_craft.png`} iconPosition="end">
              Craft
            </BTButton>
            <BTButton
              active={pressed}
              icon={`${iconBase}/icon_realm.png`}
              onClick={() => setPressed((value) => !value)}
            >
              {pressed ? "Selected" : "Select"}
            </BTButton>
          </div>
        </div>

        <div className="grid gap-[8px]">
          <StoryLabel>Icon Sizing</StoryLabel>
          <div className="flex flex-wrap items-center gap-[10px]">
            <BTButton
              sizing="icon"
              aria-label="Next"
              title="Next"
              icon={<ChevronRightIcon />}
            />
            <BTButton
              sizing="icon"
              className="btui-button-hover"
              aria-label="Hover"
              title="Hover"
              icon={<ChevronRightIcon />}
            />
            <BTButton
              sizing="icon"
              active
              aria-label="Selected"
              title="Selected"
              icon={<ChevronRightIcon />}
            />
            <BTButton
              sizing="icon"
              disabled
              aria-label="Disabled"
              title="Disabled"
              icon={<ChevronRightIcon />}
            />
          </div>
        </div>

        <div className="grid grid-cols-[minmax(0,1fr)_280px] gap-[14px]">
          <div className="grid gap-[8px]">
            <StoryLabel>Flexible Width</StoryLabel>
            <div className="grid gap-[10px] border border-[#3f3932]/70 bg-black/35 p-[14px]">
              <BTButton fullWidth variant="primary">
                Full Width Action
              </BTButton>
              <BTButton fullWidth variant="secondary">
                Longer Label That Ellipsizes Cleanly
              </BTButton>
            </div>
          </div>

          <div className="grid gap-[8px]">
            <StoryLabel>Danger</StoryLabel>
            <div className="grid gap-[10px] border border-[#3f3932]/70 bg-black/35 p-[14px]">
              <BTButton variant="danger">Delete</BTButton>
              <BTButton variant="danger" disabled>
                Locked
              </BTButton>
            </div>
          </div>
        </div>
      </div>
    </div>
  );
}

const meta = {
  title: "BTUI/BTButton",
  component: BTButtonGallery,
} satisfies Meta<typeof BTButtonGallery>;

export default meta;

type Story = StoryObj<typeof meta>;

export const Gallery: Story = {};
