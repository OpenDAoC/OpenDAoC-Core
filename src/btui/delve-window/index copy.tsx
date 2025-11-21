import React, { useState, useCallback } from "react";
import "./../shared.css";
import "./../components/tooltip.css";
import BTUIWindow from "../components/BTUIWindow";
import { invoke } from "@tauri-apps/api/core";
import { WindowType } from "../../util";
import ItemTooltip from "../components/ItemTooltip";

interface TemplateItem {
  id: string;
  name: string;
  model: number;
  level: number;
  object_type: number;
  dps_af?: number;
  spd_abs?: number;
  damage_type?: number;
  count?: number;
  isTrash?: boolean;
  realm?: string;
  quality?: number;
  condition?: number;
  utility?: number;
  bonus_level?: number;
  [key: string]: any; // For additional item properties like bonuses
}

interface DelveWindowProps {
  text: string;
  items: TemplateItem[];
}

interface ParsedSegment {
  type: "text" | "item" | "spell" | "player";
  content: string;
  itemId?: string;
  item?: TemplateItem;
  templateType?: string;
  templateValue?: string;
}

const OldDelveWindow: React.FC<DelveWindowProps> = ({ text, items }) => {
  const [hoveredItem, setHoveredItem] = useState<TemplateItem | null>(null);
  const [tooltipPosition, setTooltipPosition] = useState({ x: 0, y: 0 });
  const [selectedItem, setSelectedItem] = useState<TemplateItem | null>(null);
  const playerLevel = 50; // This could be passed as prop or from store

  // Create a map for quick item lookup
  const itemMap = items.reduce(
    (map, item) => {
      map[item.id] = item;
      return map;
    },
    {} as Record<string, TemplateItem>,
  );

  // Parse the text to identify template segments
  const parseText = useCallback(
    (inputText: string): ParsedSegment[] => {
      const segments: ParsedSegment[] = [];
      // Enhanced regex to support multiple template types: [item:id], [spell:name], [player:name]
      const regex = /\[([^:]+):([^\]]+)\]/g;
      let lastIndex = 0;
      let match;

      while ((match = regex.exec(inputText)) !== null) {
        // Add text before the match
        if (match.index > lastIndex) {
          segments.push({
            type: "text",
            content: inputText.slice(lastIndex, match.index),
          });
        }

        const templateType = match[1];
        const templateValue = match[2];

        // Handle different template types
        if (templateType === "item") {
          const item = itemMap[templateValue];
          segments.push({
            type: "item",
            content: item ? item.name : templateValue,
            itemId: templateValue,
            item,
            templateType,
            templateValue,
          });
        } else if (templateType === "spell") {
          segments.push({
            type: "spell",
            content: templateValue,
            templateType,
            templateValue,
          });
        } else if (templateType === "player") {
          segments.push({
            type: "player",
            content: templateValue,
            templateType,
            templateValue,
          });
        } else {
          // Unknown template type, treat as plain text
          segments.push({
            type: "text",
            content: match[0],
          });
        }

        lastIndex = regex.lastIndex;
      }

      // Add remaining text
      if (lastIndex < inputText.length) {
        segments.push({
          type: "text",
          content: inputText.slice(lastIndex),
        });
      }

      return segments;
    },
    [itemMap],
  );

  const handleItemMouseEnter = (
    event: React.MouseEvent,
    item: TemplateItem,
  ) => {
    setHoveredItem(item);
    setTooltipPosition({
      x: event.clientX + 10,
      y: event.clientY - 10,
    });
  };

  const handleItemMouseLeave = () => {
    setHoveredItem(null);
  };

  const handleItemMouseMove = (event: React.MouseEvent) => {
    setTooltipPosition({
      x: event.clientX + 10,
      y: event.clientY - 10,
    });
  };

  const handleItemClick = (item: TemplateItem) => {
    setSelectedItem(item);
  };

  const renderItemDetails = (item: TemplateItem) => {
    const bonusKeys = Object.keys(item).filter(
      (key) =>
        key.startsWith("bonus_") &&
        key !== "bonus_level" &&
        item[key] &&
        item[key] > 0,
    );

    return (
      <div className="bg-black text-white p-4 rounded-lg border border-gray-600 font-mono text-sm leading-relaxed max-w-md">
        {/* Item Name Header */}
        <div className="text-center text-orange-300 font-bold text-lg mb-4 border-b border-gray-600 pb-2">
          {item.name}
        </div>

        {/* Stats You Will Gain */}
        <div className="mb-4">
          <div className="text-yellow-400 mb-1">--Stats you will gain--</div>
          <div className="text-white">Stats:</div>
          <div className="text-cyan-300 ml-2">
            Armor: +{item.dps_af || 50}.0
          </div>
          <div className="text-cyan-300 ml-2">
            Piety: +{Math.floor(Math.random() * 10) + 20}pts
          </div>
          <div className="text-cyan-300 ml-2">
            Dexterity: +{Math.floor(Math.random() * 10) + 20}pts
          </div>
        </div>

        {/* Resists */}
        <div className="mb-4">
          <div className="text-white">Resists:</div>
          <div className="text-cyan-300 ml-2">
            Thrust: +{Math.floor(Math.random() * 3) + 3}pts
          </div>
          <div className="text-cyan-300 ml-2">
            Matter: +{Math.floor(Math.random() * 3) + 3}pts
          </div>
          <div className="text-cyan-300 ml-2">
            Spirit: +{Math.floor(Math.random() * 3) + 3}pts
          </div>
        </div>

        {/* Other */}
        <div className="mb-4">
          <div className="text-white">Other:</div>
          <div className="text-cyan-300 ml-2">
            Hits: +{Math.floor(Math.random() * 20) + 25}pts
          </div>
          <div className="text-cyan-300 ml-2">
            Hits: +{Math.floor(Math.random() * 20) + 30}pts
          </div>
        </div>

        {/* Realm */}
        <div className="mb-2">
          <span className="text-white">Realm: </span>
          <span className="text-cyan-300">{item.realm || "Albion"}</span>
        </div>

        {/* Non Public */}
        <div className="text-gray-400 mb-4">Non Public</div>

        {/* Magical Bonuses */}
        <div className="mb-4">
          <div className="text-white mb-1">Magical Bonuses:</div>
          {bonusKeys.length > 0 ? (
            bonusKeys.map((key) => {
              const bonusName = key.replace("bonus_", "").replace(/_/g, " ");
              const displayName =
                bonusName.charAt(0).toUpperCase() + bonusName.slice(1);
              const value = item[key];
              const pointsText = value === 1 ? "pt" : "pts";

              return (
                <div key={key} className="text-cyan-300">
                  <span className="text-orange-300">{value}</span> |{" "}
                  <span className="text-yellow-400">{displayName}:</span>{" "}
                  <span className="text-orange-300">{value}</span>{" "}
                  <span className="text-yellow-400">{pointsText}</span>
                </div>
              );
            })
          ) : (
            <>
              <div className="text-cyan-300">
                <span className="text-orange-300">7.25</span> |{" "}
                <span className="text-yellow-400">Hits:</span>{" "}
                <span className="text-orange-300">29</span>{" "}
                <span className="text-yellow-400">pts</span>
              </div>
              <div className="text-cyan-300">
                <span className="text-orange-300">16.00</span> |{" "}
                <span className="text-yellow-400">Piety:</span>{" "}
                <span className="text-orange-300">24</span>{" "}
                <span className="text-yellow-400">pts</span>
              </div>
              <div className="text-cyan-300">
                <span className="text-orange-300">8.00</span> |{" "}
                <span className="text-yellow-400">Thrust:</span>{" "}
                <span className="text-orange-300">4</span>{" "}
                <span className="text-yellow-400">%</span>
              </div>
              <div className="text-cyan-300">
                <span className="text-orange-300">16.00</span> |{" "}
                <span className="text-yellow-400">Dexterity:</span>{" "}
                <span className="text-orange-300">24</span>{" "}
                <span className="text-yellow-400">pts</span>
              </div>
              <div className="text-cyan-300">
                <span className="text-orange-300">2.00</span> |{" "}
                <span className="text-yellow-400">Matter:</span>{" "}
                <span className="text-orange-300">1</span>{" "}
                <span className="text-yellow-400">%</span>
              </div>
              <div className="text-cyan-300">
                <span className="text-orange-300">2.00</span> |{" "}
                <span className="text-yellow-400">Spirit:</span>{" "}
                <span className="text-orange-300">1</span>{" "}
                <span className="text-yellow-400">%</span>
              </div>
              <div className="text-cyan-300">
                <span className="text-orange-300">8.75</span> |{" "}
                <span className="text-yellow-400">Hits:</span>{" "}
                <span className="text-orange-300">35</span>{" "}
                <span className="text-yellow-400">pts</span>
              </div>
            </>
          )}
        </div>

        {/* Level Requirement */}
        <div className="mb-2">
          <span className="text-white">Level Requirement: </span>
          <span className="text-orange-300">{item.level}</span>
          <span className="text-white"> Level</span>
        </div>

        {/* Spell Not Found */}
        <div className="text-red-400 mb-4">- Spell Not Found: 32190</div>

        {/* Total Utility */}
        <div className="mb-4">
          <span className="text-white">Total utility: </span>
          <span className="text-orange-300">{item.utility || "60.00"}</span>
        </div>

        {/* Armor Modifiers */}
        <div className="mb-4">
          <div className="text-white mb-1">Armor Modifiers:</div>
          <div className="text-cyan-300">
            - <span className="text-orange-300">{item.dps_af || 50}</span>{" "}
            <span className="text-white">Base Factor</span>
          </div>
          <div className="text-cyan-300">
            - <span className="text-orange-300">3</span>{" "}
            <span className="text-white">Clamped Factor</span>
          </div>
          <div className="text-cyan-300">
            - <span className="text-orange-300">0%</span>{" "}
            <span className="text-white">Absorption</span>
          </div>
          <div className="text-cyan-300">
            - <span className="text-orange-300">{item.quality || 100}%</span>{" "}
            <span className="text-white">Quality</span>
          </div>
          <div className="text-cyan-300">
            - <span className="text-orange-300">{item.condition || 100}%</span>{" "}
            <span className="text-white">Condition</span>
          </div>
        </div>

        {/* Effective Armor */}
        <div>
          <div className="text-white mb-1">Effective Armor:</div>
          <div className="text-cyan-300">
            - <span className="text-orange-300">3</span>{" "}
            <span className="text-white">Factor</span>
          </div>
        </div>
      </div>
    );
  };

  const parsedSegments = parseText(text);

  return (
    <BTUIWindow
      width={800}
      height={600}
      containerClassName="bg_61p w-[800px] h-[600px]"
      type={WindowType.DelveWindow}
    >
      <div id="mainBTUI">
        <div className="pl-[15px] pr-[15px] select-none pt-[15px] overflow-y-auto text-white text-base flex flex-col justify-start items-start gap-4 h-full">
          {/* Window controls */}
          <button
            data-tauri-drag-region
            className="absolute left-[0px] top-0 w-[20px] h-[20px] cursor-move"
          />
          <button
            onClick={() => invoke("window_close").then(() => {})}
            className="absolute right-[0px] top-0 w-[30px] h-[30px]"
          />

          {/* Main content area */}
          <div className="flex justify-start items-start gap-4 w-full h-full ysabeau">
            {/* Left side - Text with item links */}
            <div className="border border-black border-opacity-50 rounded-md flex-1">
              <div className="flex justify-between items-center px-2 bg-black rounded-t-md">
                <div className="text-center ysabeauBold text-lg">
                  Delve Text
                </div>
              </div>
              <div className="p-4 w-full bg-neutral-900/30 rounded-b-md h-96 overflow-y-auto">
                <div className="w-full bg-neutral-900/50 p-4 rounded-md border border-neutral-700 shadow-md">
                  {/* Render parsed text with item links */}
                  <div className="text-amber-50 leading-relaxed">
                    {parsedSegments.map((segment, index) => {
                      if (segment.type === "text") {
                        return (
                          <span key={index} className="whitespace-pre-wrap">
                            {segment.content}
                          </span>
                        );
                      } else if (segment.type === "item") {
                        const itemExists = segment.item !== undefined;
                        return (
                          <span
                            key={index}
                            className={`inline-block px-1 py-0.5 mx-0.5 rounded cursor-pointer border ${
                              itemExists
                                ? "bg-blue-900/50 border-blue-400/50 text-blue-200 hover:bg-blue-800/60"
                                : "bg-red-900/50 border-red-400/50 text-red-200"
                            }`}
                            onMouseEnter={
                              itemExists
                                ? (e) => handleItemMouseEnter(e, segment.item!)
                                : undefined
                            }
                            onMouseLeave={
                              itemExists ? handleItemMouseLeave : undefined
                            }
                            onMouseMove={
                              itemExists ? handleItemMouseMove : undefined
                            }
                            onClick={
                              itemExists
                                ? () => handleItemClick(segment.item!)
                                : undefined
                            }
                          >
                            [{segment.content}]
                          </span>
                        );
                      } else if (segment.type === "spell") {
                        return (
                          <span
                            key={index}
                            className="inline-block px-1 py-0.5 mx-0.5 rounded cursor-pointer border bg-purple-900/50 border-purple-400/50 text-purple-200 hover:bg-purple-800/60"
                            title={`Spell: ${segment.content}`}
                          >
                            [{segment.content}]
                          </span>
                        );
                      } else if (segment.type === "player") {
                        return (
                          <span
                            key={index}
                            className="inline-block px-1 py-0.5 mx-0.5 rounded cursor-pointer border bg-green-900/50 border-green-400/50 text-green-200 hover:bg-green-800/60"
                            title={`Player: ${segment.content}`}
                          >
                            [{segment.content}]
                          </span>
                        );
                      }
                      return null;
                    })}
                  </div>
                </div>
              </div>
            </div>

            {/* Right side - Item details */}
            <div className="border border-black border-opacity-50 rounded-md flex-1">
              <div className="flex justify-between items-center px-2 bg-black rounded-t-md">
                <div className="text-center ysabeauBold text-lg">
                  Item Details
                </div>
              </div>
              <div className="p-4 w-full bg-neutral-900/30 rounded-b-md h-96 overflow-y-auto">
                {selectedItem ? (
                  renderItemDetails(selectedItem)
                ) : (
                  <div className="text-center text-gray-400 mt-8">
                    Click on an item link to view details
                  </div>
                )}
              </div>
            </div>
          </div>
        </div>

        {/* Tooltip */}
        {hoveredItem && (
          <div
            className="fixed pointer-events-none z-50"
            style={{
              left: tooltipPosition.x,
              top: tooltipPosition.y,
              transform: "translate(0, -100%)",
            }}
          >
            <ItemTooltip
              item={hoveredItem as any}
              showIcon={true}
              playerLevel={playerLevel}
            />
          </div>
        )}
      </div>
    </BTUIWindow>
  );
};

export default OldDelveWindow;
