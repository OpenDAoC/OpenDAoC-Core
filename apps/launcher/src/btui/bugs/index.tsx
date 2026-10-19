import "./../shared.css";
import "./../components/tooltip.css";

import "react-toastify/dist/ReactToastify.css";
import { getCurrentWebviewWindow, hasElectronHost } from "../../runtime";
import { openDataUrls } from "../../runtime/dialog";
import { isCompanionWindow } from "../../http/http";
import BTUIWindow from "../components/BTUIWindow";
import { useState, useEffect, ChangeEvent, useRef, CSSProperties } from "react";
import { MessageType } from "../../websockets/MessageType";
import { WindowType } from "../../util";
import { SettingsSelectField } from "../../settings/selectField";
import {
  BTButton,
  BTTextButton,
  BTText,
  BTHeaderButton,
  BTSearchField,
  BTTabsN,
  BTTooltip,
} from "../design-system";
import {
  DBBug,
  TicketCategory,
  findRelatedBugs,
  reportBug,
  getBugsByClassId,
  getAllBugs,
  getUserBugs,
  validateBugReport,
} from "../api/bugs";
import { toast, ToastContainer } from "react-toastify";
import BugDetails from "../components/BugDetails";
import BTInput from "../components/BTInput";
import DAoCGold from "../components/DAoCGold";

const BUG_FIX_REWARD_PRICE = 10_000;
const MAX_SCREENSHOTS = 4;
const MAX_SCREENSHOT_SIZE_BYTES = 5 * 1024 * 1024;

const cx = (...classes: Array<string | false | null | undefined>) =>
  classes.filter(Boolean).join(" ");

// Shared multi-line field look: the bt-field fill/edge (dark, square, 15px)
// without lfg-field, so height stays free per usage. bt-border sits in
// @layer components, so the h-* a call site adds still wins.
const FIELD_TEXTAREA_CLASS =
  "bt-border w-full resize-none bg-black/40 p-2 text-[15px] text-neutral-100 placeholder:text-neutral-500 focus:border-neutral-500 focus:outline-none";

const formatBugDescription = (
  detailedDescription: string,
  steps: string[],
  intendedBehavior: string,
  sourceData: string,
): string => {
  const sections: string[] = [];

  if (detailedDescription.trim().length > 0) {
    sections.push(`Detailed Description:\n${detailedDescription.trim()}`);
  }

  if (steps.length > 0) {
    const formattedSteps = steps
      .map((step, index) => `${index + 1}. ${step}`)
      .join("\n");
    sections.push(`Reproduction Steps:\n${formattedSteps}`);
  }

  if (intendedBehavior.trim().length > 0) {
    sections.push(`Correct / Intended Behavior:\n${intendedBehavior.trim()}`);
  }

  if (sourceData.trim().length > 0) {
    sections.push(`Source / Data:\n${sourceData.trim()}`);
  }

  return sections.join("\n\n");
};

const BugCard = ({
  bug,
  onClick,
  showCategory = false,
  showVotes = false,
  showSimilarity = false,
  clampDescription = true,
}: {
  bug: DBBug;
  onClick: () => void;
  showCategory?: boolean;
  showVotes?: boolean;
  showSimilarity?: boolean;
  clampDescription?: boolean;
}) => (
  <button
    type="button"
    onClick={onClick}
    className="bt-border mb-2 block w-full bg-black/40 p-3 text-left transition-colors hover:border-[#9a7b48]/70"
  >
    <div className="ysabeauBold text-neutral-100">{bug.title}</div>
    <p
      className={cx(
        "mt-1 text-sm text-neutral-300",
        clampDescription && "line-clamp-2",
      )}
    >
      {bug.description}
    </p>
    {showCategory && bug.category !== undefined && (
      <div className="mt-2">
        <span className="bt-border bg-black/50 px-2 py-0.5 text-[13px] text-neutral-300">
          {TicketCategory[bug.category]}
        </span>
      </div>
    )}
    {showSimilarity && bug.similarity !== undefined ? (
      <div className="mt-2 flex items-center justify-between border-t border-neutral-800 pt-1">
        <span className="text-[13px] text-neutral-400">
          Similarity: {(bug.similarity * 100).toFixed(1)}%
        </span>
        <span className="text-[13px] text-btgold">Click to view details</span>
      </div>
    ) : (
      showVotes &&
      bug.voteCount !== undefined && (
        <div className="mt-2 text-[13px] text-neutral-400">
          Votes: {bug.voteCount}
        </div>
      )
    )}
  </button>
);

