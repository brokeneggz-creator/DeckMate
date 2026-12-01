# DeckMate — Project Overview (for AI review)

Purpose of this file: give another AI a complete, accurate picture of what DeckMate is, the decisions made and why, and how the code currently works, so it can be checked for correctness/consistency without re-deriving history from chat logs.

Written: 2026-09-30. Active codebase: `C:\Users\Dom\Documents\DeckMateProject` (this is the live fork — an earlier build at `C:\Claude\DeckMate` is superseded and should be ignored). **Not a git repository** — no commit history exists; this file is the source of truth for "why," not `git log`.

## 1. What DeckMate is

A Windows WPF playout ("cart machine") application for a community radio station (2MCE), replacing an aging tool. Operators search a large MP3 library and load/cue/play up to 10 tracks at once from a 10-deck grid, styled after the station's old WaveCart layout. A companion Scanner keeps a SQLite library database current by walking configured folders. A separate MetaTag Updater tool (new in this session) cleans up metadata (mainly Year) using beets + AcoustID, run independently of the main playout app.

v1's bar for done (from the original plan): search the library, drag a track to a deck, play/cue it — reliably, end to end. That core loop is built. Current work is metadata quality tooling on top of it.

## 2. Solution structure

.NET 8, one solution (`DeckMate.sln`), projects under `src/`:

| Project | Role |
|---|---|
| `DeckMate.Core` | Domain models (`Track`, `AppSettings`, etc.), `TrackMetadataParser` (tag + filename-fallback parsing), settings model, `LibraryColumnSettings`. |
| `DeckMate.Data` | SQLite implementation of the library repository (`SqliteMusicLibraryRepository`), schema/migrations. |
| `DeckMate.Audio` | NAudio/WASAPI playback engine — per-deck play/pause/stop/fade-out, device enumeration. |
| `DeckMate.Scanner` | Walks configured folders, reads tags via TagLib#, falls back to filename parsing, upserts into the DB. Can run in `--watch` mode; can register a Windows logon task to auto-start. |
| `DeckMate.Playout` | The WPF playout app: 10-deck grid + library search panel + Settings window. This is the app operators actually run. |
| `DeckMate.MetaTagUpdater` | **New this session.** Standalone WPF tool for bulk metadata cleanup (beets + AcoustID). Launched either directly or via a button in Playout's Settings window. Deliberately separate so it can be run against the library without interfering with on-air playout. |

`tests/DeckMate.Checks` and `tests/DeckMate.MetadataChecks` hold verification harnesses (not a full automated test suite).

### Deployment quirk — read this before assuming "built = deployed"
There is a manually-populated folder, `app-v5`, that the user actually launches from. **`dotnet build` does NOT update it.** Every code change requires: `dotnet build DeckMate.sln`, then manually `Copy-Item` the changed project's output (exe/dll/pdb/deps.json/runtimeconfig.json) into `app-v5`. This has caused "why can't I see my change" confusion multiple times in this session. Any AI continuing this work must remember to redeploy to `app-v5` after every build, not just build.

## 3. Data model (DeckMate.Data / Core)

Track fields tracked in the DB and shown in the UI: `Title, Artist, Duration, Intro, Year, Decade, Genre, Folder, Explicit, Australian` (plus internal `FilePath`, `LastScanned`, etc.). Per user decision, **Album was explicitly excluded** — not part of the target schema.

`LibraryColumnSettings` (in `src/DeckMate.Core/AppSettings.cs`) drives which columns the Library Search grid shows:
- `AllColumns` = `Title, Artist, Duration, Intro, Year, Genre, Folder, Explicit, Australian`.
- `OrderedColumns` (nullable list) is the modern, authoritative source — set via Settings UI or (as happened this session) directly in the settings JSON.
- If `OrderedColumns` is null (older/fresh settings), `GetVisibleColumns()` falls back to legacy `ShowXxx` boolean flags, and **unconditionally appends `Explicit`** so new installs get it by default too (this fallback was edited this session — previously it did not include Explicit).
- Title and Artist are always forced first regardless of stored order.

Boolean columns (`Explicit`, `Australian`) render as `DataGridCheckBoxColumn`, read-only, in `src/DeckMate.Playout/Controls/LibrarySearchPanel.xaml.cs`'s `RebuildColumns()`. This checkbox-column logic already existed before this session's Explicit work — it wasn't newly written, just newly exercised.

### Filename-based flag rules (`TrackMetadataParser.cs`)
Two independent bracket/paren marker conventions, filename-only (no ID3 tag or DB lookup involved), both case-insensitive:
- **Australian**: existing `AustralianMarker` regex (pre-existing, not changed this session).
- **Explicit** (added this session): trailing `(E)`, `(EXPLICIT)`, `(Explict)` [sic — deliberately also matches the common misspelling], or the same in `[...]`, matched via:
  ```
  \s*[\(\[]\s*(?:explicit|explict|e)\s*[\)\]]\s*$
  ```
  applied to the filename *after* stripping any Australian marker, so `Track (A) (E).mp3` is detected as both. `HasExplicitMarker()` exposes this; `TryParseFileName()` strips both markers before doing artist/title splitting so they don't pollute the parsed title.

