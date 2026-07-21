import React, { useState } from "react";
import { ALBION_CLASSES, MIDGARD_CLASSES, HIBERNIA_CLASSES } from "./ClassData";
import BTInput from "../components/BTInput";
import { MIN_ITEMS_TO_SAVE } from "./shared";

interface SelectClassViewProps {
  isBrowseMode: boolean;
  onClassSelect: (classId: number, templateName?: string) => void;
  onBack: () => void;
}

export const SelectClassView: React.FC<SelectClassViewProps> = ({
  isBrowseMode,
  onClassSelect,
  onBack,
}) => {
  const [templateName, setTemplateName] = useState("");
  const canSelect = isBrowseMode || templateName.trim().length > 0;

  const handleClassClick = (classId: number) => {
    if (!canSelect) return;
    onClassSelect(classId, isBrowseMode ? undefined : templateName.trim());
  };

  return (
    <div className="w-full h-full flex flex-col p-8 relative overflow-y-auto">
      <button
        onClick={onBack}
        className="absolute top-4 left-4 flex items-center gap-2 text-neutral-400 hover:text-white transition-colors"
      >
        <svg
          xmlns="http://www.w3.org/2000/svg"
          fill="none"
          viewBox="0 0 24 24"
          strokeWidth={1.5}
          stroke="currentColor"
          className="w-5 h-5"
        >
          <path
            strokeLinecap="round"
            strokeLinejoin="round"
            d="M10.5 19.5 3 12m0 0 7.5-7.5M3 12h18"
          />
        </svg>
        Back
      </button>
      <h1 className="ysabeauBold text-lg text-white outlineText mb-6 text-center mt-4">
        {isBrowseMode ? "Browse Templates by Class" : "Create New Template"}
      </h1>

      {!isBrowseMode && (
        <div className="max-w-md mx-auto w-full mb-8">
          <label className="block text-neutral-400 text-sm ysabeauBold mb-1.5">
            Template Name
          </label>
          <BTInput
            type="text"
            value={templateName}
            onChange={(e) => setTemplateName(e.target.value)}
            onKeyDown={(e) => e.key === "Enter" && e.preventDefault()}
            placeholder="e.g. My Cabalist Build..."
            autoFocus
            className="bt-field w-full"
          />
          <p className="text-sm text-neutral-400 mt-1.5">
            {templateName.trim()
              ? "Now select a class below"
              : "Enter a name first, then select your class"}
          </p>
          <p className="ysabeauBold text-sm text-neutral-400 mt-1.5">
            Templates cannot be saved with less than {MIN_ITEMS_TO_SAVE} items.
          </p>
        </div>
      )}

      <div className="grid grid-cols-3 gap-8 max-w-5xl mx-auto w-full">
        {/* Albion */}
        <div className="flex flex-col gap-2">
          <h2 className="ysabeauBold text-lg text-red-500 bt-border-b border-red-900/50 pb-2 mb-2">
            Albion
          </h2>
          <div className="flex flex-col gap-1">
            {ALBION_CLASSES.map((c) => (
              <button
                key={c.id}
                onClick={() => handleClassClick(c.id)}
                disabled={!canSelect}
                className={`text-left px-4 py-3 bg-neutral-800 bt-border transition-all text-neutral-200 ${
                  canSelect
                    ? isBrowseMode
                      ? "hover:bg-neutral-700 hover:text-white hover:border-cyan-500/50 cursor-pointer"
                      : "hover:bg-neutral-700 hover:text-white hover:border-red-500/50 cursor-pointer"
                    : "opacity-40 cursor-not-allowed"
                }`}
              >
                {c.name}
              </button>
            ))}
          </div>
        </div>

        {/* Midgard */}
        <div className="flex flex-col gap-2">
          <h2 className="ysabeauBold text-lg text-blue-500 bt-border-b border-blue-900/50 pb-2 mb-2">
            Midgard
          </h2>
          <div className="flex flex-col gap-1">
            {MIDGARD_CLASSES.map((c) => (
              <button
                key={c.id}
                onClick={() => handleClassClick(c.id)}
                disabled={!canSelect}
                className={`text-left px-4 py-3 bg-neutral-800 bt-border transition-all text-neutral-200 ${
                  canSelect
                    ? isBrowseMode
                      ? "hover:bg-neutral-700 hover:text-white hover:border-cyan-500/50 cursor-pointer"
                      : "hover:bg-neutral-700 hover:text-white hover:border-blue-500/50 cursor-pointer"
                    : "opacity-40 cursor-not-allowed"
                }`}
              >
                {c.name}
              </button>
            ))}
          </div>
        </div>

        {/* Hibernia */}
        <div className="flex flex-col gap-2">
          <h2 className="ysabeauBold text-lg text-green-500 bt-border-b border-green-900/50 pb-2 mb-2">
            Hibernia
          </h2>
          <div className="flex flex-col gap-1">
            {HIBERNIA_CLASSES.map((c) => (
              <button
                key={c.id}
                onClick={() => handleClassClick(c.id)}
                disabled={!canSelect}
                className={`text-left px-4 py-3 bg-neutral-800 bt-border transition-all text-neutral-200 ${
                  canSelect
                    ? isBrowseMode
                      ? "hover:bg-neutral-700 hover:text-white hover:border-cyan-500/50 cursor-pointer"
                      : "hover:bg-neutral-700 hover:text-white hover:border-green-500/50 cursor-pointer"
                    : "opacity-40 cursor-not-allowed"
                }`}
              >
                {c.name}
              </button>
            ))}
          </div>
        </div>
      </div>
    </div>
  );
};