const BUG_CATEGORY_OPTIONS = [
  { value: String(TicketCategory.World), label: "World" },
  { value: String(TicketCategory.Mob), label: "Mob" },
  { value: String(TicketCategory.Item), label: "Item" },
  { value: String(TicketCategory.Ability), label: "Ability" },
  { value: String(TicketCategory.Launcher), label: "Launcher" },
  { value: String(TicketCategory.Website), label: "Website" },
  { value: String(TicketCategory.Other), label: "Other" },
  { value: String(TicketCategory.BTUI), label: "BT UI" },
  { value: String(TicketCategory.Quest), label: "Quest" },
  { value: String(TicketCategory.Class), label: "Class" },
] as const;

function Bugs() {
  // State for the bug creation form
  const [title, setTitle] = useState("");
  const [description, setDescription] = useState("");
  const [replicationSteps, setReplicationSteps] = useState<string[]>([""]);
  const [intendedBehavior, setIntendedBehavior] = useState("");
  const [sourceData, setSourceData] = useState("");
  const [screenshots, setScreenshots] = useState<string[]>([]);
  const [category, setCategory] = useState<TicketCategory>(
    TicketCategory.Class,
  );
  const [isSubmitting, setIsSubmitting] = useState(false);
  const [relatedBugs, setRelatedBugs] = useState<DBBug[]>([]);
  const [showRelatedBugs, setShowRelatedBugs] = useState(false);
  const [submissionComplete, setSubmissionComplete] = useState(false);
  const [selectedBugId, setSelectedBugId] = useState<string | null>(null);
  const [qualityFeedback, setQualityFeedback] = useState<string[]>([]);

  // State for the bugs hub
  const [classId] = useState<number>(9); // Hardcoded to Wizard (ClassID 9) for now
  const [classBugs, setClassBugs] = useState<DBBug[]>([]);
  const [allBugs, setAllBugs] = useState<DBBug[]>([]);
  const [userBugs, setUserBugs] = useState<DBBug[]>([]);
  const [isLoading, setIsLoading] = useState(false);
  const [showBugForm, setShowBugForm] = useState(false);
  const [activeTab, setActiveTab] = useState<
    "all" | "wizard" | "my" | "search"
  >("my");
  const [searchQuery, setSearchQuery] = useState("");
  const [searchResults, setSearchResults] = useState<DBBug[]>([]);
  const [isSearching, setIsSearching] = useState(false);
  const contentScrollRef = useRef<HTMLDivElement | null>(null);
  const useNativeScreenshotPicker = isCompanionWindow && hasElectronHost();

  const SIZE = {
    Width: 720,
    Height: 790,
  };

  // Fetch bugs related to the Wizard class and all bugs
  useEffect(() => {
    const fetchBugs = async () => {
      setIsLoading(true);
      try {
        // Fetch bugs in parallel
        const [wizardBugs, allBugsData, myBugsData] = await Promise.all([
          getBugsByClassId(classId),
          getAllBugs(),
          getUserBugs(),
        ]);
        setClassBugs(wizardBugs);
        setAllBugs(allBugsData);
        setUserBugs(myBugsData);
      } catch (error) {
        console.error("Error fetching bugs:", error);
        toast.error("Failed to load bugs");
      } finally {
        setIsLoading(false);
      }
    };

    fetchBugs();
  }, [classId]);

  useEffect(() => {
    if (qualityFeedback.length === 0) {
      return;
    }

    requestAnimationFrame(() => {
      contentScrollRef.current?.scrollTo({ top: 0, behavior: "smooth" });
    });
  }, [qualityFeedback]);

  const onWebsocketMessage = (message: any) => {
    if (message.payload.Type === MessageType.UpdateInventory) {
      console.log("[Bugs] Getting inventory!");
    } else if (
      message.payload.Type == MessageType.ClientState &&
      !isCompanionWindow
    ) {
      //close the window when client state changes
      getCurrentWebviewWindow().destroy();
    }
  };

  const getCleanedReplicationSteps = () =>
    replicationSteps
      .map((step) => step.trim())
      .filter((step) => step.length > 0);

  const createBugDraft = (cleanedSteps: string[], limit?: number): DBBug => ({
    id: "",
    title: title.trim(),
    description: formatBugDescription(
      description,
      cleanedSteps,
      intendedBehavior,
      sourceData,
    ),
    category,
    screenshots,
    ...(limit ? { limit } : {}),
  });

  const reviewBugReportQuality = async (bug: DBBug) => {
    setQualityFeedback([]);
    const validation = await validateBugReport(bug);

    if (validation.hasEnoughInfo) {
      return true;
    }

    const feedback = [
      validation.feedback,
      ...(validation.missingInfo ?? []),
      ...(validation.suggestions ?? []),
    ]
      .map((item) => String(item ?? "").trim())
      .filter((item): item is string => Boolean(item));

    setQualityFeedback(
      feedback.length > 0
        ? feedback
        : [
            "Please add more detail before submitting, especially what happened, how to reproduce it, and what should have happened instead.",
          ],
    );
    toast.error("Please improve the bug report before submitting.");
    return false;
  };

  const handleCreateBug = async () => {
    const cleanedSteps = getCleanedReplicationSteps();

    if (!title.trim() || !description.trim() || !intendedBehavior.trim()) {
      toast.error(
        "Please fill in title, detailed description, and intended behavior",
      );
      return;
    }

    if (cleanedSteps.length === 0) {
      toast.error("Please add at least one replication step");
      return;
    }

    setIsSubmitting(true);
    try {
      // First check for related bugs
      const bug = createBugDraft(cleanedSteps, 8);

      const hasEnoughInfo = await reviewBugReportQuality(bug);
      if (!hasEnoughInfo) {
        return;
      }

      const relatedResponse = await findRelatedBugs(bug);

      const similarBugs = relatedResponse.results
        .filter((result) => (result as any).similarity >= 0.3)
        .map((result) => ({
          id: result.id, // Add required id property
          title: result.title,
          description: result.description,
          similarity: (result as any).similarity,
        }));

      if (similarBugs.length > 0) {
        setRelatedBugs(similarBugs);
        setShowRelatedBugs(true);
      } else {
        // No similar bugs, submit the report
        await reportBug(bug);
        setSubmissionComplete(true);
      }
    } catch (error) {
      console.error("Error creating bug:", error);
      toast.error("Failed to submit bug report. Please try again.");
    } finally {
      setIsSubmitting(false);
    }
  };

  const handleSubmitAnyway = async () => {
    const cleanedSteps = getCleanedReplicationSteps();

    if (cleanedSteps.length === 0) {
      toast.error("Please add at least one replication step");
      return;
    }

    setIsSubmitting(true);
    try {
      const bug = createBugDraft(cleanedSteps);
      const hasEnoughInfo = await reviewBugReportQuality(bug);
      if (!hasEnoughInfo) {
        setShowRelatedBugs(false);
        return;
      }

      await reportBug(bug);
      setSubmissionComplete(true);
      setShowRelatedBugs(false);
    } catch (error) {
      console.error("Error creating bug:", error);
      toast.error("Failed to submit bug report. Please try again.");
    } finally {
      setIsSubmitting(false);
    }
  };

  const resetForm = () => {
    setTitle("");
    setDescription("");
    setReplicationSteps([""]);
    setIntendedBehavior("");
    setSourceData("");
    setScreenshots([]);
    setCategory(TicketCategory.Launcher);
    setSubmissionComplete(false);
    setShowRelatedBugs(false);
    setRelatedBugs([]);
    setSelectedBugId(null);
    setQualityFeedback([]);
  };

  const handleReplicationStepChange = (index: number, value: string) => {
    setReplicationSteps((prev) =>
      prev.map((step, stepIndex) => (stepIndex === index ? value : step)),
    );
  };

  const addReplicationStep = () => {
    setReplicationSteps((prev) => [...prev, ""]);
  };

  const removeReplicationStep = (index: number) => {
    setReplicationSteps((prev) => {
      if (prev.length === 1) {
        return [""];
      }

      return prev.filter((_, stepIndex) => stepIndex !== index);
    });
  };

  const readFileAsDataUrl = (file: File): Promise<string> =>
    new Promise((resolve, reject) => {
      const reader = new FileReader();
      reader.onload = () => resolve(String(reader.result || ""));
      reader.onerror = () => reject(new Error("Failed to read file"));
      reader.readAsDataURL(file);
    });

  const dataUrlByteLength = (dataUrl: string): number => {
    const commaIndex = dataUrl.indexOf(",");
    if (commaIndex < 0) return Number.POSITIVE_INFINITY;

    const base64 = dataUrl.slice(commaIndex + 1);
    const padding = base64.endsWith("==") ? 2 : base64.endsWith("=") ? 1 : 0;
    return Math.max(0, Math.floor((base64.length * 3) / 4) - padding);
  };

  const appendScreenshotDataUrls = (dataUrls: string[]) => {
    const remainingSlots = MAX_SCREENSHOTS - screenshots.length;
    if (remainingSlots <= 0) {
      toast.error(`You can upload up to ${MAX_SCREENSHOTS} screenshots.`);
      return;
    }

    const imagesToAdd = dataUrls.slice(0, remainingSlots);
    if (
      imagesToAdd.some(
        (dataUrl) => dataUrlByteLength(dataUrl) > MAX_SCREENSHOT_SIZE_BYTES,
      )
    ) {
      toast.error("Each screenshot must be 5MB or less.");
      return;
    }

    setScreenshots((prev) =>
      [...prev, ...imagesToAdd].slice(0, MAX_SCREENSHOTS),
    );
  };

  const handleScreenshotUpload = async (e: ChangeEvent<HTMLInputElement>) => {
    const files = Array.from(e.target.files || []);
    if (files.length === 0) {
      return;
    }

    const remainingSlots = MAX_SCREENSHOTS - screenshots.length;
    if (remainingSlots <= 0) {
      toast.error(`You can upload up to ${MAX_SCREENSHOTS} screenshots.`);
      e.target.value = "";
      return;
    }

    const filesToProcess = files.slice(0, remainingSlots);
    const oversized = filesToProcess.find(
      (file) => file.size > MAX_SCREENSHOT_SIZE_BYTES,
    );
    if (oversized) {
      toast.error("Each screenshot must be 5MB or less.");
      e.target.value = "";
      return;
    }

    try {
      const loaded = await Promise.all(filesToProcess.map(readFileAsDataUrl));
      appendScreenshotDataUrls(loaded);
    } catch (error) {
      console.error("Failed to upload screenshot:", error);
      toast.error("Failed to read one or more screenshots.");
    } finally {
      e.target.value = "";
    }
  };

  const handleScreenshotDialog = async () => {
    try {
      const dataUrls = await openDataUrls({
        title: "Add screenshots",
        multiple: true,
        filters: [
          { name: "Images", extensions: ["png", "jpg", "jpeg", "webp"] },
        ],
      });
      if (dataUrls) appendScreenshotDataUrls(dataUrls);
    } catch (error) {
      console.error("Failed to select screenshots:", error);
      toast.error("Failed to read one or more screenshots.");
    }
  };

  const removeScreenshot = (index: number) => {
    setScreenshots((prev) => prev.filter((_, i) => i !== index));
  };

  const handleViewBugDetails = (bugId: string) => {
    setSelectedBugId(bugId);
  };

  const handleCreateNewBug = () => {
    setShowBugForm(true);
    setQualityFeedback([]);
  };

  const handleBackToHub = () => {
    setShowBugForm(false);
    setSelectedBugId(null);
    setSubmissionComplete(false);
    setShowRelatedBugs(false);
    setQualityFeedback([]);
  };

  const hasReplicationSteps = replicationSteps.some(
    (step) => step.trim().length > 0,
  );

  const handleSearchBugs = async () => {
    const query = searchQuery.trim();

    if (!query || isSearching) {
      return;
    }

    setActiveTab("search");
    setIsSearching(true);

    try {
      const response = await findRelatedBugs({
        id: "",
        title: query,
        description: query,
        limit: 30,
      });

      setSearchResults(
        response.results.map((result) => ({
          id: result.id,
          title: result.title,
          description: result.description,
          timestamp: result.timestamp,
          similarity: result.similarity,
        })),
      );
    } catch (error) {
      console.error("Error searching bugs:", error);
      toast.error("Failed to search bugs");
      setSearchResults([]);
    } finally {
      setIsSearching(false);
    }
  };

  return (
    <BTUIWindow
      width={SIZE.Width}
      height={SIZE.Height}
      containerClassName=""
      type={WindowType.Bugs}
      onWebsocketMessage={onWebsocketMessage}
      showCornerIcons
    >
      <div
        id="mainBTdUI"
        className="ysabeau relative nine-slice-frame select-none text-neutral-100"
        style={
          {
            width: SIZE.Width,
            height: SIZE.Height,
            "--nine-slice-border": "9px",
          } as CSSProperties
        }
      >
        <div className="relative h-full w-full overflow-hidden">
          <ToastContainer position="top-right" autoClose={3000} />

          <div className="flex h-full flex-col p-1">
            <div className="relative flex h-[34px] shrink-0 items-center justify-between px-3">
              <div className="relative z-10 flex items-center gap-2">
                {selectedBugId !== null && (
                  <BTHeaderButton onClick={() => setSelectedBugId(null)}>
                    ← Back
                  </BTHeaderButton>
                )}
              </div>
              <div className="pointer-events-none absolute inset-0 flex items-center justify-center">
                <div className="ysabeauBold text-lg text-white outlineText">
                  {showBugForm ? "Report a Bug" : "Bug Reports"}
                </div>
              </div>
              {showBugForm && (
                <BTHeaderButton
                  className="relative z-10"
                  onClick={handleBackToHub}
                >
                  Back to Hub
                </BTHeaderButton>
              )}
            </div>

            <div
              ref={contentScrollRef}
              className="custom-scrollbar min-h-0 flex-1 overflow-y-auto bg-black/20 p-4"
            >
              {selectedBugId !== null && (
                <BugDetails
                  bugId={selectedBugId}
                  onBack={() => setSelectedBugId(null)}
                />
              )}

              {/* Bug Creation Form */}
              {showBugForm &&
                !submissionComplete &&
                !showRelatedBugs &&
                selectedBugId === null && (
                  <div className="bt-border flex w-full flex-col gap-4 bg-black/30 p-4">
                    {qualityFeedback.length > 0 && (
                      <div className="bt-border border-red-800/60 bg-red-950/30 p-3 text-sm text-neutral-200">
                        <div className="ysabeauBold mb-1 text-red-300">
                          Add a bit more detail
                        </div>
                        <ul className="list-disc space-y-1 pl-5">
                          {qualityFeedback.map((feedback, index) => (
                            <li key={`quality-feedback-${index}`}>
                              {feedback}
                            </li>
                          ))}
                        </ul>
                      </div>
                    )}

                    <div className="bt-border bg-black/40 p-3 text-sm text-neutral-300">
                      <div className="ysabeauBold mb-1 text-btgold">
                        Better bug reports = faster fixes
                      </div>
                      <ul className="list-disc space-y-1 pl-5">
                        <li>
                          Include clear reproduction steps and expected
                          behavior.
                        </li>
                        <li>
                          Add logs, screenshots, clips, item IDs, or
                          character/context data when relevant.
                        </li>
                      </ul>
                    </div>

                    <div className="bt-border bg-black/40 p-3 text-sm text-neutral-300">
                      <div className="ysabeauBold mb-1 text-btgold">
                        Closed bug reward
                      </div>
                      <div className="flex items-center gap-2">
                        <span>Closed bugs are rewarded with</span>
                        <DAoCGold price={BUG_FIX_REWARD_PRICE} />
                      </div>
                    </div>

                    <div className="flex flex-col gap-2">
                      <label className="ysabeauBold text-sm text-neutral-200">
                        Title
                      </label>
                      <BTInput
                        type="text"
                        value={title}
                        onChange={(e) => setTitle(e.target.value)}
                        className="bt-field w-full"
                        placeholder="Enter bug title"
                      />
                    </div>

                    <div className="flex flex-col gap-2">
                      <label className="ysabeauBold text-sm text-neutral-200">
                        Detailed Description
                      </label>
                      <textarea
                        value={description}
                        onChange={(e) => setDescription(e.target.value)}
                        className={cx(FIELD_TEXTAREA_CLASS, "h-32")}
                        placeholder="What happened? Include context and what you were doing before the issue occurred."
                      />
                    </div>

                    <div className="flex flex-col gap-2">
                      <label className="ysabeauBold text-sm text-neutral-200">
                        Reproduction Steps
                      </label>
                      <div className="flex flex-col gap-2">
                        {replicationSteps.map((step, index) => (
                          <div key={index} className="flex items-center gap-2">
                            <span className="w-6 text-sm text-neutral-400">
                              {index + 1}.
                            </span>
                            <textarea
                              value={step}
                              onChange={(e) =>
                                handleReplicationStepChange(
                                  index,
                                  e.target.value,
                                )
                              }
                              className={cx(FIELD_TEXTAREA_CLASS, "h-20")}
                              placeholder={`Step ${index + 1}`}
                            />
                            <BTTooltip tooltip="Remove step">
                              <span className="inline-flex">
                                <button
                                  aria-label="Remove step"
                                  onClick={() => removeReplicationStep(index)}
                                  className="p-1 text-neutral-400 transition-colors hover:text-btgold disabled:opacity-40"
                                  disabled={replicationSteps.length === 1}
                                >
                                  <svg
                                    xmlns="http://www.w3.org/2000/svg"
                                    className="h-5 w-5"
                                    viewBox="0 0 20 20"
                                    fill="currentColor"
                                  >
                                    <path
                                      fillRule="evenodd"
                                      d="M4.293 4.293a1 1 0 011.414 0L10 8.586l4.293-4.293a1 1 0 111.414 1.414L11.414 10l4.293 4.293a1 1 0 01-1.414 1.414L10 11.414l-4.293 4.293a1 1 0 01-1.414-1.414L8.586 10 4.293 5.707a1 1 0 010-1.414z"
                                      clipRule="evenodd"
                                    />
                                  </svg>
                                </button>
                              </span>
                            </BTTooltip>
                          </div>
                        ))}
                      </div>
                      <div>
                        <BTButton
                          variant="secondary"
                          size="compact"
                          onClick={addReplicationStep}
                        >
                          + Add Step
                        </BTButton>
                      </div>
                    </div>

                    <div className="flex flex-col gap-2">
                      <label className="ysabeauBold text-sm text-neutral-200">
                        Correct / Intended Behavior
                      </label>
                      <textarea
                        value={intendedBehavior}
                        onChange={(e) => setIntendedBehavior(e.target.value)}
                        className={cx(FIELD_TEXTAREA_CLASS, "h-24")}
                        placeholder="What should have happened instead?"
                      />
                    </div>

                    <div className="flex flex-col gap-2">
                      <label className="ysabeauBold text-sm text-neutral-200">
                        Source / Data (optional)
                      </label>
                      <textarea
                        value={sourceData}
                        onChange={(e) => setSourceData(e.target.value)}
                        className={cx(FIELD_TEXTAREA_CLASS, "h-24")}
                        placeholder="Links, screenshots, logs, item IDs, mob names, map location, etc."
                      />
                    </div>

                    <div className="flex flex-col gap-2">
                      <label className="ysabeauBold text-sm text-neutral-200">
                        Screenshots (optional)
                      </label>
                      {useNativeScreenshotPicker ? (
                        <BTButton
                          variant="secondary"
                          size="compact"
                          onClick={handleScreenshotDialog}
                          className="self-start"
                        >
                          Add Screenshots
                        </BTButton>
                      ) : (
                        <input
                          type="file"
                          accept="image/*"
                          multiple
                          onChange={handleScreenshotUpload}
                          className="bt-border w-full bg-black/40 p-2 text-sm text-neutral-100 file:mr-3 file:border-0 file:bg-neutral-700 file:px-2 file:py-1 file:text-neutral-100 hover:file:bg-neutral-600"
                        />
                      )}
                      <p className="text-[13px] text-neutral-400">
                        Up to {MAX_SCREENSHOTS} screenshots, max 5MB each.
                      </p>
                      {screenshots.length > 0 && (
                        <div className="grid grid-cols-2 gap-2">
                          {screenshots.map((imageSrc, index) => (
                            <div
                              key={`screenshot-${index}`}
                              className="bt-border relative overflow-hidden"
                            >
                              <img
                                src={imageSrc}
                                alt={`Bug screenshot ${index + 1}`}
                                className="h-24 w-full object-cover"
                              />
                              <button
                                onClick={() => removeScreenshot(index)}
                                className="bt-border absolute right-1 top-1 bg-black/80 px-2 py-1 text-[13px] text-neutral-100 hover:bg-black"
                              >
                                Remove
                              </button>
                            </div>
                          ))}
                        </div>
                      )}
                    </div>

                    <div className="flex flex-col gap-2">
                      <label className="ysabeauBold text-sm text-neutral-200">
                        Category
                      </label>
                      <SettingsSelectField
                        value={String(category)}
                        options={BUG_CATEGORY_OPTIONS}
                        onChange={(value) =>
                          setCategory(Number(value) as TicketCategory)
                        }
                        ariaLabel="Bug category"
                        triggerClassName="bt-field flex w-full items-center justify-between gap-1 px-[10px] text-left"
                        listClassName="bt-border overflow-y-auto bg-[#0a0a0a] p-1 shadow-[0_4px_12px_rgba(0,0,0,0.85)]"
                        optionClassName="block w-full px-2 py-2 text-left text-[15px] text-neutral-200 hover:bg-neutral-800"
                        selectedOptionClassName="block w-full bg-neutral-700 px-2 py-2 text-left text-[15px] text-white"
                      />
                    </div>

                    <div className="mt-2 flex justify-center">
                      <BTTextButton
                        className="w-[160px]"
                        onClick={handleCreateBug}
                        disabled={
                          isSubmitting ||
                          !title.trim() ||
                          !description.trim() ||
                          !intendedBehavior.trim() ||
                          !hasReplicationSteps
                        }
                      >
                        {isSubmitting ? "Processing..." : "Create Bug"}
                      </BTTextButton>
                    </div>
                  </div>
                )}

              {/* Bugs Hub View */}
              {!showBugForm && !selectedBugId && (
                <div className="flex w-full flex-col gap-4">
                  <div className="bt-border bg-black/40 p-3 text-sm text-neutral-300">
                    <div className="ysabeauBold mb-1 text-btgold">
                      Bug bounty reward
                    </div>
                    <div className="flex items-center gap-2">
                      <span>Closed bug reports are rewarded with</span>
                      <DAoCGold price={BUG_FIX_REWARD_PRICE} />
                    </div>
                  </div>

                  <div className="bt-border bg-black/30 p-3">
                    <div className="flex items-center gap-2">
                      <BTSearchField
                        containerClassName="flex-1"
                        value={searchQuery}
                        onChange={(e) => setSearchQuery(e.target.value)}
                        onSearch={handleSearchBugs}
                        placeholder="Search bug reports by title, symptoms, zone, quest, item, or class..."
                      />
                      {searchQuery.trim().length > 0 && (
                        <BTTextButton
                          className="w-[80px]"
                          onClick={() => {
                            setSearchQuery("");
                            setSearchResults([]);
                          }}
                        >
                          Clear
                        </BTTextButton>
                      )}
                      <BTTextButton
                        className="w-[110px]"
                        onClick={handleSearchBugs}
                        disabled={isSearching || !searchQuery.trim()}
                      >
                        {isSearching ? "..." : "Search"}
                      </BTTextButton>
                    </div>
                    <div className="mt-2 text-[13px] text-neutral-400">
                      Searches existing reports before you file a duplicate.
                      Results are ranked by title, description, and semantic
                      match.
                    </div>
                  </div>

                  <div className="-mb-4 flex items-center justify-between">
                    <BTTabsN
                      bare
                      value={activeTab}
                      onValueChange={(value) =>
                        setActiveTab(value as typeof activeTab)
                      }
                      tabs={[
                        { value: "my", label: "My Bugs" },
                        { value: "search", label: "Search" },
                      ]}
                    />
                    <BTTextButton
                      className="w-[160px] -translate-y-[10px]"
                      onClick={handleCreateNewBug}
                    >
                      Report a Bug
                    </BTTextButton>
                  </div>

                  {isLoading ? (
                    <div className="py-8 text-center text-sm text-neutral-300">
                      Loading bugs...
                    </div>
                  ) : activeTab === "my" ? (
                    // User's bugs section
                    <div className="bt-border bg-black/30 p-4">
                      <BTText
                        as="h3"
                        size="text-base"
                        bold
                        tone="gold"
                        className="mb-3"
                      >
                        My Bug Reports
                      </BTText>
                      {userBugs.length === 0 ? (
                        <div className="py-4 text-center">
                          <p className="mb-4 text-sm text-neutral-300">
                            You haven't reported any bugs yet.
                          </p>
                          <div className="flex justify-center">
                            <BTTextButton
                              className="w-[160px]"
                              onClick={handleCreateNewBug}
                            >
                              Report a Bug
                            </BTTextButton>
                          </div>
                        </div>
                      ) : (
                        <div className="custom-scrollbar max-h-[500px] overflow-y-auto pr-2">
                          {userBugs.map((bug) => (
                            <BugCard
                              key={bug.id}
                              bug={bug}
                              onClick={() => handleViewBugDetails(bug.id)}
                              showCategory
                              showVotes
                            />
                          ))}
                        </div>
                      )}
                    </div>
                  ) : activeTab === "wizard" ? (
                    // Wizard bugs section
                    <div className="bt-border bg-black/30 p-4">
                      <BTText
                        as="h3"
                        size="text-base"
                        bold
                        tone="gold"
                        className="mb-3"
                      >
                        Wizard Class Bugs
                      </BTText>
                      {classBugs.length === 0 ? (
                        <div className="py-4 text-center">
                          <p className="mb-4 text-sm text-neutral-300">
                            No bugs reported for Wizard class yet.
                          </p>
                        </div>
                      ) : (
                        <div className="custom-scrollbar max-h-[400px] overflow-y-auto pr-2">
                          {classBugs.map((bug) => (
                            <BugCard
                              key={bug.id}
                              bug={bug}
                              onClick={() => handleViewBugDetails(bug.id)}
                              showVotes
                            />
                          ))}
                        </div>
                      )}
                    </div>
                  ) : activeTab === "search" ? (
                    // Search bugs section
                    <div className="bt-border bg-black/30 p-4">
                      <div className="mb-3 flex items-center justify-between">
                        <BTText as="h3" size="text-base" bold tone="gold">
                          Search Results
                        </BTText>
                        {searchResults.length > 0 && (
                          <span className="text-[13px] text-neutral-400">
                            {searchResults.length} matching report
                            {searchResults.length === 1 ? "" : "s"}
                          </span>
                        )}
                      </div>

                      {isSearching ? (
                        <div className="py-8 text-center text-sm text-neutral-300">
                          Searching...
                        </div>
                      ) : searchResults.length === 0 ? (
                        searchQuery.trim() ? (
                          <div className="py-4 text-center">
                            <p className="text-sm text-neutral-300">
                              No matching bugs found.
                            </p>
                          </div>
                        ) : (
                          <div className="py-4 text-center">
                            <p className="text-sm text-neutral-300">
                              Enter search terms to find related bugs.
                            </p>
                          </div>
                        )
                      ) : (
                        <div className="custom-scrollbar max-h-[420px] overflow-y-auto pr-2">
                          {searchResults.map((bug) => (
                            <BugCard
                              key={bug.id}
                              bug={bug}
                              onClick={() => handleViewBugDetails(bug.id)}
                              showSimilarity
                            />
                          ))}
                        </div>
                      )}
                    </div>
                  ) : (
                    // All bugs section
                    <div className="custom-scrollbar max-h-[500px] overflow-y-auto pr-2">
                      {allBugs.length === 0 ? (
                        <div className="bt-border bg-black/30 p-4 py-8 text-center">
                          <p className="mb-4 text-sm text-neutral-300">
                            No bugs reported yet.
                          </p>
                          <div className="flex justify-center">
                            <BTTextButton
                              className="w-[220px]"
                              onClick={handleCreateNewBug}
                            >
                              Be the first to report a bug
                            </BTTextButton>
                          </div>
                        </div>
                      ) : (
                        allBugs.map((bug) => (
                          <BugCard
                            key={bug.id}
                            bug={bug}
                            onClick={() => handleViewBugDetails(bug.id)}
                            showCategory
                            showVotes
                          />
                        ))
                      )}
                    </div>
                  )}
                </div>
              )}

              {showRelatedBugs && selectedBugId === null && (
                <div className="bt-border flex flex-col gap-4 bg-black/30 p-4">
                  <BTText
                    as="h3"
                    size="text-base"
                    bold
                    tone="gold"
                    className="border-b border-neutral-800 pb-2 text-center"
                  >
                    Similar Bug Reports Found
                  </BTText>
                  <p className="text-sm text-neutral-300">
                    We found the following similar bug reports. Please check if
                    your issue has already been reported:
                  </p>

                  <div className="custom-scrollbar max-h-80 overflow-y-auto pr-2">
                    {relatedBugs.map((bug, index) => (
                      <BugCard
                        key={index}
                        bug={bug}
                        onClick={() => handleViewBugDetails(bug.id)}
                        showSimilarity
                        clampDescription={false}
                      />
                    ))}
                  </div>

                  <div className="mt-4 flex justify-between">
                    <BTTextButton
                      className="w-[160px]"
                      onClick={() => setShowRelatedBugs(false)}
                    >
                      Back
                    </BTTextButton>
                    <BTTextButton
                      className="w-[160px]"
                      onClick={handleSubmitAnyway}
                      disabled={isSubmitting}
                    >
                      Submit Anyway
                    </BTTextButton>
                  </div>
                </div>
              )}

              {submissionComplete && selectedBugId === null && (
                <div className="bt-border flex flex-col items-center gap-4 bg-black/30 p-4 py-8">
                  <div className="text-center">
                    <BTText
                      as="h3"
                      size="text-xl"
                      bold
                      tone="gold"
                      className="mb-2 border-b border-neutral-800 pb-2"
                    >
                      Thank You!
                    </BTText>
                    <p className="mb-4 text-sm text-neutral-200">
                      Your bug report has been successfully submitted.
                    </p>
                    <p className="text-[13px] text-neutral-400">
                      Our team will review your report and work on a solution.
                    </p>
                    <p className="mt-2 flex items-center justify-center gap-2 text-[13px] text-neutral-400">
                      Closed bug reports are rewarded with
                      <DAoCGold price={BUG_FIX_REWARD_PRICE} />
                    </p>
                  </div>

                  <BTTextButton className="w-[160px]" onClick={resetForm}>
                    Report Another
                  </BTTextButton>
                </div>
              )}
            </div>
          </div>
        </div>
      </div>
    </BTUIWindow>
  );
}
export default Bugs;