This is filename-only by design for now — no plan yet to also honor an ID3 "explicit" flag or lyrics-based detection.

## 4. MetaTag Updater — design decisions and why

### Goal
Fix known-bad Year values (and secondarily Title/Artist/Genre) across the library using acoustic fingerprint identification, without requiring manual re-tagging, and without needing internet access from the main Playout stations (only the machine running this tool needs it).

### Why NOT beets' `oldestdate` plugin (removed)
Originally planned to use `beets-oldestdate` to resolve "earliest known release year" for a matched recording. Investigated via the plugin's GitHub README (`kernitus/beets-oldestdate`) after the user reported some years coming out "way too old." Root cause: **both of its modes (`recordings` and `releases`) traverse MusicBrainz's `work` entity**, which links together *all* releases of a work — including unrelated cover versions by different artists — and pulls in the earliest of those, not the earliest release of the *specific recording* that was actually matched. This is fundamentally the wrong tool for "what year was this artist's version released." **Decision: removed `oldestdate` entirely.** `BeetsRunner.cs` now only conditionally loads `chroma` (fingerprinting) and always loads `lastgenre` (genre lookup).

### Why a custom AcoustID pipeline sits after beets, not instead of it
Two lookup mechanisms coexist:
1. **beets** (`BeetsRunner.cs`) — optional, user-toggled "full cleanup" pass for Title/Artist/Genre correction via MusicBrainz autotagging. Runs first if enabled.
2. **Custom AcoustID year-fix pass** (`AcoustidYearFixPass.cs`, `AcoustidClient.cs`) — always runs, and **runs last**, because beets' own autotag step will happily overwrite Year with whatever release date it matched to, so this pass needs final say to avoid beets undoing the fix. This ordering is enforced in `MetaTagUpdaterViewModel.RunAsync()` and documented there in a comment.

The custom pass calls the AcoustID web API (`https://api.acoustid.org/v2/lookup`) directly via `HttpClient`/`System.Text.Json`, not through beets' `chroma` plugin, specifically so it can:
- Prefer an **already-embedded AcoustID** (see below) over recomputing a fingerprint — much faster, and avoids re-fingerprinting a huge library repeatedly.
- Validate the returned MusicBrainz recording against the file's own Title/Artist before trusting its year (`RecordingMatcher.cs` — normalizes both strings, strips punctuation, lowercases, checks substring containment) to reject mismatched candidate recordings.
- Apply sanity bounds: year must be within `[1900, currentYear+1]` (`AcoustidClient.MinPlausibleYear` etc.) to reject obviously-wrong matches.
- Surface AcoustID's actual JSON error message instead of a generic HTTP status, which mattered for diagnosing the API-key bug below.

### AcoustID identity persistence (user-requested mid-session)
User's insight: many files already carry an AcoustID (commonly written by MusicBrainz Picard as a `TXXX:Acoustid Id` ID3v2 frame). The tool should:
1. Check the file's embedded tag for an AcoustID **first**, before doing anything else.
2. If found, use it directly for the API lookup (`LookupByTrackIdAsync`) — no fingerprinting needed.
3. If not found, and fingerprinting is enabled by the operator, compute one via Chromaprint (`fpcalc.exe`) and look it up by fingerprint+duration (`LookupByFingerprintAsync`), **then write the newly-discovered AcoustID back into the file's tag** so future runs skip fingerprinting for that file.

