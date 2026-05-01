import "./../shared.css";
import "./../components/tooltip.css";

import "react-toastify/dist/ReactToastify.css";
import { getCurrentWebviewWindow } from "@tauri-apps/api/webviewWindow";
import BTUIWindow from "../components/BTUIWindow";
import { useState, useEffect, ChangeEvent, useRef } from "react";
import { MessageType } from "../../websockets/MessageType";
import { WindowType } from "../../util";
import DAoCButton from "../components/DAoCButton";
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

  const SIZE = {
    Width: 461,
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
        console.log("[Bugs] myBugsData", myBugsData);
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
    } else if (message.payload.Type == MessageType.ClientState) {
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
      setScreenshots((prev) => [...prev, ...loaded].slice(0, MAX_SCREENSHOTS));
    } catch (error) {
      console.error("Failed to upload screenshot:", error);
      toast.error("Failed to read one or more screenshots.");
    } finally {
      e.target.value = "";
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

  return (
    <BTUIWindow
      width={SIZE.Width}
      height={SIZE.Height}
      containerClassName={`bg_bug w-[${SIZE.Width}px] h-[${SIZE.Height}px]`}
      type={WindowType.Craft}
      onWebsocketMessage={onWebsocketMessage}
    >
      <div id="mainBTdUI">
        <ToastContainer position="top-right" autoClose={3000} />
        <div
          className={`pl-[15px] pr-[15px] h-[790px] select-none pt-[25px] pb-[15px] text-white text-base flex flex-col justify-start items-start gap-4`}
        >
          <button
            data-tauri-drag-region
            className="absolute left-[0px] top-0 w-[20px] h-[20px] cursor-move"
          ></button>
          <button
            onClick={() => getCurrentWebviewWindow().hide()}
            className="absolute right-[0px] top-0 w-[30px] h-[30px]"
          ></button>

          <div className="flex justify-start items-start gap-2 w-full ysabeau flex-1 min-h-0">
            <div className="border border-black border-opacity-50 rounded-md w-full h-full flex flex-col">
              <div className="flex justify-between items-center px-2 bg-black rounded-t-md flex-shrink-0">
                <div className="flex items-center gap-2">
                  {selectedBugId !== null && (
                    <button
                      onClick={() => setSelectedBugId(null)}
                      className="text-amber-400 hover:text-amber-300 text-sm flex items-center"
                    >
                      ← Back
                    </button>
                  )}
                  <div className="text-center ysabeauBold text-lg">
                    {showBugForm ? "Report a Bug" : "Bug Reports"}
                  </div>
                </div>
                {showBugForm && (
                  <button
                    onClick={handleBackToHub}
                    className="text-amber-400 hover:text-amber-300 text-sm"
                  >
                    Back to Hub
                  </button>
                )}
              </div>
              <div
                ref={contentScrollRef}
                className="p-4 w-full bg-neutral-900/30 rounded-b-md flex-1 min-h-0 overflow-y-auto"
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
                    <div className="flex flex-col gap-4 w-full bg-neutral-900/50 p-4 rounded-md border border-neutral-700 shadow-md">
                      {qualityFeedback.length > 0 && (
                        <div className="bg-red-950/40 border border-red-700/70 rounded-md p-3 text-sm text-red-100">
                          <div className="font-semibold text-red-200 mb-1">
                            Add a bit more detail
                          </div>
                          <ul className="list-disc pl-5 space-y-1">
                            {qualityFeedback.map((feedback, index) => (
                              <li key={`quality-feedback-${index}`}>
                                {feedback}
                              </li>
                            ))}
                          </ul>
                        </div>
                      )}

                      <div className="bg-blue-900/20 border border-blue-700/50 rounded-md p-3 text-sm text-blue-100">
                        <div className="font-semibold text-blue-200 mb-1">
                          Better bug reports = faster fixes
                        </div>
                        <ul className="list-disc pl-5 space-y-1 text-blue-100/90">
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

                      <div className="bg-amber-900/20 border border-amber-700/50 rounded-md p-3 text-sm text-amber-100">
                        <div className="font-semibold text-amber-200 mb-1">
                          Closed bug reward
                        </div>
                        <div className="flex items-center gap-2">
                          <span>Closed bugs are rewarded with</span>
                          <DAoCGold price={BUG_FIX_REWARD_PRICE} />
                        </div>
                      </div>

                      <div className="flex flex-col gap-2">
                        <label className="text-amber-100 font-semibold">
                          Title
                        </label>
                        <input
                          type="text"
                          value={title}
                          onChange={(e) => {
                            console.log(
                              "[Bugs] change title to ",
                              e.target.value,
                            );
                            setTitle(e.target.value);
                          }}
                          className="bg-neutral-700/70 border border-neutral-600 rounded-md p-2 text-amber-50 w-full placeholder-amber-200/30"
                          placeholder="Enter bug title"
                        />
                      </div>

                      <div className="flex flex-col gap-2">
                        <label className="text-amber-100 font-semibold">
                          Detailed Description
                        </label>
                        <textarea
                          value={description}
                          onChange={(e) => setDescription(e.target.value)}
                          className="bg-neutral-700/70 border border-neutral-600 rounded-md p-2 text-amber-50 w-full h-32 resize-none placeholder-amber-200/30"
                          placeholder="What happened? Include context and what you were doing before the issue occurred."
                        />
                      </div>

                      <div className="flex flex-col gap-2">
                        <label className="text-amber-100 font-semibold">
                          Reproduction Steps
                        </label>
                        <div className="flex flex-col gap-2">
                          {replicationSteps.map((step, index) => (
                            <div
                              key={index}
                              className="flex gap-2 items-center"
                            >
                              <span className="text-amber-200/80 text-sm w-6">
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
                                className="bg-neutral-700/70 border border-neutral-600 rounded-md p-2 text-amber-50 w-full h-20 resize-none placeholder-amber-200/30"
                                placeholder={`Step ${index + 1}`}
                              />
                              <button
                                onClick={() => removeReplicationStep(index)}
                                className="text-amber-400 hover:text-amber-300 p-1 transition-colors"
                                disabled={replicationSteps.length === 1}
                                title="Remove step"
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
                            </div>
                          ))}
                        </div>
                        <div>
                          <DAoCButton
                            onClick={addReplicationStep}
                            className="px-3 py-1 text-sm"
                          >
                            + Add Step
                          </DAoCButton>
                        </div>
                      </div>

                      <div className="flex flex-col gap-2">
                        <label className="text-amber-100 font-semibold">
                          Correct / Intended Behavior
                        </label>
                        <textarea
                          value={intendedBehavior}
                          onChange={(e) => setIntendedBehavior(e.target.value)}
                          className="bg-neutral-700/70 border border-neutral-600 rounded-md p-2 text-amber-50 w-full h-24 resize-none placeholder-amber-200/30"
                          placeholder="What should have happened instead?"
                        />
                      </div>

                      <div className="flex flex-col gap-2">
                        <label className="text-amber-100 font-semibold">
                          Source / Data (optional)
                        </label>
                        <textarea
                          value={sourceData}
                          onChange={(e) => setSourceData(e.target.value)}
                          className="bg-neutral-700/70 border border-neutral-600 rounded-md p-2 text-amber-50 w-full h-24 resize-none placeholder-amber-200/30"
                          placeholder="Links, screenshots, logs, item IDs, mob names, map location, etc."
                        />
                      </div>

                      <div className="flex flex-col gap-2">
                        <label className="text-amber-100 font-semibold">
                          Screenshots (optional)
                        </label>
                        <input
                          type="file"
                          accept="image/*"
                          multiple
                          onChange={handleScreenshotUpload}
                          className="bg-neutral-700/70 border border-neutral-600 rounded-md p-2 text-amber-50 w-full file:mr-3 file:py-1 file:px-2 file:border-0 file:bg-amber-700 file:text-amber-50 file:rounded"
                        />
                        <p className="text-xs text-amber-200/70">
                          Up to {MAX_SCREENSHOTS} screenshots, max 5MB each.
                        </p>
                        {screenshots.length > 0 && (
                          <div className="grid grid-cols-2 gap-2">
                            {screenshots.map((imageSrc, index) => (
                              <div
                                key={`screenshot-${index}`}
                                className="relative border border-neutral-600 rounded-md overflow-hidden"
                              >
                                <img
                                  src={imageSrc}
                                  alt={`Bug screenshot ${index + 1}`}
                                  className="w-full h-24 object-cover"
                                />
                                <button
                                  onClick={() => removeScreenshot(index)}
                                  className="absolute top-1 right-1 text-xs px-2 py-1 bg-black/70 text-amber-100 rounded hover:bg-black"
                                >
                                  Remove
                                </button>
                              </div>
                            ))}
                          </div>
                        )}
                      </div>

                      <div className="flex flex-col gap-2">
                        <label className="text-amber-100 font-semibold">
                          Category
                        </label>
                        <div className="relative">
                          <select
                            value={category}
                            onChange={(e) =>
                              setCategory(
                                Number(e.target.value) as TicketCategory,
                              )
                            }
                            className="bg-neutral-700/70 border border-neutral-600 hover:border-amber-500 focus:border-amber-400 focus:outline-none rounded-md p-2 text-amber-50 w-full appearance-none cursor-pointer transition-colors"
                            style={{
                              WebkitAppearance: "none",
                              MozAppearance: "none",
                            }}
                          >
                            <option
                              className="bg-neutral-800 text-amber-50 hover:bg-neutral-700"
                              value={TicketCategory.Launcher}
                            >
                              Launcher
                            </option>
                            <option
                              className="bg-neutral-800 text-amber-50 hover:bg-neutral-700"
                              value={TicketCategory.Class}
                            >
                              Class
                            </option>
                            <option
                              className="bg-neutral-800 text-amber-50 hover:bg-neutral-700"
                              value={TicketCategory.PvE}
                            >
                              PvE
                            </option>
                            <option
                              className="bg-neutral-800 text-amber-50 hover:bg-neutral-700"
                              value={TicketCategory.RvR}
                            >
                              RvR
                            </option>
                            <option
                              className="bg-neutral-800 text-amber-50 hover:bg-neutral-700"
                              value={TicketCategory.Thidranki}
                            >
                              Thidranki
                            </option>
                          </select>
                          <div className="absolute inset-y-0 right-0 flex items-center px-2 pointer-events-none text-amber-400">
                            <svg
                              xmlns="http://www.w3.org/2000/svg"
                              className="h-5 w-5"
                              viewBox="0 0 20 20"
                              fill="currentColor"
                            >
                              <path
                                fillRule="evenodd"
                                d="M5.293 7.293a1 1 0 011.414 0L10 10.586l3.293-3.293a1 1 0 111.414 1.414l-4 4a1 1 0 01-1.414 0l-4-4a1 1 0 010-1.414z"
                                clipRule="evenodd"
                              />
                            </svg>
                          </div>
                        </div>
                      </div>

                      <div className="flex justify-center mt-2">
                        <DAoCButton
                          onClick={handleCreateBug}
                          className="w-40 py-3"
                          disabled={
                            isSubmitting ||
                            !title.trim() ||
                            !description.trim() ||
                            !intendedBehavior.trim() ||
                            !hasReplicationSteps
                          }
                        >
                          {isSubmitting ? "Processing..." : "Create Bug"}
                        </DAoCButton>
                      </div>
                    </div>
                  )}

                {/* Bugs Hub View */}
                {!showBugForm && !selectedBugId && (
                  <div className="flex flex-col gap-4 w-full">
                    <div className="bg-amber-900/20 border border-amber-700/50 rounded-md p-3 text-sm text-amber-100">
                      <div className="font-semibold text-amber-200 mb-1">
                        Bug bounty reward
                      </div>
                      <div className="flex items-center gap-2">
                        <span>Closed bug reports are rewarded with</span>
                        <DAoCGold price={BUG_FIX_REWARD_PRICE} />
                      </div>
                    </div>

                    <div className="flex justify-between items-center mb-4">
                      <div className="flex gap-4">
                        <button
                          onClick={() => setActiveTab("my")}
                          className={`text-lg font-bold ${
                            activeTab === "my"
                              ? "text-amber-400 border-b-2 border-amber-400"
                              : "text-amber-100 hover:text-amber-300"
                          }`}
                        >
                          My Bugs
                        </button>
                        <button
                          onClick={() => setActiveTab("search")}
                          className={`text-lg font-bold ${
                            activeTab === "search"
                              ? "text-amber-400 border-b-2 border-amber-400"
                              : "text-amber-100 hover:text-amber-300"
                          }`}
                        >
                          Search
                        </button>
                      </div>
                      <DAoCButton
                        onClick={handleCreateNewBug}
                        className="px-4 py-2"
                      >
                        Report New Bug
                      </DAoCButton>
                    </div>

                    {isLoading ? (
                      <div className="text-center py-8 text-amber-100">
                        Loading bugs...
                      </div>
                    ) : activeTab === "my" ? (
                      // User's bugs section
                      <div className="bg-neutral-900/30 p-4 rounded-md border border-neutral-700 h-full">
                        <h3 className="text-lg font-bold text-amber-100 mb-3">
                          My Bug Reports
                        </h3>
                        {userBugs.length === 0 ? (
                          <div className="text-center py-4">
                            <p className="text-amber-100 mb-4">
                              You haven't reported any bugs yet.
                            </p>
                            <DAoCButton
                              onClick={handleCreateNewBug}
                              className="px-4 py-2"
                            >
                              Report a Bug
                            </DAoCButton>
                          </div>
                        ) : (
                          <div className="max-h-[500px] overflow-y-auto pr-2 custom-scrollbar">
                            {userBugs.map((bug) => (
                              <div
                                key={bug.id}
                                className="bg-neutral-800 p-3 rounded-md mb-3 border border-neutral-600 shadow-md cursor-pointer hover:border-amber-500 transition-colors"
                                onClick={() => handleViewBugDetails(bug.id)}
                              >
                                <h4 className="font-bold text-amber-100">
                                  {bug.title}
                                </h4>
                                <p className="text-sm text-amber-50/80 mt-1 line-clamp-2">
                                  {bug.description}
                                </p>
                                {bug.category !== undefined && (
                                  <div className="mt-2 text-xs">
                                    <span className="bg-amber-800/50 text-amber-200 px-2 py-1 rounded-md">
                                      {TicketCategory[bug.category]}
                                    </span>
                                  </div>
                                )}
                                {bug.voteCount !== undefined && (
                                  <div className="flex items-center mt-2 text-xs text-amber-200/70">
                                    <span>Votes: {bug.voteCount}</span>
                                  </div>
                                )}
                              </div>
                            ))}
                          </div>
                        )}
                      </div>
                    ) : activeTab === "wizard" ? (
                      // Wizard bugs section
                      <div className="bg-neutral-900/30 p-4 rounded-md border border-neutral-700">
                        <h3 className="text-lg font-bold text-amber-100 mb-3">
                          Wizard Class Bugs
                        </h3>
                        {classBugs.length === 0 ? (
                          <div className="text-center py-4">
                            <p className="text-amber-100 mb-4">
                              No bugs reported for Wizard class yet.
                            </p>
                          </div>
                        ) : (
                          <div className="max-h-[400px] overflow-y-auto pr-2 custom-scrollbar">
                            {classBugs.map((bug) => (
                              <div
                                key={bug.id}
                                className="bg-neutral-800 p-3 rounded-md mb-3 border border-neutral-600 shadow-md cursor-pointer hover:border-amber-500 transition-colors"
                                onClick={() => handleViewBugDetails(bug.id)}
                              >
                                <h4 className="font-bold text-amber-100">
                                  {bug.title}
                                </h4>
                                <p className="text-sm text-amber-50/80 mt-1 line-clamp-2">
                                  {bug.description}
                                </p>
                                {bug.voteCount !== undefined && (
                                  <div className="flex items-center mt-2 text-xs text-amber-200/70">
                                    <span>Votes: {bug.voteCount}</span>
                                  </div>
                                )}
                              </div>
                            ))}
                          </div>
                        )}
                      </div>
                    ) : activeTab === "search" ? (
                      // Search bugs section
                      <div className="bg-neutral-900/30 p-4 rounded-md border border-neutral-700">
                        <h3 className="text-lg font-bold text-amber-100 mb-3">
                          Search Bug Reports
                        </h3>
                        <div className="flex mb-4">
                          <BTInput
                            type="text"
                            value={searchQuery}
                            onChange={(e) => setSearchQuery(e.target.value)}
                            placeholder="Enter search terms..."
                            className="bg-neutral-700/70 border border-neutral-600 rounded-l-md p-2 text-amber-50 w-full placeholder-amber-200/30"
                            onKeyDown={(e) => {
                              if (e.key === "Enter" && searchQuery.trim()) {
                                e.preventDefault();
                                setIsSearching(true);
                                findRelatedBugs({
                                  id: "",
                                  title: searchQuery,
                                  description: searchQuery,
                                  limit: 20,
                                })
                                  .then((response) => {
                                    const results = response.results.map(
                                      (result) => ({
                                        id: result.id,
                                        title: result.title,
                                        description: result.description,
                                        similarity: (result as any).similarity,
                                      }),
                                    );
                                    setSearchResults(results);
                                    setIsSearching(false);
                                  })
                                  .catch((error) => {
                                    console.error(
                                      "Error searching bugs:",
                                      error,
                                    );
                                    toast.error("Failed to search bugs");
                                    setIsSearching(false);
                                  });
                              }
                            }}
                          />
                          <DAoCButton
                            onClick={async () => {
                              if (!searchQuery.trim()) return;

                              setIsSearching(true);
                              try {
                                const response = await findRelatedBugs({
                                  id: "",
                                  title: searchQuery,
                                  description: searchQuery,
                                  limit: 20,
                                });

                                const results = response.results.map(
                                  (result) => ({
                                    id: result.id,
                                    title: result.title,
                                    description: result.description,
                                    similarity: (result as any).similarity,
                                  }),
                                );

                                setSearchResults(results);
                              } catch (error) {
                                console.error("Error searching bugs:", error);
                                toast.error("Failed to search bugs");
                              } finally {
                                setIsSearching(false);
                              }
                            }}
                            className="rounded-l-none"
                            disabled={isSearching || !searchQuery.trim()}
                          >
                            {isSearching ? "Searching..." : "Search"}
                          </DAoCButton>
                        </div>

                        {isSearching ? (
                          <div className="text-center py-8 text-amber-100">
                            Searching...
                          </div>
                        ) : searchResults.length === 0 ? (
                          searchQuery.trim() ? (
                            <div className="text-center py-4">
                              <p className="text-amber-100">
                                No matching bugs found.
                              </p>
                            </div>
                          ) : (
                            <div className="text-center py-4">
                              <p className="text-amber-100">
                                Enter search terms to find related bugs.
                              </p>
                            </div>
                          )
                        ) : (
                          <div className="max-h-[400px] overflow-y-auto pr-2 custom-scrollbar">
                            {searchResults.map((bug) => (
                              <div
                                key={bug.id}
                                className="bg-neutral-800 p-3 rounded-md mb-3 border border-neutral-600 shadow-md cursor-pointer hover:border-amber-500 transition-colors"
                                onClick={() => handleViewBugDetails(bug.id)}
                              >
                                <h4 className="font-bold text-amber-100">
                                  {bug.title}
                                </h4>
                                <p className="text-sm text-amber-50/80 mt-1 line-clamp-2">
                                  {bug.description}
                                </p>
                                {bug.similarity !== undefined && (
                                  <div className="flex justify-between items-center mt-2 border-t border-neutral-700 pt-1">
                                    <p className="text-xs text-amber-300/60">
                                      Similarity:{" "}
                                      {(bug.similarity * 100).toFixed(1)}%
                                    </p>
                                    <span className="text-xs text-amber-400">
                                      Click to view details
                                    </span>
                                  </div>
                                )}
                              </div>
                            ))}
                          </div>
                        )}
                      </div>
                    ) : (
                      // All bugs section
                      <div className="max-h-[500px] overflow-y-auto pr-2 custom-scrollbar">
                        {allBugs.length === 0 ? (
                          <div className="bg-neutral-900/50 p-4 rounded-md border border-neutral-700 text-center py-8">
                            <p className="text-amber-100 mb-4">
                              No bugs reported yet.
                            </p>
                            <DAoCButton
                              onClick={handleCreateNewBug}
                              className="px-4 py-2"
                            >
                              Be the first to report a bug
                            </DAoCButton>
                          </div>
                        ) : (
                          allBugs.map((bug) => (
                            <div
                              key={bug.id}
                              className="bg-neutral-800 p-3 rounded-md mb-3 border border-neutral-600 shadow-md cursor-pointer hover:border-amber-500 transition-colors"
                              onClick={() => handleViewBugDetails(bug.id)}
                            >
                              <h4 className="font-bold text-amber-100">
                                {bug.title}
                              </h4>
                              <p className="text-sm text-amber-50/80 mt-1 line-clamp-2">
                                {bug.description}
                              </p>
                              {bug.category !== undefined && (
                                <div className="mt-2 text-xs">
                                  <span className="bg-amber-800/50 text-amber-200 px-2 py-1 rounded-md">
                                    {TicketCategory[bug.category]}
                                  </span>
                                </div>
                              )}
                              {bug.voteCount !== undefined && (
                                <div className="flex items-center mt-2 text-xs text-amber-200/70">
                                  <span>Votes: {bug.voteCount}</span>
                                </div>
                              )}
                            </div>
                          ))
                        )}
                      </div>
                    )}
                  </div>
                )}

                {showRelatedBugs && selectedBugId === null && (
                  <div className="flex flex-col gap-4 bg-neutral-900/50 p-4 rounded-md border border-neutral-700 shadow-md">
                    <h3 className="text-xl font-bold text-center text-amber-100 border-b border-amber-900/50 pb-2">
                      Similar Bug Reports Found
                    </h3>
                    <p className="text-sm text-amber-50/90">
                      We found the following similar bug reports. Please check
                      if your issue has already been reported:
                    </p>

                    <div className="max-h-80 overflow-y-auto pr-2 custom-scrollbar">
                      {relatedBugs.map((bug, index) => (
                        <div
                          key={index}
                          className="bg-neutral-800 p-3 rounded-md mb-2 border border-neutral-600 shadow-md cursor-pointer hover:border-amber-500 transition-colors"
                          onClick={() => handleViewBugDetails(bug.id)}
                        >
                          <h4 className="font-bold text-amber-100">
                            {bug.title}
                          </h4>
                          <p className="text-sm text-amber-50/80 mt-1">
                            {bug.description}
                          </p>
                          <div className="flex justify-between items-center mt-2 border-t border-neutral-700 pt-1">
                            <p className="text-xs text-amber-300/60">
                              Similarity: {(bug.similarity! * 100).toFixed(1)}%
                            </p>
                            <span className="text-xs text-amber-400">
                              Click to view details
                            </span>
                          </div>
                        </div>
                      ))}
                    </div>

                    <div className="flex justify-between mt-4">
                      <DAoCButton
                        onClick={() => setShowRelatedBugs(false)}
                        className="w-40"
                      >
                        Back
                      </DAoCButton>
                      <DAoCButton
                        onClick={handleSubmitAnyway}
                        className="w-40"
                        disabled={isSubmitting}
                      >
                        Submit Anyway
                      </DAoCButton>
                    </div>
                  </div>
                )}

                {submissionComplete && selectedBugId === null && (
                  <div className="flex flex-col items-center gap-4 py-8 bg-neutral-900/50 p-4 rounded-md border border-neutral-700 shadow-md">
                    <div className="text-center">
                      <h3 className="text-2xl font-bold mb-2 text-amber-400 border-b border-amber-900/50 pb-2">
                        Thank You!
                      </h3>
                      <p className="mb-4 text-amber-50">
                        Your bug report has been successfully submitted.
                      </p>
                      <p className="text-sm text-amber-200/70">
                        Our team will review your report and work on a solution.
                      </p>
                      <p className="text-sm text-amber-200/70 flex items-center justify-center gap-2 mt-2">
                        Closed bug reports are rewarded with
                        <DAoCGold price={BUG_FIX_REWARD_PRICE} />
                      </p>
                    </div>

                    <div className="flex justify-center mt-4">
                      <DAoCButton onClick={resetForm} className="w-40">
                        Report Another
                      </DAoCButton>
                    </div>
                  </div>
                )}
              </div>
            </div>
          </div>
        </div>
      </div>
    </BTUIWindow>
  );
}
export default Bugs;
