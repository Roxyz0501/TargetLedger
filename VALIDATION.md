# Target Ledger 1.0.0.0

2026-12-12 · Windows x64 · .NET SDK 10.0.401 · Dalamud.NET.Sdk 15.0.0 · New standalone plugin

## Offline verification

| Command | Checks | Coverage |
| --- | ---: | --- |
| `dotnet run --project tests/Events -c Release -- <sqpack-directory>` | 2,265 | Hard target edge filtering, callback value copies, same-frame changes, floor and zone transitions, concurrent targets, ID reuse, closure, time changes, persistence, map projection |
| `dotnet run --project tests/Storage -c Release` | 286 | Daily files, delayed and duplicated events, paging, selective cache invalidation, parallel flush, concurrent stores, partial commit, queue limits, retry and recovery |
| `dotnet run --project tests/UI -c Release` | 2,740 | Seven languages, glyphs in four Noto Sans CJK faces, native ImGui tab switching, settings focus, clipping, typed search, cache reuse |
| `./package.ps1` | Passed | Locked restore, Release rebuild with warnings treated as errors, metadata, five permitted entries, hashes against original files |

The first command can run without a game data directory to skip the read-only Lumina checks. All records were synthetic. The installed sheet test used 1,063 territories with valid default maps, including 363 with non-zero offsets. Compared X/Z projection with the numeric MapUtil overload and checked fallback when the current map was missing. No game data is distributed.

## Event and storage budgets

- Target changes use [Character.SetTargetId](https://ffxiv.wildwolf.dev/api/FFXIVClientStructs.FFXIV.Client.Game.Character.Character.html) and the remote hard target field before and after the original call. No visibility sweeps. Once per second only the slots of active observers are checked for disappearance. Positions are copied at boundaries. A callback outside the framework thread omits the local coordinates. Short-lived entity identifiers stay in memory. The hook inbox holds up to 512 changes.
- Synthetic filter goal of zero managed allocations for unrelated changes. Measured 1,000,000 comparisons with 1,000 matching edges in 0.653 ms and 0 managed bytes. This measures the filter alone, excluding native callbacks and capture.
- No session writes until the observation closes. One GUID per interval. SQLite rollback journals and unique keys support idempotent batch replay. The queue holds 2,048 records, commits up to 64 at a time after at most 500 ms of coalescing, and stops after three failed attempts with waits of 125 and 250 ms. Manual retry resumes pending work. The first cold save including delay and system work took 787 ms, 12,288 logical database bytes. Three days with 157 unique sessions and a replay took four batches and 126,976 logical database bytes. Physical writes and temporary journal traffic were not measured.
- No network calls for browsing, capture or storage. First page reads up to 50 records and one lookahead, newest start date then newest insertion. Six result pages cached for two minutes for navigation. The selected snapshot is reused until a relevant change or refresh. No background queries on a closed window. The tests observed zero writes or new page loads during 100,000 unchanged requests, 0 managed bytes, 14.249 ms. A matching save invalidated the view. Unrelated writes within existing days preserved it. Explicit refresh rechecks external changes. One reader coalesces requests. Searches can examine all matching date files for a sparse term.
- The 1440×900 native ImGui fixture used 75 records, 50 on page one, 100 warm-up frames and 600 measured frames. Mean display time was 88.25 µs and 24 managed bytes per frame including the test host. Closing the UI resulted in 0 managed bytes for 5,000 draws. All tabs reused the same page without writes. Single runs, no live FPS inference.
- Settings save on a changed snapshot at 60 seconds and at logout or shutdown. Ten unchanged periods and reverting edits added zero writes. A burst of 100 edits added one write. Seven deliberate saves wrote 240 logical payload bytes. Concurrent flush, three backups, invalid primary and latest backup, bounded failure and shutdown checks passed. No production settings were touched.

## Release checks and limits

The shared StandardPluginInfo and StandardPluginTabs sources match the canonical files byte for byte. No plugin dependencies, so the dependency tab is omitted. Client language and public Dalamud UiLanguage are used on initial resolution. No separate launcher-language API was available. Native Windows SQLite, Dalamud and its font assets are used in place. No bundled third-party runtime or game assets. The original icon and MIT license are packaged with the DLL, dependency metadata and manifest.

Live delivery of remote target changes through the game setter, live coordinate agreement, in-client fonts, logout, normal game shutdown and a forced process kill remain unverified. No guarantee that every remote operation is delivered. Existing targets are not backfilled and in-flight observations are memory-only. A lost observation is not a confirmed target release.
