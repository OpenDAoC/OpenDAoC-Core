using System;

namespace DOL.GS
{
    // Accessed on the game loop only. Replayed acknowledgements must never apply
    // a build twice or start another swap before its quickbars have loaded.
    public sealed class LiveSpecSwapSession
    {
        public string Id { get; } = Guid.NewGuid().ToString("N");
        public int Previous { get; }
        public int Target { get; }
        public DateTime Deadline { get; }
        public string Status { get; private set; } = "prepared";
        public string Error { get; private set; }
        public bool SkillsSent { get; set; }

        public LiveSpecSwapSession(int previous, int target, DateTime now)
        {
            Previous = previous;
            Target = target;
            Deadline = now.AddSeconds(30);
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
