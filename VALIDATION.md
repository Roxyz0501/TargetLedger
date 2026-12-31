# Target Ledger 1.0.5.0

All three shared sources match the canonical files byte for byte. Locked Release rebuild with warnings as errors passed. The five-file ZIP retains the existing dependencies.

Native ImGui passed 4,480 checks. For each of seven languages the fixture opened tab 4 directly after Settings, verified the localized help and three columns, clicked the copy button and captured exactly `/targetledger` in a private callback. The window stayed open and history revision stayed unchanged. No subcommands or plugin dependencies are registered. Unchanged history measured 78.56 microseconds and 24 managed bytes per frame. One million idle and paused update/draw pairs each produced zero managed allocation and no object reads in the simulated launcher.

Events (3,646), payload (2,977), delivery (193), viewport (64) and screenshots (1,045) passed. The image attachment check needed an isolated rerun. Storage passed all 317 checks with the same Release assembly and ephemeral fixture data in the Windows temporary directory (570 ms first write, 100,000 unchanged requests with zero managed allocation). On the project volume the three-second first-write deadline was unreliable (3,730 ms in a diagnostic run) and two concurrent writers encountered SQLITE_BUSY. Slow volumes remain a limitation. Storage code and test thresholds are unchanged. No live game or external Discord test.

---

# Target Ledger 1.0.4.0

2026-12-13 · Windows x64 · .NET SDK 10 · Dalamud API 15

The locked Release rebuild passed with zero warnings and errors. Both shared tab sources match their templates byte for byte. The five-entry ZIP introduces no runtime dependency. All 12,611 checks passed.

| Suite | Checks | Coverage |
| --- | ---: | --- |
| Events | 3,646 | Live duty and territory precedence, content categories, exceptions, flags and interruption reasons |
| UI | 4,369 | Native checkbox, tooltip, status banner, opting out in a duty, seven languages and font coverage |
| Storage | 317 | Old settings default off, independent switches, restore, deferred writes and round trips |
| Delivery | 193 | Queued and active notification cancellation, no replay, rate limits, manual tests and failure state |
| Payload | 2,977 | Message bounds, localized end reasons and attachment metadata |
| Screenshots | 1,045 | Linked files, previews, cancellation, readback and mock delivery |
| Viewport | 64 | Frame selection, resizing, cancellation and resource ownership |