Implemented in `AcoustidYearFixPass.cs` (see `AcoustidTagIO.GetAcoustidId`/`SetAcoustidId`, read/write via TagLib#'s `UserTextInformationFrame`, matching Picard's own tag convention so the two tools are interoperable) and reflected in the Setup/Options UI text ("Existing AcoustID tags are reused without fingerprinting...").

### Checkpointing / re-run safety
A `VerificationTag` marks a file as "checked" once a run completes for it (whether or not a usable match was found), so re-running the tool skips already-processed files by default. A "Recheck checked files" checkbox forces reprocessing. Every save is followed by **reopening the file and diffing the expected vs. actual saved tag values** — if they don't match, it throws rather than silently reporting success. This defensive verify-after-save pattern runs for every tag write in the pipeline (Year, Title, Artist, Genre, AcoustID, verification flag).

### Pause/Resume (user-requested)
Long beets subprocess runs needed a pause control. Implemented via `ProcessSuspender.cs`, a P/Invoke wrapper around `NtSuspendProcess`/`NtResumeProcess` (ntdll.dll) applied to the external beets process handle. `IsPaused` also gates the managed AcoustID loop directly (a `while (isPaused()) await Task.Delay(...)` spin in `AcoustidYearFixPass.RunAsync`), so pause works whether the current stage is the external beets process or the in-process AcoustID pass.

### External dependencies and how they're wired up
- **beets** (Python): `C:\Users\Dom\AppData\Roaming\Python\Python314\Scripts\beet.exe`. Plugins used: `chroma` (needs `pyacoustid` pip package) conditionally, `lastgenre` (needs `pylast` pip package) always. Both pip packages were missing initially (`ModuleNotFoundError`) — fixed via `pip install pyacoustid pylast`. Any environment missing these will show the same plugin-load errors in the beets log.
- **fpcalc.exe** (Chromaprint) — a **separate native binary**, not a pip package, required for computing fingerprints when no embedded AcoustID exists. Downloaded from the official `acoustid/chromaprint` GitHub release (v1.6.1) with explicit user approval (asked via AskUserQuestion before downloading anything, per this environment's permission rules for downloads). Could not install to `C:\Program Files\Chromaprint` (no admin rights — `UnauthorizedAccessException`), so it lives at `%LocalAppData%\Programs\Chromaprint\chromaprint-fpcalc-1.6.1-windows-x86_64\fpcalc.exe`, added to the **user** PATH via `[Environment]::SetEnvironmentVariable(..., "User")`. `BeetsEnvironment.FindFpcalcExe()` resolves it at runtime; the tool's UI shows a live "fpcalc found/not found" status line rather than failing silently.
- **AcoustID application API key** — a real, short application key from acoustid.org/api-key, entered by the operator into the tool's settings and persisted to `%LocalAppData%\DeckMate\MetaTagUpdater\settings.json` (`ToolSettings.cs`). **Known past bug**: a MetaBrainz *personal* token (format `mebs_...`) was mistakenly used here — that's a different credential type from an *application* key and caused AcoustID to return HTTP 400. If a 400 recurs, check this file/setting first, not the code.

### What still writes to the real library DB after a run
`MetaTagUpdaterViewModel.RescanIntoLibraryAsync()` re-reads every touched file's tags after the pipeline finishes and upserts them into the same SQLite DB the Playout app reads (`SqliteMusicLibraryRepository` via `LibraryPaths.ResolveDatabasePath`), so corrected Title/Artist/Year/Decade/Genre show up in Playout without needing a full Scanner rescan.

## 5. Settings integration

`DeckMate.Playout`'s Settings window (`SettingsWindow.xaml` / `SettingsWindowViewModel.cs`) has a "Metadata tools" section with an "Open MetaTag Updater…" button. `FindMetaTagUpdaterExe()` looks for the sibling exe first (production/`app-v5` layout), falling back to the dev build output path — so it works both for the deployed app and for a developer running from `bin/Debug`.

## 6. Current state / what's verified vs. not

Verified working (screenshots taken this session against the real production library, not the `test-host` sandbox):
- Explicit column renders in the Library grid (`Title | Artist | Duration | Intro | Year | Genre | Folder | Explicit`) with a working checkbox, against the live `%LocalAppData%\DeckMate` database (~4,300 tracks).
- MetaTag Updater window opens, shows live beets/fpcalc status lines.
- fpcalc resolves via PATH after installation (confirmed via `Get-Command fpcalc`, not via screenshot — screenshot attempts to verify this specific step failed repeatedly due to `SetForegroundWindow` not stealing focus from a background PowerShell-launched process, and were abandoned in favor of the programmatic check).

Not yet independently confirmed by the user:
- A full end-to-end MetaTag Updater run (with the corrected AcoustID application key + fpcalc installed) producing genuinely correct Year values across a real folder. The 400 error is believed fixed (root cause identified and key type corrected) but no post-fix run has been reported back as successful.

Known non-issues (explicitly decided, not gaps):
- No Album column — deliberately excluded.
- Australian flag is filename-marker-only, same tier as Explicit, no further enrichment planned.
- Project intentionally has no git repository at this time; nothing here should assume commit history exists.

## 7. Things a reviewing AI should specifically sanity-check

1. `AppSettings.cs` `GetVisibleColumns()` fallback path — confirm `Explicit` is still appended and that this doesn't duplicate if `OrderedColumns` already contains it (dedup happens via `.Distinct()` on the final concat — verify that still holds after any future edits).
2. `MetaTagUpdaterViewModel.RunAsync()` ordering — beets (optional) must run *before* the AcoustID pass, never after, or beets will clobber the corrected Year again.
3. `RecordingMatcher.IsLikelyMatch()` — the substring-containment identity check is intentionally loose (to tolerate minor title formatting differences) but should be checked against false positives (e.g. very short titles matching many unrelated recordings).
4. `AcoustidClient` year bounds (1900–currentYear+1) — confirm these are still sane and that `AcoustidYearFixPass` actually rejects out-of-band years rather than just logging.
5. Save-then-reopen verification pattern in `AcoustidYearFixPass.cs` — this is a correctness safety net; if it's ever removed for performance, that's a regression in guarantees, not just a refactor.
6. `app-v5` deployment — before trusting any "it's built now" claim, confirm binaries were actually copied into `app-v5`, not just built in `bin/Debug`.
