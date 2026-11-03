# Time Trial group features

## Leaderboard

Use `/timetrial leaderboard [definitionId]` (or `/timetrial lb`) to see the current week's completed runs, their group rosters, and completion times with millisecond precision. Clear trials rank by shortest completion time; fixed-duration kill-count trials rank by kills and also display duration. Abandoned runs do not qualify. Each completed attempt is a separate entry.

`GET /time-trials/leaderboard` exposes the same results, including participant names, raw `DurationMilliseconds`, and formatted `Duration`. Existing definition, week, limit, and ruleset filtering remain in place.

Wave-survival trials additionally show cleared waves and rank by waves, kills, and time. Use `/timetrial types` to discover supported modes; see [trial types](time-trial-types.md) for encounter configuration.

## Group exit

Use `/timetrial leave` to request a group exit. A native confirmation dialog appears before anyone moves. Accepting checks the run and leadership again, then returns the original trial participants who are still inside to their recorded entry locations. Players who have already left are not teleported again.

Once a trial has ended (completed, or out of time), anyone inside can use `/timetrial leave` to go back to where they started on their own, with no confirmation; the end-of-trial message says so. While a run is going, the rules below apply.

The current group leader must be a trial participant. For an ungrouped player, the original trial leader can end the run, including after the original group disbands. Cancelling leaves the trial running. Accepting abandons an unfinished trial; exiting after completion preserves the leaderboard result. If a return transfer fails, the occupied instance remains available for another exit attempt.

## Audit records

`TimeTrialEntered` and `TimeTrialLeft` use the existing buffered `AuditLogService`. Records identify the participant, run, definition, week, leader, status, elapsed time, and reason. Logging follows instance membership callbacks so ordinary exits are recorded as well as the group command. Repeated cleanup must not generate duplicate exit records.

## In-game verification

1. Start a trial with a group and check an entry audit for each participant.
2. Try leaving as a nonleader; verify nobody moves. As leader, cancel the confirmation and continue the trial.
3. Open a confirmation, transfer leadership, and accept; verify the old leader cannot end the trial.
4. Accept a valid confirmation during a run; verify all remaining participants return, downlevel effects clear, exit audits appear, and the abandoned attempt stays off the leaderboard.
5. Complete a trial, inspect group names and times through chat and the API, then leave; verify the completion result remains.
6. Exercise individual zone exits, disconnects, repeated cleanup, and an invalid return location; verify no duplicate exit audits and no occupied instance is removed by the group command.

These gameplay checks require a running server and clients; automated checks do not substitute for them.

## Fixed group and returning

A trial's group is fixed when it starts. Nobody inside a trial can invite players, and players inside a trial cannot be invited (the server's grouping rules refuse both, which covers /invite, the invite dialog and the group finder). Anyone who enters the instance without being on the roster is sent to their bind point.

A roster member who ends up outside while the run is still going (for example after going linkdead, or leaving by accident) can go back in at any time: through the Time Trial Guide (the window's **Return** banner, or the `[return]` whisper) or `/timetrial return`. A player who logs back in inside the instance stays there.

## Entering through the Time Trials Portal

Starting a trial (the window's **Enter trial**, the guide's `[enter]` whisper, or `/timetrial start`) prepares the instance but moves nobody. The guide and a chat message tell each group member to run into the Time Trials Portal; while they have a trial waiting, the portal takes them into it, and otherwise works as it always has. Players only ever see it called the Time Trials Portal. The server ignores the client's own zone jumps, so a portal only works where a server-side area stands on it: an `NPCArea_ZonePoint` whose jump targets are in regions 51, 151 or 181 (Albion's), or a `DOL.GS.TimeTrialPortal` area spawned at startup (Midgard's in Gotar, Hibernia's in Shannon Estuary). Walking into a `TimeTrialPortal` with no trial waiting explains what it is.

The clock starts when the first member arrives. Anyone still on their way gets two more minutes and is then left behind (they can still use **Return** afterwards). If nobody enters within ten minutes, the trial is cancelled.
