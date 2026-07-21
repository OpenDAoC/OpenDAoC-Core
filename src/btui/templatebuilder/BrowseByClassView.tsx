import React from "react";
import { ALL_CLASSES } from "./ClassData";
import { getTemplateCreatorDisplayName, Template } from "../api/template";
import DAoCButton from "../components/DAoCButton";
import { getCharacterClassName } from "../../data/CharacterClasses";

const parseUtcDate = (iso: string): Date =>
  new Date(
    iso.endsWith("Z") || /[+\-]\d{2}:?\d{2}$/.test(iso) ? iso : iso + "Z",
  );

const realmForClass = (classId: number): string => {
  if ([1, 2, 3, 4, 5, 6, 7, 8, 9, 10, 11, 12, 13, 19, 33].includes(classId))
    return "albion";
  if (
    [21, 22, 23, 24, 25, 26, 27, 28, 29, 30, 31, 32, 34, 59].includes(classId)
  )
    return "midgard";
  return "hibernia";
};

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
      <h1 className="ysabeauBold text-lg text-white outlineText mb-2 text-center mt-4">
        {browseClassName} Templates
      </h1>
      <p className="text-neutral-500 text-center text-sm mb-6">
        Community builds for this class
      </p>

      <div className="max-w-2xl mx-auto w-full flex flex-col gap-1.5">
        {templates.filter((t) => !t.isOwner).length === 0 ? (
          <div className="text-neutral-500 text-center py-12 bg-neutral-900/50 bt-border">
            No templates found for this class.
          </div>
        ) : (
          templates
            .filter((t) => !t.isOwner)
            .map((t) => (
              <div
                key={t.id}
                className="group bt-border bg-neutral-900/60 hover:bg-neutral-800/60 hover:border-neutral-600/80 transition-all overflow-hidden cursor-pointer"
                onClick={() => onLoadTemplate(t)}
              >
                <div className="flex items-center p-3 gap-3">
                  {/* Realm icon */}
                  <div className="flex-shrink-0 w-11 h-11 flex items-center justify-center">
                    <img
                      src={`/client/realm/${realmForClass(t.classId)}.webp`}
                      alt=""
                      className="w-10 h-10 object-contain"
                    />
                  </div>

                  {/* Info */}
                  <div className="flex-1 min-w-0">
                    <div className="ysabeauBold text-white text-sm leading-tight truncate text-left">
                      {t.name}
                    </div>
                    <div className="flex items-center gap-1.5 mt-0.5">
                      <span className="text-sm text-neutral-500">
                        {getCharacterClassName(t.classId) ||
                          `Class ${t.classId}`}
                      </span>
                      <span className="text-neutral-700">·</span>
                      <span
                        className={`text-sm ${
                          t.isOwner ? "text-cyan-400" : "text-neutral-400"
                        }`}
                      >
                        {getTemplateCreatorDisplayName(t)}
                        {t.isOwner ? " (You)" : ""}
                      </span>
                      {t.lastTimeRowUpdated && (
                        <>
                          <span className="text-neutral-700">·</span>
                          <span className="text-sm text-neutral-400">
                            {(() => {
                              try {
                                const d = parseUtcDate(t.lastTimeRowUpdated);
                                const diffMs = Date.now() - d.getTime();
                                const diffDays = Math.floor(diffMs / 86400000);
                                if (diffDays === 0)
                                  return `Saved today at ${d.toLocaleTimeString([], { hour: "2-digit", minute: "2-digit" })}`;
                                if (diffDays === 1)
                                  return `Saved yesterday at ${d.toLocaleTimeString([], { hour: "2-digit", minute: "2-digit" })}`;
                                if (diffDays < 7)
                                  return `Saved ${diffDays}d ago`;
                                if (diffDays < 30)
                                  return `Saved ${Math.floor(diffDays / 7)}w ago`;
                                return `Saved ${d.toLocaleDateString([], { month: "short", day: "numeric", year: "numeric" })}`;
                              } catch {
                                return "";
                              }
                            })()}
                          </span>
                        </>
                      )}
                    </div>
                    {t.description && (
                      <div className="text-sm text-neutral-400/80 mt-1 truncate text-left">
                        {t.description}
                      </div>
                    )}
                  </div>

                  {/* Actions */}
                  <div className="flex items-center gap-2 flex-shrink-0">
                    {!t.isOwner && (
                      <div onClick={(e) => e.stopPropagation()}>
                        <DAoCButton
                          onClick={() => onCloneTemplate(t)}
                          className="px-4 py-3 text-sm"
                        >
                          Clone
                        </DAoCButton>
                      </div>
                    )}
                    <button
                      onClick={(e) => onToggleFavourite(t, e)}
                      className={`p-1.5 hover:bg-neutral-700 transition-colors ${
                        t.isFavourite
                          ? "text-yellow-400"
                          : "text-neutral-600 hover:text-yellow-400"
                      }`}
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
                          className="w-5 h-5"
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
                          className="w-5 h-5"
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