The [zone initialization event](https://dalamud.dev/api/Dalamud.Plugin.Services/Interfaces/IClientState/) provides the destination. On mid-duty reload or opt-in, the plugin reads the [current duty](https://dalamud.dev/api/Dalamud.Plugin.Services/Interfaces/IDutyState/) before accepting new observations. No combat flag or per-frame duty lookup is needed. The offline sweep of 1,134 in-use territory rows classified 804 as combat areas and left 330 unaffected. Cases include PvP arenas without a finder row, deep dungeon floors, solo battles, the Wolves' Den lobby, Mahjong and Ocean Fishing. The totals describe the installed data. Future content categories may require updates.

The Release DLL ran in an isolated launcher fixture through entry, mid-duty opt-out and opt-in, area transitions, new post-exit targets and in-duty login. Existing observations closed once without an automatic notification. The budget for unchanged paused frames was zero object reads, sheet lookups and managed allocation. With the window closed, 1,000,000 paused update/draw pairs met that budget in 15.8173 ms. Idle unpaused pairs took 22.4139 ms. The setting persisted in one 80-byte logical configuration write in the opt-in fixture. Entering or leaving a duty leaves saved preferences untouched. The paused mock sender made no automatic HTTP requests or image reads. Actual game transitions, graphics-device capture and delivery to a real Discord channel remain unverified.

---

# Target Ledger 1.0.3.0

2026-12-12 · Windows x64 · .NET SDK 10.0.401 · Dalamud API 15

Locked restore and clean Release rebuild passed with zero warnings or errors. StandardPluginInfo and StandardPluginTabs match the workspace templates byte for byte. The distribution has the same five entries and no additional runtime dependencies. The package contains no settings, captures, history or test fixtures.

| Suite | Checks | Scenarios |
| --- | ---: | --- |
| Events | 3,532 | Incoming edges, repeated assignments, both local chat notices, end reasons, elapsed time across midnight and over 24 hours, clickable end coordinates, 1,063 installed territories |
| UI | 4,138 | Seven languages and fonts, switching, active and history previews, missing images, resizing, shared frame with separate names, close and disposal |
| Storage | 307 | Old records and settings, opt-in persistence, recovery defaults, same-day and overnight associations, batching |
| Payload | 2,697 | Distinct localized start and end messages, length limits, duration, privacy |
| Delivery | 167 | Mock HTTP, ordering, multipart mapping and deduplication, toggle and URL changes, missing files, size limits, 413 fallback, 429 waits, shutdown |
| Screenshots | 1,045 | One-shot pipeline, pending and cancelled jobs, three-failure pause, private paths, digest verification, lazy preview, restart, SQLite and mock Discord together |
| Viewport | 64 | SDK proxies, main viewport flags, 6 frame sizes, no upscaling, no overwrites, timeouts, disposal and late completion |

Use `dotnet run -c Release --project tests/Screenshots -- --wic` and the same command for `tests/Viewport` on an API 15 development machine. The Windows-only diagnostic invokes the installed WIC stage with synthetic 111 × 69 pixels in eight formats, including padded row strides. All 16 encodes had valid JPEG markers, correct dimensions and larger output at quality 0.92 than at 0.20. Production uses public [one-shot viewport capture](https://dalamud.dev/api/Dalamud.Interface.Textures/Structs/ImGuiViewportTextureArgs/) before ImGui rendering, with a one-second first-frame deadline and two concurrent jobs at most. No desktop capture or standard game screenshot command is used.

The end-to-end fixture produced one 8,653-byte JPEG for two players in a single observation frame. Both entries retained the link across a midnight boundary. One start POST included a single image, then one end POST included 00:00:12.345 without an image. Their combined mock request bodies were 10,265 bytes. One SQLite transaction persisted both rows. Previewing history issued zero extra requests. A separate five-session batch read three distinct requested files once each, including one missing file. Two attachments were present in the 1,957-byte synthetic start request and none in the 1,884-byte end request. The image budget is 8 MiB per file, 24 MiB per message and five seconds to wait for images. See [Discord attachment fields](https://docs.discord.com/developers/reference#uploading-files). The sample request is text-only. No real webhook was contacted.

The idle budget is zero object reads, managed allocations and files for an unchanged closed window. A local fixture loading the Release DLL measured 25.2183 ms for 1,000,000 idle update/draw pairs, 0 B allocated, 0 object reads and 0 files. Native ImGui with cached mixed rows averaged 76.96 µs and 24 managed bytes per frame. A warmed preview loop performed 100,000 checks with no new decode, file access or allocation. The storage fixture measured 126,976 logical bytes for 157 synthetic sessions across 3 days in 4 batches. A screenshot link adds 54 bytes to a serialized history row. Unlinked rows add zero bytes. These figures are logical byte counts and local fixture timings.

The synthetic launcher verified one SDK capture for two simultaneous players, two linked rows and three unlinked rows. Muting and duplicate assignments produced no extra chat output. Start and end links decoded to the expected signed coordinates using local map data. Live game event delivery, actual graphics-device readback, in-game chat and flag clicks, and delivery to a real Discord channel remain unverified.

---

# Target Ledger 1.0.2.0

2026-12-12 · Windows x64 · .NET SDK 10.0.401 · Dalamud API 15

The locked Release rebuild and package checks passed with no warnings or errors. StandardPluginInfo and StandardPluginTabs match the project templates. The opt-in Discord feature remains off by default. Local chat is enabled for new installations and existing settings without the new field. An explicit opt-out persists independently.

| Test suite | Passed | Coverage |
| --- | ---: | --- |
| Events | 3,410 | Deduplicated starts, silent ends, retargeting, old settings, separate chat switch, location links, lifecycle and persistence |
| UI | 3,584 | Seven languages, notice placeholders, native checkbox behavior and existing Discord controls |
| Storage | 286 | Local-only operation, paging, recovery and batching |
| Payload | 1,717 | Discord formatting and privacy |
| Delivery | 103 | Mock HTTP, 12 observations in three requests, 4,707 body bytes, no real Discord traffic |

Native chat checks used the signed integer overload of [SeStringBuilder.AddMapLink](https://dalamud.dev/api/Dalamud.Game.Text.SeStringHandling/Classes/SeStringBuilder/) with separate link terminators. World X/Z are converted to thousandths at capture precision. Original coordinates never need to be reconstructed from the rounded label. Encoded and decoded both links for 1,063 installed territories including 363 with offsets. Tested negative values, zero, missing coordinates, invalid IDs and seven language variants. These checks require no actual game input.

The isolated local launcher fixture for the Release DLL checked that duplicate starts produce one local message, ends produce none, disabling chat leaves the history intact and re-enabling restores notices. A million idle update/draw pairs in this sample took 22.0146 ms with zero managed allocation, object reads or file creation. Cached history averaged 71.68 µs and 24 managed bytes per frame in the synthetic native UI host. In-game target event delivery, chat visibility, clicking to place flags, actual frame times and delivery to a real Discord channel remain unverified.

---

# Target Ledger 1.0.1.0

2026-12-12 · Windows x64 · .NET SDK 10.0.401 · Dalamud API 15

## Optional Discord delivery

The locked Release rebuild succeeded with zero warnings or errors. Package entries and metadata passed verification. Both shared tab sources are unchanged. The runtime uses Windows [current-user DPAPI](https://learn.microsoft.com/en-us/windows/win32/api/dpapi/nf-dpapi-cryptprotectdata) and the .NET HTTP client. No new packages or bundled dependencies. No real webhook, user configuration or live client was used.

| Release test suite | Checks | Result |
| --- | ---: | --- |
| tests/Events with the installed game sheets | 2,295 | Includes 30 configuration checks covering opt-in, legacy read, DPAPI, unchanged saves, three backups, restoration with consent revoked, tamper and clear |
| tests/Storage | 286 | 157 unique entries over three dates, four batches and 126,976 logical bytes. 100,000 repeated requests allocated zero managed bytes and produced no writes |
| tests/UI | 3,508 | Native ImGui interactions, masked input, seven languages, sample, enable, replace, pause, resume, clear and draft disposal. History averaged 71.23 µs and 24 managed bytes per frame in the offline host |
| tests/Payload | 1,717 | All end reasons, offsets, missing positions, Unicode and input sanitization, mention suppression, size bounds. Largest synthetic embed used 962 UTF-16 units |
| tests/Delivery | 103 | Synthetic HTTP handler only. Opt-in boundaries, batching, browsing, inactive routes, queue saturation, disable/cancel, local commit failure, 429, ambiguous responses, redirects, resume and shutdown |

Run each suite with `dotnet run -c Release --project tests/<suite>`. Supply the optional sheet directory to Events as documented below. The additional isolated launcher fixture ran 1,000,000 idle update/draw pairs in 21.2564 ms with 0 managed bytes, 0 object queries and 0 file creations. Measurements are single runs with synthetic workloads. They exclude live game performance, physical SSD writes, internet traffic and Discord rendering.

The delivery budget is zero HTTP requests during startup, activity before a session ends, opt-out, history browsing and unchanged refresh. Only new rows authorized at capture and still authorized after local commit may enqueue. The delivery test observed one explicit sample (125 UTF-8 body bytes), then 12 concurrent endings in one database transaction and three simulated POSTs (5 + 5 + 2 entries, 4,707 body bytes in total). Ten thousand repeated view requests produced no additional POSTs. No network outbox or separate notification writes. HTTP headers, TLS and server replies are excluded from payload measurements.

One worker waits 100 ms to group pending rows, with at most 128 in the queue and five per request. Only the normalized Discord HTTPS host is used, redirects are disabled, and [confirmation is requested](https://docs.discord.com/developers/resources/webhook#execute-webhook). Only a [rate-limit rejection](https://docs.discord.com/developers/topics/rate-limits) triggers automatic replay, at most three attempts per batch with server-directed delays. Waits above 30 seconds pause delivery. A permanent rejection or three consecutive failed batches suspend notifications. Uncertain outcomes are never replayed. Normal shutdown allows two seconds for pending sends before cancellation. The stalled mock finished shutdown in 2,001 ms with zero active requests. Network failures may omit notifications. Local recording remains independent.

---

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
