import "./../shared.css";
import "react-toastify/dist/ReactToastify.css";
import { useState } from "react";
import { getCurrentWebviewWindow } from "@tauri-apps/api/webviewWindow";
import { toast, ToastContainer } from "react-toastify";
import BTUIWindow from "../components/BTUIWindow";
import DAoCButton from "../components/DAoCButton";
import {
  FEEDBACK_CATEGORIES,
  FeedbackCategory,
  submitFeedback,
} from "../api/feedback";
import { MessageType } from "../../websockets/MessageType";
import { WindowType } from "../../util";

const MIN_FEEDBACK_LENGTH = 10;
const MAX_FEEDBACK_LENGTH = 2000;

function Feedback() {
  const [category, setCategory] = useState<FeedbackCategory>("Launcher");
  const [message, setMessage] = useState("");
  const [isSubmitting, setIsSubmitting] = useState(false);
  const [isSubmitted, setIsSubmitted] = useState(false);

  const SIZE = {
    Width: 461,
    Height: 790,
  };

  const onWebsocketMessage = (wsMessage: any) => {
    if (wsMessage.payload.Type === MessageType.ClientState) {
      getCurrentWebviewWindow().destroy();
    }
  };

  const handleSubmit = async () => {
    const trimmed = message.trim();
    if (trimmed.length < MIN_FEEDBACK_LENGTH) {
      toast.error(
        `Please write at least ${MIN_FEEDBACK_LENGTH} characters of feedback.`,
      );
      return;
    }

    if (trimmed.length > MAX_FEEDBACK_LENGTH) {
      toast.error(`Feedback is limited to ${MAX_FEEDBACK_LENGTH} characters.`);
      return;
    }

    setIsSubmitting(true);
    try {
      const response = await submitFeedback({
        category,
        message: trimmed,
      });

      if (!response?.success) {
        toast.error(response?.error || "Failed to submit feedback.");
        return;
      }

      setIsSubmitted(true);
      setMessage("");
    } catch (error) {
      console.error("Error submitting feedback:", error);
      toast.error("Failed to submit feedback.");
    } finally {
      setIsSubmitting(false);
    }
  };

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
        <div className="pl-[15px] pr-[15px] h-[790px] select-none pt-[25px] pb-[15px] text-white text-base flex flex-col justify-start items-start gap-4">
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
                <div className="text-center ysabeauBold text-lg">Feedback</div>
              </div>
              <div className="p-4 w-full bg-neutral-900/30 rounded-b-md flex-1 min-h-0 overflow-y-auto">
                {!isSubmitted ? (
                  <div className="flex flex-col gap-4 w-full bg-neutral-900/50 p-4 rounded-md border border-neutral-700 shadow-md">
                    <div className="text-sm text-amber-100/90">
                      Share your ideas and pain points. Pick a category and tell
                      us what could be improved.
                    </div>

                    <div className="flex flex-col gap-2">
                      <label className="text-amber-100 font-semibold">
                        Category
                      </label>
                      <select
                        value={category}
                        onChange={(e) =>
                          setCategory(e.target.value as FeedbackCategory)
                        }
                        className="bg-neutral-700/70 border border-neutral-600 rounded-md p-2 text-amber-50 w-full"
                      >
                        {FEEDBACK_CATEGORIES.map((value) => (
                          <option
                            key={value}
                            value={value}
                            className="bg-neutral-800 text-amber-50"
                          >
                            {value}
                          </option>
                        ))}
                      </select>
                    </div>

                    <div className="flex flex-col gap-2">
                      <label className="text-amber-100 font-semibold">
                        Feedback
                      </label>
                      <textarea
                        value={message}
                        onChange={(e) => setMessage(e.target.value)}
                        className="bg-neutral-700/70 border border-neutral-600 rounded-md p-2 text-amber-50 w-full h-56 resize-none placeholder-amber-200/30"
                        placeholder="What is working well, what feels off, and what should we change?"
                        maxLength={MAX_FEEDBACK_LENGTH}
                      />
                      <div className="text-xs text-amber-200/70 text-right">
                        {message.trim().length}/{MAX_FEEDBACK_LENGTH}
                      </div>
                    </div>

                    <div className="flex justify-center mt-2">
                      <DAoCButton
                        onClick={handleSubmit}
                        className="w-40 py-3"
                        disabled={isSubmitting || message.trim().length === 0}
                      >
                        {isSubmitting ? "Submitting..." : "Submit Feedback"}
                      </DAoCButton>
                    </div>
                  </div>
                ) : (
                  <div className="flex flex-col items-center gap-4 py-8 bg-neutral-900/50 p-4 rounded-md border border-neutral-700 shadow-md">
                    <h3 className="text-2xl font-bold text-amber-400">
                      Thank You!
                    </h3>
                    <p className="text-center text-amber-50">
                      Your feedback was submitted successfully.
                    </p>
                    <DAoCButton
                      onClick={() => setIsSubmitted(false)}
                      className="w-40"
                    >
                      Send More
                    </DAoCButton>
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

export default Feedback;
