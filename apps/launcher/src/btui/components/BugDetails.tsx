import React, { useState, useEffect } from "react";
import {
  DBBug,
  getBugDetails,
  voteOnTicket,
  createBugComment,
  editBug,
} from "../api/bugs";
import { toast } from "react-toastify";
import DAoCButton from "./DAoCButton";
import { formatTimeAgo } from "../utils/timeUtils";

interface BugDetailsProps {
  bugId: string;
  onBack: () => void;
  currentUserId?: string; // To check if the current user is the owner
}

const BugDetails: React.FC<BugDetailsProps> = ({
  bugId,
  onBack,
  currentUserId,
}) => {
  const [bug, setBug] = useState<DBBug | null>(null);
  const [loading, setLoading] = useState(true);
  const [upvoting, setUpvoting] = useState(false);
  const [hasUpvoted, setHasUpvoted] = useState(false);
  const [commentText, setCommentText] = useState("");
  const [submittingComment, setSubmittingComment] = useState(false);
  const [isEditing, setIsEditing] = useState(false);
  const [editTitle, setEditTitle] = useState("");
  const [editDescription, setEditDescription] = useState("");
  const [isSubmittingEdit, setIsSubmittingEdit] = useState(false);
  const [isOwner, setIsOwner] = useState(false);
  const [showCommentForm, setShowCommentForm] = useState(false);

  useEffect(() => {
    if (!bugId) return;
    const fetchBugDetails = async () => {
      setLoading(true);
      try {
        console.log("Getting bug", bugId);
        const bugData = await getBugDetails(bugId);
        console.log("bugData", bugData);
        setBug(bugData);
        // Initialize hasUpvoted state with the value from the API
        if (bugData?.hasVoted) {
          setHasUpvoted(true);
        }
        // Set edit form initial values
        setEditTitle(bugData.title);
        setEditDescription(bugData.description);
        // Check if current user is the owner
        if (bugData.isOwner) {
          setIsOwner(true);
        }
      } catch (error) {
        console.error("Error fetching bug details:", error);
        toast.error("Failed to load bug details " + bugId);
      } finally {
        setLoading(false);
      }
    };

    fetchBugDetails();
  }, [bugId, currentUserId]);

  const handleUpvote = async () => {
    // Don't allow upvoting if the user has already voted
    if (hasUpvoted || bug?.hasVoted) return;

    setUpvoting(true);
    try {
      const result = await voteOnTicket(bugId);
      if (result.success) {
        setHasUpvoted(true);
        // Update the bug with incremented vote count and hasVoted flag
        if (bug) {
          setBug({
            ...bug,
            voteCount: (bug.voteCount || 0) + 1,
            hasVoted: true,
          });
        }
        toast.success("Bug upvoted successfully");
      } else {
        toast.error("Failed to upvote bug");
      }
    } catch (error) {
      console.error("Error upvoting bug:", error);
      toast.error("Failed to upvote bug");
    } finally {
      setUpvoting(false);
    }
  };

  const handleSubmitComment = async (e: React.FormEvent) => {
    e.preventDefault();
    if (!commentText.trim() || !bugId) return;

    setSubmittingComment(true);
    try {
      const result = await createBugComment(bugId, commentText.trim());
      if (result.success && result.comment) {
        // Update the bug with the new comment
        if (bug) {
          const updatedComments = [result.comment, ...(bug.comments || [])];
          setBug({
            ...bug,
            comments: updatedComments,
          });
        }
        setCommentText(""); // Clear the comment input
        setShowCommentForm(false); // Hide the comment form after submission
        // toast.success('Comment added successfully');
      } else {
        toast.error("Failed to add comment");
      }
    } catch (error) {
      console.error("Error adding comment:", error);
      toast.error("Failed to add comment");
    } finally {
      setSubmittingComment(false);
    }
  };

  const toggleCommentForm = () => {
    setShowCommentForm(!showCommentForm);
    if (!showCommentForm) {
      setCommentText(""); // Clear the comment input when opening the form
    }
  };

  if (loading) {
    return (
      <div className="flex flex-col items-center justify-center h-full p-4">
        <div className="text-white text-lg">Loading bug details...</div>
      </div>
    );
  }

  if (!bug) {
    return (
      <div className="flex flex-col items-center justify-center h-full p-4">
        <div className="text-white text-lg">Bug not found</div>
        <DAoCButton onClick={onBack} className="mt-4 w-32">
          Back
        </DAoCButton>
      </div>
    );
  }

  const handleStartEdit = () => {
    setIsEditing(true);
    setEditTitle(bug?.title || "");
    setEditDescription(bug?.description || "");
  };

  const handleCancelEdit = () => {
    setIsEditing(false);
  };

  const handleSubmitEdit = async (e?: React.FormEvent) => {
    if (e) e.preventDefault();
    if (!bugId || !editTitle.trim()) return;

    setIsSubmittingEdit(true);
    try {
      const updates = {
        title: editTitle.trim(),
        description: editDescription.trim(),
      };

      const result = await editBug(bugId, updates);
      if (result.success && result.bug) {
        // Update the bug with the edited data
        setBug(result.bug);
        setIsEditing(false);
        toast.success("Bug updated successfully");
      } else {
        toast.error("Failed to update bug");
      }
    } catch (error) {
      console.error("Error updating bug:", error);
      toast.error("Failed to update bug");
    } finally {
      setIsSubmittingEdit(false);
    }
  };

  return (
    <div className="flex flex-col gap-4 p-4 overflow-hidden">
      <div className="flex justify-between items-center bg-neutral-900/70 p-3 rounded-md border border-neutral-700 shadow-md">
        <div className="flex items-center gap-2">
          <span className="text-sm text-amber-200/80">
            {bug.voteCount || 0} {bug.voteCount === 1 ? "vote" : "votes"}
          </span>
          <DAoCButton
            onClick={handleUpvote}
            className={`px-3 py-1 text-sm ${hasUpvoted || bug?.hasVoted ? "bg-green-700/60 border border-green-500/70 text-green-300 hover:text-green-300 hover:bg-green-700/60" : ""}`}
            disabled={upvoting || hasUpvoted || bug?.hasVoted}
          >
            {upvoting
              ? "Upvoting..."
              : hasUpvoted || bug?.hasVoted
                ? "✓ Upvoted"
                : "Upvote"}
          </DAoCButton>
        </div>
        {isOwner && !isEditing && (
          <DAoCButton onClick={handleStartEdit} className="px-3 py-1 text-sm">
            Edit
          </DAoCButton>
        )}
      </div>

      <div className="bg-neutral-800 p-3 py-2 rounded-md border border-neutral-700 shadow-md">
        {isEditing ? (
          <form onSubmit={(e) => handleSubmitEdit(e)} className="space-y-3">
            <div>
              <label
                htmlFor="editTitle"
                className="block text-sm font-medium text-amber-200 mb-1"
              >
                Title
              </label>
              <input
                id="editTitle"
                type="text"
                value={editTitle}
                onChange={(e) => setEditTitle(e.target.value)}
                className="w-full p-2 bg-neutral-700/70 border border-neutral-600 rounded-md text-amber-50"
                disabled={isSubmittingEdit}
                required
              />
            </div>
            <div>
              <label
                htmlFor="editDescription"
                className="block text-sm font-medium text-amber-200 mb-1"
              >
                Description
              </label>
              <textarea
                id="editDescription"
                value={editDescription}
                onChange={(e) => setEditDescription(e.target.value)}
                className="w-full p-2 bg-neutral-700/70 border border-neutral-600 rounded-md text-amber-50"
                rows={5}
                disabled={isSubmittingEdit}
                required
              />
            </div>
            <div className="flex justify-end space-x-2">
              <DAoCButton
                onClick={handleCancelEdit}
                className="px-3 py-1 bg-neutral-700"
                disabled={isSubmittingEdit}
              >
                Cancel
              </DAoCButton>
              <DAoCButton
                onClick={handleSubmitEdit}
                className="px-3 py-1"
                disabled={isSubmittingEdit || !editTitle.trim()}
              >
                {isSubmittingEdit ? "Saving..." : "Save Changes"}
              </DAoCButton>
            </div>
          </form>
        ) : (
          <>
            <h3 className="text-xl font-bold text-amber-100 leading-none h-[25px] overflow-auto">
              {bug.title}
            </h3>
            <div className="text-left text-amber-50 whitespace-pre-wrap mt-2 h-[150px] overflow-auto">
              {bug.description}{" "}
            </div>
            {bug.screenshots && bug.screenshots.length > 0 && (
              <div className="mt-3 grid grid-cols-4 gap-2">
                {bug.screenshots.map((screenshot, index) => (
                  <a
                    key={`${screenshot}-${index}`}
                    href={screenshot}
                    target="_blank"
                    rel="noreferrer"
                    className="block aspect-video overflow-hidden rounded border border-amber-700/60 bg-neutral-950"
                  >
                    <img
                      src={screenshot}
                      alt={`Bug screenshot ${index + 1}`}
                      className="h-full w-full object-cover"
                    />
                  </a>
                ))}
              </div>
            )}
          </>
        )}
      </div>

      {/* Comments Section */}
      {!isEditing && (
        <div className="bg-neutral-900/50 p-4 py-2 rounded-md border border-neutral-700 h-[350px]">
          <div className="flex justify-between items-center mb-3 border-b border-amber-900/50 pb-2">
            <h4 className="text-lg font-semibold text-amber-200">Comments</h4>
            <DAoCButton
              onClick={toggleCommentForm}
              className="px-3 py-1 text-sm"
            >
              {showCommentForm ? "Cancel" : "Add Comment"}
            </DAoCButton>
          </div>

          {!showCommentForm ? (
            /* Comment List with scrollbar - only shown when not adding a comment */
            <div className="space-y-2 mb-2 max-h-[280px] overflow-y-auto pr-2 custom-scrollbar">
              {bug.comments && bug.comments.length > 0 ? (
                bug.comments.map((comment, index) => (
                  <div
                    key={comment.id || index}
                    className="bg-neutral-800 p-2 rounded-md border border-neutral-600 shadow-md"
                  >
                    {/* Owner and timestamp at the top */}
                    <div className="text-xs text-amber-300/80 mb-1 flex justify-between border-b border-neutral-700 pb-1">
                      <span className="font-bold">
                        {comment.ownerName || "Anonymous"}
                      </span>
                      <span>{formatTimeAgo(comment.createdAt)}</span>
                    </div>
                    <p className="text-amber-50 whitespace-pre-wrap text-left leading-none">
                      {comment.text}
                    </p>
                  </div>
                ))
              ) : (
                <div className="text-neutral-400 italic">No comments yet</div>
              )}
            </div>
          ) : (
            /* Comment Form - only shown when adding a comment */
            <div className="bg-neutral-800/50 p-3 rounded-md border border-neutral-700">
              <div className="flex flex-col space-y-2">
                <textarea
                  value={commentText}
                  onChange={(e) => setCommentText(e.target.value)}
                  placeholder="Write your comment here..."
                  className="w-full p-2 bg-neutral-700/70 border border-neutral-600 rounded-md text-amber-50 placeholder-amber-200/30"
                  rows={3}
                  disabled={submittingComment}
                  autoFocus
                />
                <div className="flex justify-end">
                  <DAoCButton
                    onClick={() => {
                      if (commentText.trim()) {
                        handleSubmitComment(
                          new Event("submit") as unknown as React.FormEvent,
                        );
                      }
                    }}
                    className="px-4 py-2"
                    disabled={!commentText.trim() || submittingComment}
                  >
                    {submittingComment ? "Submitting..." : "Submit Comment"}
                  </DAoCButton>
                </div>
              </div>
            </div>
          )}
        </div>
      )}

      {/* Back button moved to the title bar */}
    </div>
  );
};

export default BugDetails;
