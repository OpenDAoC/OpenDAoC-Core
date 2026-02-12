import React from "react";
import { ALL_CLASSES } from "./ClassData";
import { Template } from "../api/template";
import DAoCButton from "../components/DAoCButton";
import { getCharacterClassName } from "../../data/CharacterClasses";
import { toast } from "react-toastify";
import { InventoryItem } from "../auctionhouse";

interface BrowseByClassViewProps {
  browseClassId: number;
  templates: Template[];
  onBack: () => void;
  onLoadTemplate: (template: Template) => void;
  onCloneTemplate: (template: Template) => void;
  onToggleFavourite: (template: Template, e: React.MouseEvent) => void;
}

export const BrowseByClassView: React.FC<BrowseByClassViewProps> = ({
  browseClassId,
  templates,
  onBack,
  onLoadTemplate,
  onCloneTemplate,
  onToggleFavourite,
}) => {
  const browseClassName =
    ALL_CLASSES.find((c) => c.id === browseClassId)?.name ||
    `Class ${browseClassId}`;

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
      <h1 className="text-2xl font-bold text-white mb-2 text-center mt-4">
        {browseClassName} Templates
      </h1>
      <p className="text-neutral-400 text-center mb-6 text-sm">
        Community builds for this class
      </p>

      <div className="max-w-2xl mx-auto w-full flex flex-col gap-2">
        {templates.length === 0 ? (
          <div className="text-neutral-500 text-center py-12 bg-neutral-900/50 rounded-lg border border-neutral-800">
            No templates found for this class.
          </div>
        ) : (
          templates.map((t) => (
            <div
              key={t.id}
              className="bg-neutral-800 p-4 rounded border border-neutral-700 hover:bg-neutral-750 hover:border-neutral-500 transition-all"
            >
              <div className="flex items-center justify-between">
                <div className="flex-1">
                  <div className="font-bold text-lg text-white mb-1">
                    {t.name}
                  </div>
                  <div className="text-xs text-neutral-500">
                    by{" "}
                    <span
                      className={
                        t.isOwner ? "text-cyan-400" : "text-neutral-400"
                      }
                    >
                      {t.accountName}
                    </span>
                    {t.isOwner && (
                      <span className="ml-2 text-cyan-400">(You)</span>
                    )}
                  </div>
                </div>
                <div className="flex gap-2">
                  {t.isOwner ? (
                    <DAoCButton
                      onClick={() => onLoadTemplate(t)}
                      className="px-6"
                    >
                      Edit
                    </DAoCButton>
                  ) : (
                    <>
                      <DAoCButton
                        onClick={() => onLoadTemplate(t)}
                        className="px-4"
                      >
                        View
                      </DAoCButton>
                      <button
                        onClick={() => onCloneTemplate(t)}
                        className="px-4 py-2 bg-gradient-to-b from-cyan-600 to-cyan-700 hover:from-cyan-500 hover:to-cyan-600 text-white rounded border border-cyan-500/50 text-sm font-medium transition-all"
                      >
                        Clone
                      </button>
                    </>
                  )}
                  <button
                    onClick={(e) => onToggleFavourite(t, e)}
                    className={`p-2 rounded hover:bg-neutral-700 transition-colors ${t.isFavourite ? "text-yellow-400" : "text-neutral-500 hover:text-yellow-400"}`}
                    title={
                      t.isFavourite
                        ? "Remove from favourites"
                        : "Add to favourites"
                    }
                  >
                    {t.isFavourite ? (
                      <svg
                        xmlns="http://www.w3.org/2000/svg"
                        viewBox="0 0 24 24"
                        fill="currentColor"
                        className="w-6 h-6"
                      >
                        <path
                          fillRule="evenodd"
                          d="M10.788 3.21c.448-1.077 1.976-1.077 2.424 0l2.082 5.007 5.404.433c1.164.093 1.636 1.545.749 2.305l-4.117 3.527 1.257 5.273c.271 1.136-.964 2.033-1.96 1.425L12 18.354 7.373 21.18c-.996.608-2.231-.29-1.96-1.425l1.257-5.273-4.117-3.527c-.887-.76-.415-2.212.749-2.305l5.404-.433 2.082-5.006z"
                          clipRule="evenodd"
                        />
                      </svg>
                    ) : (
                      <svg
                        xmlns="http://www.w3.org/2000/svg"
                        fill="none"
                        viewBox="0 0 24 24"
                        strokeWidth={1.5}
                        stroke="currentColor"
                        className="w-6 h-6"
                      >
                        <path
                          strokeLinecap="round"
                          strokeLinejoin="round"
                          d="M11.48 3.499a.562.562 0 0 1 1.04 0l2.125 5.111a.563.563 0 0 0 .475.345l5.518.442c.563.045.797.77.285 1.105l-3.929 2.56a.565.565 0 0 0-.182.557l1.205 5.508c.137.63-.565 1.09-1.037.79l-4.576-2.905a.562.562 0 0 0-.586 0l-4.576 2.905c-.472.3-.174-.16-.037-.79l1.205-5.508a.565.565 0 0 0-.182-.557l-3.929-2.56c-.512-.335-.278-1.06.285-1.105l5.518-.442a.563.563 0 0 0 .475-.345L11.48 3.5Z"
                        />
                      </svg>
                    )}
                  </button>
                </div>
              </div>
            </div>
          ))
        )}
      </div>
    </div>
  );
};
