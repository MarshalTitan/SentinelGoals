# Sentinel Goals

Track long-term FFXIV progress per character. The dashboard shows what remains, the pace you have recorded and activities that could advance several goals. Goals runs independently of Sentinel Hub. It never queues duties, controls your character or starts another plugin's workflow.

## Getting started

1. Install **Sentinel Goals** from the Sentinel Dalamud catalog. Enter `/sgoals` after logging in.
2. Select **New goal**. Choose a progress source and, where applicable, search by localized name or row ID. A collection scan can take a moment. Pick a personal target or use the current catalog size.
3. Set a name, priority, optional target date in YYYY-MM-DD format, activity, pin and notification interval. Select **Create goal**.
4. Select a row to inspect remaining work and daily gains. Use **Edit** to change the target or adjust a manual value. The source stays fixed to keep the history meaningful.
5. The star pins a goal. Pinned goals sort first, then priority and earliest deadline. **Archive** pauses a goal and preserves its history. **Restore** returns it to the dashboard.
6. **Appearance** switches between Modern 3 Obsidian and Modern 2 and adjusts text size. The title controls provide opacity and minimize. Reopen a minimized window with `/sgoals`.

## Achievement watchlist

1. Open **Achievements** or use `/sgoals achievements`. Search by localized name, requirement, reward or row ID. Filter by completion, tracking state, category, job and reward. Job filtering uses the game’s class and job categories. A row without that metadata can still be found by name. Selecting the name expands the full requirement.
2. Choose **Add to Goals**. The star pins a goal. Select a goal to see the achievement, reward, current and required totals, percent, remaining count and measured gains. **Edit** changes its priority, deadline and notification settings. **Move up** and **Move down** set a custom order within the pinned and unpinned sections. **Priority sort** restores automatic order. **Remove** keeps history in Archive. Adding the achievement again restores that goal.
3. **History** shows observed changes and running totals by UTC date. Days without a counter reading are marked **No reading**. The completion list includes archived tracked achievements. Dates reflect when an unlock was first confirmed locally. Previously earned achievements can predate that observation. Changes between sessions are attributed to the day the game next reports them.
4. Use **Read** to prioritize one achievement. Native requests pause while busy or while the game’s Achievements window is visible. To refresh an unavailable reading, select it in the game’s Achievements window, then close that window and use **Read** while idle. **Refresh** schedules a new scan. The plugin cannot request every numerical value at once.

### Optional Blue Mage filter

In **Achievements**, open **All jobs** and select **Blue Mage · Azure**. This view includes Masked Carnivale feats and other Blue Mage achievements that may lack a job flag in the game catalog. Combine it with **Incomplete**, a category or a reward filter, then use **Add to Goals** to pin an entry. Choose **All jobs** to return to the full catalog.

While the filter is visible, Goals reads achievement IDs from the local `Sentinel.SentinelAzure.Progress.v1` channel. It accepts only the signed-in character's snapshot, up to ten seconds old. A missing, stale or mismatched response clears the filtered results. Goals gets names, requirements, counters and completion status from the game. Goals keeps tracking pinned entries if Azure is disabled.

### What the client can verify

- The game supplies completion flags separately from numerical counters. Only a loaded list can confirm an incomplete entry. Loading the list can take several seconds. Opening the game’s Achievements window may be necessary.
- The plugin checks the client’s single achievement progress slot for a fresh reply with the correct row ID, a positive maximum and a plausible current value. Inactive entries in the browser do not trigger mass progress requests. **In progress** is limited to measured counters, including saved tracked readings.
- An em dash or **Unavailable** means the client has not supplied a usable counter. The sheet can still describe the required actions and, for a simple counter, show its expected threshold. An unlock can be confirmed even without a number. A counter of zero is displayed only after a valid numerical reading.
- Existing single-achievement goals keep their unlock evidence. A newly measured counter gets its own baseline. Local duty, hunt and other Sentinel events cannot advance the same native achievement a second time.

## What each reading means

