# Sentinel Goals

## Install or update

In **Dalamud Settings → Experimental → Custom Plugin Repositories**, add `https://raw.githubusercontent.com/MarshalTitan/Sentinel/main/repo.json` once and save. Open `/xlplugins`, search for **Sentinel Goals** and choose **Install** or **Update**. The package includes its SentinelCore libraries.

To rebuild an installed version, open the [release tags](https://github.com/MarshalTitan/SentinelGoals/tags) and check out `v` followed by the four-part version shown in Dalamud. Use the dependency files and [validation workflow](.github/workflows/release.yml) from that tag.

Track long-term FFXIV progress per character. The dashboard shows what remains, the pace you have recorded and activities that could advance several goals. Goals runs independently of Sentinel Hub. It never queues duties, controls your character or starts another plugin's workflow.

## 0.3.1.0 · Automatic progress at login

Check **Automatic sync** and **Continue in the background** in **Achievements → Sync options** or use **Achievement sync** in Hub with `/shub sync`. Both default to on. Once the signed-in character's completion list is ready, Goals requests each currently obtainable incomplete achievement, including recently cached ones. Leave both plugin windows and FFXIV's achievement log closed. A paused character stays paused.

The login total comes from the character's current list. It excludes completed, legacy, removed, limited and unknown entries. Separate counters can still be checked by the normal queue. Goals and Hub report unique verified readings for this login and unavailable results separately. At 3.5 seconds between requests, 124 first-time checks take a little over seven minutes at best. Busy periods, retries and game response time may extend the wait.

On a return visit, Goals displays saved counts for this character as soon as the catalog is available, even while waiting for the completion list. **Last verified** distinguishes saved readings from live ones. Opening a page prioritizes those rows without starting the scan again. Pausing, changing areas and routine list updates preserve the pass. Background reading resumes when the game is free.

A row displays **— / 20** until a validated response arrives. A real zero appears as **0 / 20**. Subsequent checks keep the last verified number visible. The status line in Goals and Hub identifies the current hold or the ID being read. Recommended and Closest to completion keep their order while the same set of achievements stays on screen. Reopen the list or change the sort to rank it again.

### Windows release checks

[Windows validation](https://github.com/MarshalTitan/SentinelGoals/actions/runs/52058195427/job/160964822727) passed 223 checks, 24 embedded sync frames and 2,016 interface combinations. The simulated login exercised 124 unique counters without a visible window, a second login using saved data, priority changes, interruptions and a large tracked list. The reply tests use synthetic numbers. They do not measure a player's actual progress.

### Checking a delayed counter

Open `/shub sync` or **Goals → Achievements → Sync options** and expand **Native request details**. The completion list and progress slot have separate states. Check the last requested achievement ID, observed slot and last failure. The panel is local and omits character and account identifiers. If the receive listener is unavailable, the panel shows slot polling. Goals never clears an outstanding game request. A command already sent can finish while paused.

To check a full login pass, enable both options before logout. Sign back in outside a duty and leave all achievement windows closed until the pass has had time to finish. Then open the sync panel and record the login total, verified count, unavailable count and any wait reason before comparing a few native entries. Use the same character again to check that saved counts remain visible during refresh. Automated tests simulate replies. Only the game can confirm the actual numbers.

## 0.3.0.0 · Automatic counter sync

Use **Achievements → Sync options** or the Goals sync panel in Hub to turn automatic and background reading on or off, pause the current character, refresh visible or incomplete entries or request a full resync. Both panels share one queue and one native request slot. Profiles can restore the two sync preferences. Existing profiles keep their previous settings.

The login pass prioritizes visible entries, then pinned and tracked goals, then missing or older readings. Routine checks continue after the first pass. Tracked rows normally refresh after three minutes, visible rows after five minutes and other saved readings after twelve hours. Activity can bring a check forward. Goals batches cache writes for up to 30 seconds and flushes them on character changes. Saved values remain separate from live Leves and Duo readings.

Catalog figures include the whole named log. The unread count is for obtainable unfinished rows without a numerical reading. The result total reflects the current filters. Expand a compound entry to review its type-2 achievement prerequisites individually. A row such as #2834 can have evidence for #2245 and #2833 even if the client never returns a numerical counter for the parent. The top bar reflects unlocks. Unknown thresholds, timeouts or invalid replies cannot create counts, and a full counter alone cannot confirm an unlock. Expand an unfinished item reward for **Find reward vendors**. This opens the optional local Exchange search without authorizing purchases.

The estimate requires consecutive successful readings at a stable rate. It disappears after long waits or retries. New checks wait while the native log is open or the character is occupied. After one timeout, retry happens no sooner than 30 seconds later. After two failed attempts, a visible row gets one final automatic check after at least two minutes. A third failure stops automatic retries for that row until a manual refresh or a new session.

## Levequest achievements · 0.2.4.0

Expand an eligible achievement and select **Review in Leves** to preview it. With a matching version of Sentinel Leves this opens that achievement directly. If the preview is unavailable, Goals can still open the plugin. Review the requirements and stop condition before choosing a route. This shortcut never starts a queue or changes the selected stopping condition.

When Goals receives a valid progress counter from this character, Leves can read the current and required counts through the local `Sentinel.SentinelGoals.LeveProgress.v1` channel. It accepts a numeric achievement ID and returns `current|required` or an empty response. The channel exposes only checked levequest counters from the last five minutes. Loading, pending, stale, conflicted and missing readings remain unknown. Use **Read** on the achievement while idle to request a fresh count. The client’s unlock list remains the source of completion status.

## Getting started

1. Enter `/sgoals` after logging in.
2. Select **New goal**. Choose a progress source and, where applicable, search by localized name or row ID. A collection scan can take a moment. Pick a personal target or use the current catalog size.
3. Set a name, priority, optional target date in YYYY-MM-DD format, activity, pin and notification interval. Select **Create goal**.
4. Select a row to inspect remaining work and daily gains. Use **Edit** to change the target or adjust a manual value. The source stays fixed to keep the history meaningful.
5. The star pins a goal. Pinned goals sort first, then priority and earliest deadline. **Archive** pauses a goal and preserves its history. **Restore** returns it to the dashboard.
6. **Appearance** switches between Modern 3 Obsidian and Modern 2 and adjusts text size. The title controls provide opacity and minimize. Reopen a minimized window with `/sgoals`.

## Sync All Achievements

To refresh the entire list, choose **Achievements → Sync options → Full resync**. The scan continues if you close the Goals window. When idle, Goals requests the completion list if needed. If the completion list fails twice, review **Native request details** and use **Full resync** when the game is ready. The progress bar shows the catalog scan. Reading individual progress counters is a separate, rate-limited operation. You can start the scan from Hub with the local `Sentinel.SentinelGoals.Sync.v1` function too.

The summary counts confirmed unlocks, currently obtainable entries, confirmed remaining entries, measured partial progress, Legacy and unconfirmed entries. It records the last successful scan per character. Scans interrupted by a transition discard partial results and restart. Previously confirmed unlocks are retained. The summary shows how many came from saved evidence when a fresh scan returned fewer.

The browser defaults to **Incomplete** and **Currently obtainable**. Choose **All achievements** plus **All eras** to include every named game row. **Legacy** uses the original category IDs, including rows 16, 17, 18 and 120. **Removed** covers known retired objectives, including old exploratory missions and discontinued team competitions. **Seasonal / limited** includes event and ranking categories. **Earned legacy / removed** shows confirmed history. These filters use game category IDs and a maintained list of exceptions. The game does not supply an exhaustive live availability flag or event schedule. Category-less entries appear under **Availability unknown**. A hidden achievement can still be obtainable.

Completion and numerical progress are separate. An unlock always wins over a stale partial count. A full numerical counter alone prompts another check of the completion list. **Unread**, **Unavailable**, **At cap** and **Unconfirmed** describe different situations. Select a row to inspect the last counter check or reason for an unavailable reading. A timeout schedules a delayed retry. Visible rows can receive one additional recovery check. A prolonged pending native request can block further requests until the client frees the slot.

**Recommended** considers measured progress, current job, available jobs, local place name, rewards, tracked pace, approximate session duration, related activity and available Sentinel integrations. These are planning hints. Several rows in a category can have different requirements. **Closest to completion**, **Rewards first** and catalog order are also available.

Expand an achievement or select a tracked goal for **Open Relevant Plugin**. Only reviewed local routes are used. A missing route, including PvP when no supported plugin is registered, displays an availability message. **Set up activity** asks for confirmation before opening the first suggested plugin, tracking the goal and assigning an activity. Review the specific workflow in that plugin before starting. Goals sends no game commands and never starts automation.

**Share counter** is off by default on each tracked achievement. Enabling it permits the local `Sentinel.SentinelGoals.DuoProgress.v1` function to return a verified current and target pair for that row. Recipients require separate consent in Duo. Archived, unverified and stale partial counts are excluded. Removing a goal turns off its counter permission. Aggregate sharing has its own switch.

## Achievement watchlist

1. Open **Achievements** or use `/sgoals achievements`. Search by localized name, requirement, reward or row ID. Filter by completion, tracking state, category, job and reward. Job filtering uses the game’s class and job categories. A row without that metadata can still be found by name. Selecting the name expands the full requirement.
2. Choose **Add goal**. The star pins a goal. Select a goal to see the achievement, reward, current and required totals, percent, remaining count and measured gains. **Edit** changes its priority, deadline and notification settings. **Move up** and **Move down** set a custom order within the pinned and unpinned sections. **Priority sort** restores automatic order. **Remove** keeps history in Archive. Adding the achievement again restores that goal.
3. **History** shows observed changes and running totals by UTC date. Days without a counter reading are marked **No reading**. The completion list includes archived tracked achievements. Dates reflect when an unlock was first confirmed locally. Previously earned achievements can predate that observation. Changes between sessions are attributed to the day the game next reports them.
4. Use **Read** to prioritize one achievement. Native requests pause while busy or while the game’s Achievements window is visible. The queue resumes automatically when the blocking condition clears. **Refresh visible** and **Read** are optional retries. **Full resync** schedules a full scan. The plugin cannot request every numerical value at once.

### Optional Blue Mage filter

In **Achievements**, open **All jobs** and select **Blue Mage · Azure**. This view includes Masked Carnivale feats and other Blue Mage achievements that may lack a job flag in the game catalog. Combine it with **Incomplete**, a category or a reward filter, then use **Add goal** to pin an entry. Choose **All jobs** to return to the full catalog.

While the filter is visible, Goals reads achievement IDs from the local `Sentinel.SentinelAzure.Progress.v1` channel. It accepts only the signed-in character's snapshot, up to ten seconds old. A missing, stale or mismatched response clears the filtered results. Goals gets names, requirements, counters and completion status from the game. Goals keeps tracking pinned entries if Azure is disabled.

### What the client can verify

- The game supplies completion flags separately from numerical counters. Only a loaded list can confirm an incomplete entry. Loading the list can take several seconds. Opening the game’s Achievements window may be necessary.
- The plugin listens for the active achievement response and checks the client’s shared progress slot as a fallback. Only a fresh reply for the matching row with valid counts passes validation. **In progress** is limited to measured counters, including saved tracked readings.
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
- In **Sentinel Hub**, use dashboard customization to show and order the Goals widget or add Quick Launch. The summary includes sync status and up to two pinned source labels with counts and daily gains. Personal labels stay in Goals.
- For **Sentinel HUD**, enable **Tracking → Share pins with Sentinel HUD** for this character, then enable pinned goals on HUD's **General** page. The small tracker moves independently of the floating **Pinned goals** window. In **Sentinel HUD → General → Sentinel Goals**, choose **Edit position**, drag anywhere on the small tracker, then lock it. The HUD receives up to ten pins with game row names and measured counts. Select **Include custom labels in HUD** to also send your personal labels locally. Both sharing options belong to the current character. Leave sharing disabled to keep all HUD data private. The original count-only endpoint and Hub summary stay anonymous.

Hub can independently toggle **Pinned goals** through `SentinelGoals.Pins.v1`. Profile and backup captures omit sharing permissions. On mixed-version installations HUD can still use the two-line summary until both plugins are updated.
- **Tracking → Share totals with Duo** is off by default for each character. The local `Sentinel.SentinelGoals.Duo.v1` channel returns counts of active, completed among active, and pinned goals in that order, separated by pipes. It returns an empty string when disabled or logged out. Select which friends may receive totals separately in Duo. Goal names and individual achievement IDs stay out of this channel.
- `Sentinel.SentinelGoals.TrackItem.v1` takes a base item ID and opens a proposed manual acquisition goal. Review it and select **Create goal**. Item links return false when a draft or edit is in progress. Cancel or save the previous edit first.
- **Tracking → Share unfinished progress with local Roster** is optional per character. The local `Sentinel.SentinelGoals.Roster.v1` endpoint returns up to 32 unfinished counters in dashboard order, including source categories, optional game row IDs and measured figures. Custom names and character identities are excluded. Roster can save these readings for offline display. Turn off sharing and wait for Roster to refresh or remove the saved record in Roster.
- Summary channels are `Sentinel.SentinelGoals.Summary.v1` and the opt-in `Sentinel.SentinelGoals.Hud.v1`. Goals consumes local SentinelCore signals, the three hunt/leve workflow busy functions and `Sentinel.SentinelScheduler.Window.v1`. It emits only numeric duty-completion and milestone signals. The integrations are optional.
- Configuration stays on this machine. A SHA-256 digest of character content ID selects the journal. No character name, raw ID, chat or authentication information is needed. User-entered labels remain in the local configuration. There is no external telemetry.
- Selected game logs are checked in bounded batches on the framework thread about every 30 seconds. The achievement catalog builds in small batches after login. Numerical requests are spaced at least 3.5 seconds apart and tracked measurements normally refresh about every three minutes or following a duty. Optional workflow checks run at most once per second while the dashboard is visible. Changes to game readings and local credits are saved in batches, including a flush on unload and character change.

## Verification

Automated checks cover interrupted scans, offline positive evidence, separation of counters and unlocks, character isolation, request throttling, historical categories, routing and sharing consent. Actual native list loading, event classifications, character transitions, optional plugin entry points and measurements still require live checks. Compare the confirmed count to the in-game list, enter a duty during a scan, follow the resume behavior and verify that a previously earned row keeps its unlock without a readable counter.

With .NET 10, Python 3.12 and Dalamud API 15 development libraries installed, run the same local checks as CI. The test project builds the plugin.

```powershell
python .github/package.py prepare
dotnet restore tests/Tests.csproj --locked-mode
dotnet build tests/Tests.csproj -c Release --no-restore
dotnet run --project tests/Tests.csproj -c Release --no-build
python .github/package.py check
```

For live validation, compare the fishing and unlock totals against your character log, verify a single personal hunt credit and a duty clear, and check a manual correction at a milestone. Confirm that Scheduler reservations suppress suggestions, sharing can be disabled and switching characters clears all displayed progress. Check the overlay's saved position at several UI scales and ensure HUD clicks pass through when locked.

For an achievement check, compare a partly completed native counter with the first reading in Goals. Confirm no initial gain. Complete a qualifying duty and verify the change once after leaving the duty and settling loot. Reopen the plugin and check the same total, history, order and archived goals. Try an achievement without a numerical counter, inspect before and after a character switch, and verify Duo totals remain disabled for the second character.

For the optional Azure check, filter by **Blue Mage · Azure**, add one entry and verify its game reading. Disable Azure while the filter is open. The list should clear and the pinned goal should remain. Re-enable Azure and switch characters. Confirm the browser resets and only the new character's goals appear.

## Roadmaps · 0.2.2.0

Open **Roadmaps** and search for a title or ID. Numbered titles sharing a category and job are grouped by threshold and then catalog ID. These are suggested families. Only the displayed game requirements establish prerequisites. Review each reward, track the milestone and set daily and weekly limits if applicable. Set one item ID and quantity on a tracked achievement to reserve it in Inventory. Clearing the reservation, archiving or completing the goal releases it.

Forecasts compare measured gains over up to 28 days with a double-pace scenario. User-entered daily and weekly throughput limits constrain both projections. Entries without measurements retain an unknown date. Related activities can advance several goals, subject to the specific requirements. Calendar cells count native achievement events since this release, omitting historical scans. Expansion area figures use unambiguous place names in localized requirements and omit unmatched rows. Global rarity is unavailable without reliable population statistics.

Hub receives ranked current opportunities with game titles and rewards. A separate unchecked per-achievement option offers up to twelve selected IDs to Duo. Duo also needs permission for each friend. Neither custom labels nor counter history use that endpoint.

## Hub opportunities · 0.2.2.2

The existing offer feed still returns up to 64 recommended achievements. Hub can also read `Sentinel.SentinelGoals.Opportunities.v1` with a category and zero-based page number. It returns up to 64 matching activity offers per page, or an empty array for no results. Achievement covers current incomplete entries where job requirements permit or remain unconfirmed. PvP, Leve, Hunt, Map, Azure, Craft, Gather and Fishing filter by activity. The Leve filter also includes levequest achievements under crafting, gathering and Grand Company categories. Mount requires a mount reward. Collection includes collectible rewards and sightseeing. Only game titles and reward descriptions are used. Readings and character changes invalidate the local ranking cache. Hub can open a known catalog ID with `Sentinel.SentinelGoals.Achievement.v1` without changing goals or starting an activity.

## 0.3.1.1 · Appearance

Achievement sync controls use Hub’s active appearance when opened there. Background progress and sync preferences are unchanged.
