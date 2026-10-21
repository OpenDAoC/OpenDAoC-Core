import React, { useState } from "react";
import { ALBION_CLASSES, MIDGARD_CLASSES, HIBERNIA_CLASSES } from "./ClassData";
import BTInput from "../components/BTInput";
import { MIN_ITEMS_TO_SAVE } from "./shared";
import { eObjectType } from "../../util";
import { getClassSprite } from "../../login/classSpriteData";
import "./SelectClassView.css";

interface SelectClassViewProps {
  isBrowseMode: boolean;
  /** 1=Albion, 2=Midgard, 3=Hibernia; 0 when unknown shows every realm. */
  playerRealm: number;
  onClassSelect: (classId: number, templateName?: string) => void;
  tabBar: React.ReactNode;
}

type ClassEntry = (typeof ALBION_CLASSES)[number];

const REALMS: {
  realm: number;
  key: "albion" | "midgard" | "hibernia";
  name: string;
  classes: ClassEntry[];
}[] = [
  { realm: 1, key: "albion", name: "Albion", classes: ALBION_CLASSES },
  { realm: 2, key: "midgard", name: "Midgard", classes: MIDGARD_CLASSES },
  { realm: 3, key: "hibernia", name: "Hibernia", classes: HIBERNIA_CLASSES },
];

const ClassEmblem: React.FC<{ className: string }> = ({ className }) => {
  const sprite = getClassSprite(className);
  if (!sprite) return null;
  return (
    <span
      className="bt-class-card__emblem"
      style={{
        backgroundImage: `url(${sprite.image})`,
        backgroundSize: `${sprite.count * 100}% 100%`,
        backgroundPosition: `${(sprite.index / (sprite.count - 1)) * 100}% 0`,
      }}
    />
  );
};

export const SelectClassView: React.FC<SelectClassViewProps> = ({
  isBrowseMode,
  playerRealm,
  onClassSelect,
  tabBar,
}) => {
  const [templateName, setTemplateName] = useState("");
  const canSelect = isBrowseMode || templateName.trim().length > 0;
  const realms = REALMS.some((r) => r.realm === playerRealm)
    ? REALMS.filter((r) => r.realm === playerRealm)
    : REALMS;

  const handleClassClick = (classId: number) => {
    if (!canSelect) return;
    onClassSelect(classId, isBrowseMode ? undefined : templateName.trim());
  };

  return (
    <div className="w-full h-full flex flex-col px-4 pt-2 pb-8 relative overflow-y-auto">
      {tabBar}
      <h1 className="ysabeauBold text-lg text-white outlineText mb-6 text-center mt-4">
        {isBrowseMode ? "Browse Templates by Class" : "Create New Template"}
      </h1>

      {!isBrowseMode && (
        <div className="max-w-md mx-auto w-full mb-6">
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
          <p
            className={`text-sm mt-1.5 ${
              canSelect ? "text-amber-300" : "text-neutral-400"
            }`}
          >
            {canSelect
              ? "Now choose your class below"
              : "Enter a name first, then choose your class"}
          </p>
          <p className="ysabeauBold text-sm text-neutral-400 mt-1.5">
            Templates cannot be saved with less than {MIN_ITEMS_TO_SAVE} items.
          </p>
        </div>
      )}

      <div
        className={`bt-class-picker max-w-5xl mx-auto w-full ${
          canSelect ? "" : "bt-class-picker--locked"
        }`}
      >
        {realms.map((realm) => (
          <section
            key={realm.key}
            className={`bt-realm bt-realm--${realm.key}`}
          >
            <header className="bt-realm__header">
              <span className="bt-realm__rule" />
              <div className="bt-realm__title">
                <h2 className="ysabeauBold">{realm.name}</h2>
                <span>{realm.classes.length} Classes</span>
              </div>
              <span className="bt-realm__rule" />
            </header>

            <div className="bt-realm__grid">
              {realm.classes.map((c) => (
                <button
                  key={c.id}
                  type="button"
                  onClick={() => handleClassClick(c.id)}
                  disabled={!canSelect}
                  className="bt-class-card"
                >
                  <img
                    className="bt-class-card__art"
                    src={`/classes/portraits/${c.name}.webp`}
                    alt=""
                    draggable={false}
                    loading="lazy"
                  />
                  <span className="bt-class-card__shade" />
                  <ClassEmblem className={c.name} />
                  <span className="bt-class-card__label">
                    <span className="bt-class-card__name ysabeauBold">
                      {c.name}
                    </span>
                    <span className="bt-class-card__armor">
                      {eObjectType[c.armorType]}
                    </span>
                  </span>
                </button>
              ))}
            </div>
          </section>
        ))}
      </div>
    </div>
  );
};