| Label | Source | Scope |
| --- | --- | --- |
| Game | Big Fish and Fishing log | Distinct rod entries in the game fishing log. Big Fish use the game's achievement-credit flag. Spearfishing is excluded. |
| Game | Mounts, minions, fashion accessories and blue magic | Character unlock flags for valid collection entries. Catalog sizes may include limited or currently unavailable rewards. |
| Game | Class or job | Level before level sync. |
| Game | Achievements earned or one achievement | Completion flags, the total count of named unlocks and verified progress for selected achievements. **Saved** indicates a reading retained from an earlier session. |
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

- `/sgoals overlay` toggles the floating window. Pin at least one goal. While unlocked, drag its title, adjust its own opacity, minimize it to the header or restore it with the plus button. In **Tracking**, set one to six rows, lock it for click-through or reset the position. Unlock it there to use the title controls again.
- In **Sentinel Hub**, use dashboard customization to show and order the Goals widget or add Quick Launch. The summary contains up to two pinned source labels, their counts and today's gains. Personal labels stay in Goals.
- For **Sentinel HUD**, enable **Tracking → Share pins with Sentinel HUD** for this character, then enable pinned goals on HUD's **General** page. The top-center HUD readout is independent of the movable overlay.
- **Tracking → Share totals with Duo** is off by default for each character. The local `Sentinel.SentinelGoals.Duo.v1` channel returns counts of active, completed among active, and pinned goals in that order, separated by pipes. It returns an empty string when disabled or logged out. Select which friends may receive totals separately in Duo. Goal names and individual achievement IDs stay out of this channel.
- `Sentinel.SentinelGoals.TrackItem.v1` takes a base item ID and opens a proposed manual acquisition goal. Review it and select **Create goal**. Item links return false when a draft or edit is in progress. Cancel or save the previous edit first.
- **Tracking → Share unfinished progress with local Roster** is optional per character. The local `Sentinel.SentinelGoals.Roster.v1` endpoint returns up to 32 unfinished counters in dashboard order, including source categories, optional game row IDs and measured figures. Custom names and character identities are excluded. Roster can save these readings for offline display. Turn off sharing and wait for Roster to refresh or remove the saved record in Roster.
- Summary channels are `Sentinel.SentinelGoals.Summary.v1` and the opt-in `Sentinel.SentinelGoals.Hud.v1`. Goals consumes local SentinelCore signals, the three hunt/leve workflow busy functions and `Sentinel.SentinelScheduler.Window.v1`. It emits only numeric duty-completion and milestone signals. The integrations are optional.
- Configuration stays on this machine. A SHA-256 digest of character content ID selects the journal. No character name, raw ID, chat or authentication information is needed. User-entered labels remain in the local configuration. There is no external telemetry.
- Selected game logs are checked in bounded batches on the framework thread about every 30 seconds. The achievement catalog builds on demand. Numerical requests are spaced at least 3.5 seconds apart and tracked measurements normally refresh about every three minutes or following a duty. Optional workflow checks run at most once per second while the dashboard is visible. Changes to game readings and local credits are saved in batches, including a flush on unload and character change.

## Verification

Run `dotnet build -c Release` and `dotnet run --project tests -c Release` with .NET 10, Dalamud API 15 development libraries and the pinned SentinelCore packages prepared as in the release workflow. Test fixtures are excluded from the plugin.

For live validation, compare the fishing and unlock totals against your character log, verify a single personal hunt credit and a duty clear, and check a manual correction at a milestone. Confirm that Scheduler reservations suppress suggestions, sharing can be disabled and switching characters clears all displayed progress. Check the overlay's saved position at several UI scales and ensure HUD clicks pass through when locked.

For an achievement check, compare a partly completed native counter with the first reading in Goals. Confirm no initial gain. Complete a qualifying duty and verify the change once after leaving the duty and settling loot. Reopen the plugin and check the same total, history, order and archived goals. Try an achievement without a numerical counter, inspect before and after a character switch, and verify Duo totals remain disabled for the second character.

For the optional Azure check, filter by **Blue Mage · Azure**, add one entry and verify its game reading. Disable Azure while the filter is open. The list should clear and the pinned goal should remain. Re-enable Azure and switch characters. Confirm the browser resets and only the new character's goals appear.
