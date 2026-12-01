# DeckMate test build

Run `Start-DeckMate.cmd` to open the application with the local test database (18 tracks from C:\TestMusic). The launcher keeps this build's data in `test-host`, separate from the original application's settings. Audio uses the Windows default output until assigned in Settings.

Build: `dotnet build DeckMate.sln`

Checks: set DECKMATE_DATA_DIR to this project's test-host directory, then run `dotnet run --project tests/DeckMate.Checks`. These checks briefly play real test audio through the default output.

The application defaults to a 960-physical-pixel-wide window (or half the work area on smaller screens), accounting for display scaling and the taskbar. Ten decks stay above the library; drag the divider to adjust library height. Windows > Split Library remains available. Drag search results or MP3s from Explorer onto idle decks. Pause arms an idle deck to follow; manual Stop never advances the queue. Settings controls output routing, cue, fades, scanning and column visibility.

Changes beyond the original reference:
- Integrated library and ten evenly allocated deck rows, silver controls and dark green displays, native Windows chrome/menu.
- Debounced cancellable background search with one result-list update, valid mm:ss input, and background scanning.
- Playing/paused decks reject replacement. Fade completions cannot stop replacement audio. Playback errors do not advance the queue. Missing assigned devices fail explicitly instead of switching outputs.
- Clear-all stops preview; cue errors appear in deck status; queue numbers close gaps after disarming.
- Saved library settings refresh open panels; scanner startup changes are staged until Save; fade/warning values are validated.

Inherited features include metadata tags, Australian filename markers, intro countdowns, output routing, shared cue, follow queue, opt-in scrubbing, trailing-silence display trim, scanner watch mode and password gate. Network multi-station API, internet metadata lookup and unverified outro tags remain deferred as in the reference.

Validation: debug solution builds with no warnings; real MP3 scan and playback regression checks; WPF rendered layout inspection. Hardware routing across multiple physical devices, long-duration playout, Task Scheduler registration and multi-monitor/high-DPI combinations still need host acceptance testing.

Settings and library now use native light WPF controls. Settings has Audio, Library, Playback and Security tabs with grouped fields and Save/Cancel. The current launcher uses app-v2; earlier running copies must be reopened to pick up the new appearance.

Column configuration: Settings > Columns contains Available and Visible lists, add/remove arrows and Up/Down ordering. Title and Artist are fixed first and second. Intro is shown as mm:ss with blank cells for absent tags. Save applies column changes to both library views; Cancel discards edits. Older checkbox settings migrate on load. Current launcher uses app-v3.

Settings > Decades manages the library dropdown. Defaults: 1950's–2020's, in chronological order. Add a starting year or remove a selected entry; Save applies and persists changes, Cancel discards edits. All decades remains available. Launcher now uses app-v5.

Explicit and Australian are selectable checkbox columns. Filename suffixes accept round/square brackets and any case: a; e/explicit/explcit (also legacy explict). Multiple trailing markers work in either order. Scanner --refresh-filename-flags updates only those database fields without reading or modifying audio. Current launcher uses app-v6.

Metadata tagger v9: AcoustID and MusicBrainz HTTP requests time out after five seconds each. Successful year + unique recording Title/Artist/Genre verification writes ID3v2 TXXX "DeckMate Verified" with version, UTC timestamp and checked-metadata hash. Normal runs skip matching stamps before network or fingerprint work. Changed checked tags invalidate the stamp. Missing genre/year, ambiguous identity and failed requests are not marked verified. Recheck verified files explicitly clears the stamp and validates again. Full Beets cleanup requires recheck mode. Folder watching is not yet enabled. Tests: tests/DeckMate.MetadataChecks, using copies and fake online responses.

Build v10 adds Settings > Library > Rebuild database. Reads the listed folders into a staging database, creates a SQLite backup beside the configured database, and replaces library contents transactionally while retaining IDs for existing paths. Stale/out-of-scope entries are removed. Missing/empty folders or unreadable files prevent replacement. Audio tags and verification stamps are not modified. Tests cover stale removal, stable IDs, readable backup and missing-folder protection.

Build v11 fixes rebuild failures from malformed picture frames. Damaged metadata is skipped and listed with its full path in a report next to the backup; any existing database entry for that file is retained. New damaged files are omitted. IO/access errors still abort safely. A regression fixture reproduces the exact "A picture frame must contain at least 5 bytes" error and verifies continuation and entry preservation.

Build v12: Library scans ignore ID3 picture-frame contents while reading other metadata. Artwork is left untouched; the malformed-picture regression confirms title/genre/year/duration recovery and identical file bytes. Settings > Library > Add folders supports multiple selections. Selecting a parent includes nested folders automatically.

Build v13: Main library Folder filter is a checkbox dropdown. No selection means all folders; selected folders combine with OR and other filters still apply. Clear selections restores all folders. Options refresh when opened, use exact containing paths, and disambiguate duplicate folder names. Filtering regression checks passed.

Build v14: tagger logs full source file paths and reopens files after saving to confirm year, title, performers, genres, AcoustID and verification stamp before reporting success. The reported ABBA file was tested on a workspace copy; both TagLib and independent Mutagen readback confirmed 1976 and a valid verification stamp. Original Z-drive file was not changed during diagnosis.

Build v15: Genre is fill-only; existing nonblank genres are preserved regardless of online values. A successful year lookup is sufficient for the checked marker even with multiple matching recording entries or unavailable Genre. Missing year results remain retryable. Tests cover blank fill, preservation, multi-recording completion and missing-year retry. Reopen the tagger from the updated build before testing.

Build v16: DeckMate Checked is a processing checkpoint, not an accuracy certification. Completed lookups with missing/ambiguous metadata or no match are checkpointed; failed online requests remain retryable. Current year-selection logic is unchanged. Previous valid DeckMate Verified tags are accepted for compatibility. Genre remains fill-only. User will run the actual test folder; no test-folder changes were made in this update.
