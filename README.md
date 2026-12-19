# Sentinel Goals

Track long-term FFXIV progress per character. The dashboard shows what remains, the pace you have recorded and activities that could advance several goals. Goals runs independently of Sentinel Hub. It never queues duties, controls your character or starts another plugin's workflow.

## Getting started

1. Install **Sentinel Goals** from the Sentinel Dalamud catalog. Enter `/sgoals` after logging in.
2. Select **New goal**. Choose a progress source and, where applicable, search by localized name or row ID. A collection scan can take a moment. Pick a personal target or use the current catalog size.
3. Set a name, priority, optional target date in YYYY-MM-DD format, activity, pin and notification interval. Select **Create goal**.
4. Select a row to inspect remaining work and daily gains. Use **Edit** to change the target or adjust a manual value. The source stays fixed to keep the history meaningful.
5. The star pins a goal. Pinned goals sort first, then priority and earliest deadline. **Archive** pauses a goal and preserves its history. **Restore** returns it to the dashboard.
6. **Appearance** switches between Modern 3 Obsidian and Modern 2 and adjusts text size. The title controls provide opacity and minimize. Reopen a minimized window with `/sgoals`.

## What each reading means

| Label | Source | Scope |
| --- | --- | --- |
| Game | Big Fish and Fishing log | Distinct rod entries in the game fishing log. Big Fish use the game's achievement-credit flag. Spearfishing is excluded. |
| Game | Mounts, minions, fashion accessories and blue magic | Character unlock flags for valid collection entries. Catalog sizes may include limited or currently unavailable rewards. |
| Game | Class or job | Level before level sync. |
| Game | Achievements earned or one achievement | Named achievements or a selected unlock. Open Achievements in game to load the list, then select **Tracking → Refresh**. Single unlocks use 0 or 1. Partial achievement counters are unavailable through this read path. |
| Saved | Game value awaiting verification | The last reading remains visible until the log is available. A missing or lower reading cannot erase progress. |
| Local | Duties, one duty or PvP duties | Observed Dalamud duty completion events. Specific duties use the Content Finder row ID. PvP counts completed duties including losses, independent of series rank. |
| Local | S and A ranks, battleleves and maps queued | Confirmed personal S credits from S Rank Sentinel, A credits from Sentinel Train, completions from Sentinel Leves and additions to the Hub map queue. SS marks, reports without credit and map removals do not count. |
| Manual | Custom counter | Enter a starting value, then use the dashboard controls or **Edit**. Suitable for older totals, PvP series levels and other unavailable counters. |

Local counters start at zero. They record only events received while the goal is active and the sender and Goals are both loaded. They cannot reconstruct earlier kills or missed events. Adding a shared activity affects suggestions only. It never gives two goals credit without their respective evidence.

## Progress and recommendations

- The first value sets the baseline. Gains record subsequent net changes on the UTC day observed. Weeks begin Monday. Months follow the UTC calendar. Lifetime gains equal the current value minus the original baseline. Manual corrections can produce a negative day.
- **History** switches between 7 and 28 days. Hover over a bar for the date and amount. Daily history is bounded to 400 entries per goal. **Est.** uses positive net progress over up to 28 calendar days, including zero days, after at least two observed dates. A deadline is shown separately. Offline or archived changes to a game total appear on the next successful observation.
- Configure 10%, 25%, 50% or completion-only milestones per goal. When a jump crosses several milestones, only the highest is reported. A manual correction and return to the previous high cannot repeat a milestone. **Tracking** also has a global notification switch.
- For suggestions, assign a common activity to at least two open goals. Goals considers priority, deadlines within a week, the next Scheduler Big Fish window and your time reserve. It suppresses suggestions during known reservations, active providers and busy game states. Times are rough allowances of 15 to 60 minutes and exclude queue delays. Check your schedule when forecasts are unavailable. The fishing log is read directly. Forecasts and provider activity depend on Sentinel Scheduler and its configured providers.

## Pinned views and local IPC

- `/sgoals overlay` toggles the floating window. Pin at least one goal. Drag its title while unlocked. In **Tracking**, set one to six rows, lock it for click-through or reset the position.
- In **Sentinel Hub**, use dashboard customization to show and order the Goals widget or add Quick Launch. The summary contains up to two pinned source labels, their counts and today's gains. Personal labels stay in Goals.
- For **Sentinel HUD**, enable **Tracking → Share pins with Sentinel HUD** for this character, then enable pinned goals on HUD's **General** page. The top-center HUD readout is independent of the movable overlay.
- Summary channels are `Sentinel.SentinelGoals.Summary.v1` and the opt-in `Sentinel.SentinelGoals.Hud.v1`. Goals consumes local SentinelCore signals, the three hunt/leve workflow busy functions and `Sentinel.SentinelScheduler.Window.v1`. It emits only numeric duty-completion and milestone signals. The integrations are optional.
- Configuration stays on this machine. A SHA-256 digest of character content ID selects the journal. No character name, raw ID, chat or authentication information is needed. User-entered labels remain in the local configuration. There is no external telemetry.
- Only selected sources are scanned, in bounded batches on the framework thread, about every 30 seconds. Optional workflow checks run at most once per second while the dashboard is visible. Changes to game readings and local credits are saved in batches, including a flush on unload and character change.

## Verification

Run `dotnet build -c Release` and `dotnet run --project tests -c Release` with .NET 10, Dalamud API 15 development libraries and the pinned SentinelCore packages prepared as in the release workflow. Test fixtures are excluded from the plugin.

For live validation, compare the fishing and unlock totals against your character log, verify a single personal hunt credit and a duty clear, and check a manual correction at a milestone. Confirm that Scheduler reservations suppress suggestions, sharing can be disabled and switching characters clears all displayed progress. Check the overlay's saved position at several UI scales and ensure HUD clicks pass through when locked.
