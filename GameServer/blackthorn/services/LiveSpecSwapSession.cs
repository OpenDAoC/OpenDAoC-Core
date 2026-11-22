using System;

namespace DOL.GS
{
    // Accessed on the game loop only. Replayed acknowledgements must never apply
    // a build twice or start another swap before its quickbars have loaded.
    public sealed class LiveSpecSwapSession
    {
        public string Id { get; } = Guid.NewGuid().ToString("N");

        /// <summary>
        /// What <see cref="Commit"/> checks is still current: the spec id for a spec swap, the
        /// launcher quickbar slot for a quickbar-only swap.
        /// </summary>
        public int Previous { get; }
        public int Target { get; }

        /// <summary>
        /// The launcher quickbar slots saved and loaded. Equal to the spec ids unless bolster
        /// quickbars are involved (<see cref="BolsterQuickbarService"/>).
        /// </summary>
        public int PreviousSlot { get; }
        public int TargetSlot { get; }

        /// <summary>Only the quickbars change; the build stays as it is.</summary>
        public bool QuickbarsOnly { get; }

        public DateTime Created { get; }
        public DateTime Deadline { get; }
        public string Status { get; private set; } = "prepared";
        public string Error { get; private set; }
        public bool SkillsSent { get; set; }

        /// <summary>
        /// Hybrid spell renames for a first copy of the bars into a bolster slot
        /// (<see cref="BolsterSkills.GetHybridSpellRenames"/>), or null.
        /// </summary>
        public System.Collections.Generic.Dictionary<string, string> SpellRenames { get; set; }

        public LiveSpecSwapSession(int previous, int target, DateTime now)
            : this(previous, target, previous, target, false, now)
        {
        }

        public LiveSpecSwapSession(int previous, int target, int previousSlot, int targetSlot, bool quickbarsOnly, DateTime now)
        {
            Previous = previous;
            Target = target;
            PreviousSlot = previousSlot;
            TargetSlot = targetSlot;
            QuickbarsOnly = quickbarsOnly;
            Created = now;
            Deadline = now.AddSeconds(30);
        }

        /// <summary>Whether the launcher may still be working on this session.</summary>
        public bool IsInFlight(DateTime now)
        {
            return Status == "prepared" ? now <= Deadline
                : Status == "committed" && now <= Created.AddSeconds(90);
        }

        public string Commit(DateTime now, int current, Func<string> activate)
        {
            if (Status != "prepared") return Status;
            if (now > Deadline || current != Previous)
                return Abort("The spec swap expired or your active spec changed. Please try again.");
            Error = activate();
            Status = Error == null ? "committed" : "aborted";
            return Status;
        }

        public string Abort(string error)
        {
            if (Status == "prepared")
            {
                Error = error;
                Status = "aborted";
            }
            return Status;
        }

        public void Complete()
        {
            if (Status == "committed") Status = "complete";
        }
    }
}
