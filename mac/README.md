# DeckMate Mini (Mac)

A drastically simpler DeckMate: no database, no scanner. The playout is one HTML file (`DeckMate-Mini.html`). Run it either as a Mac app or straight in Safari/Chrome. Audio plays out of the Mac's normal sound output (the 3.5mm headphone jack).

## Running it in a browser

1. Copy `DeckMate-Mini.html` onto the Mac (anywhere, e.g. the Desktop or Documents).
2. Double-click it. It opens in your default browser.
3. Click **Choose folder…** and pick the folder of audio. Subfolders are included. You can also drag a folder from Finder onto the library list.

Set the Mac's output to the headphone jack in System Settings → Sound → Output. All decks play through that output.

## The Mac app (recommended for on-air use)

`app/` wraps the same page in a native Mac app, **DeckMate Mini.app**, that runs on Apple silicon (including the MacBook Neo) and Intel. Compared with the browser version, it:
- runs in its own window with a Dock icon and no tabs to close by accident.
- remembers the folder and reopens it at launch. Use **File → Choose Folder… (⌘O)** to change it.
- asks with a native sheet before closing or quitting while a deck is playing or paused. The audio keeps playing while you decide.
- stops the Mac idle-sleeping while a deck is playing. Closing the lid still sleeps it.

### Getting the app

GitHub builds it automatically whenever anything under `mac/` changes on the `Mac` branch.
1. On GitHub, open the repo's **Actions** tab, then the latest **Build DeckMate Mini (Mac app)** run.
2. Under **Artifacts**, download **DeckMate-Mini-app** and unzip it. It contains `DeckMate-Mini.zip`; unzip that too.
3. Drag **DeckMate Mini.app** into **Applications**.

### First launch

The app isn't signed with a paid Apple Developer ID, so macOS blocks it the first time:
1. Double-click the app. When macOS says it can't verify it, click **Done**.
2. Open **System Settings → Privacy & Security**, scroll down and click **Open Anyway** next to DeckMate Mini. Confirm.

After that it opens normally. If your folder is in Music, Documents, Desktop or Downloads, macOS asks once whether DeckMate Mini can access it. Click **Allow**.

### Building it yourself (optional)

On a Mac with the Command Line Tools (`xcode-select --install`):

```bash
mac/app/build.sh
```

The app ends up in `mac/app/build/`.

## Using it

- **Loading:** double-click a track (or select it and press Return) to load it into the next empty deck. You can also drag a track onto a specific deck, or drag an audio file from Finder straight onto a deck.
- **Search:** type in the search box. It matches title, artist and folder. ↑/↓ moves the selection and Return loads it.
- **▶ Play**, **⏸ Pause**, **■ Stop:** Stop fades out (3s by default) and rewinds. Once a deck is stopped, the Stop button becomes **⏏ Eject**.
- **Follow queue (same as DeckMate):** pressing Pause on a deck that *isn't* playing arms it (amber, "queue #1", "#2", …). When a playing deck reaches the end of its track, the lowest-numbered armed deck starts automatically. A manual Stop never advances the queue.
- **Warnings:**
  - Red flashing border: the last few seconds of a track.
  - Violet flashing border: vocals are about to start. This needs the track to have an `Intro` cue (ID3 TXXX "Intro", in milliseconds).
  - Faded red border and dot: the track has already played to the end.
- **Filename markers:** `(A)` marks a track as Australian and `(E)`/`(Explicit)` as explicit. These show as flags in the library. `Artist - Title.mp3` is used when a file has no tags.
- **Settings:**
  - Number of decks: 4, 6, 8 or 10.
  - Stop fade length.
  - Near-end warning time.
  - Optional click-to-scrub on the progress bar.
  - Optional "ignore trailing silence" in the countdown.

  Settings are saved in the browser.

Supported formats: MP3, M4A/AAC, WAV, AIFF, FLAC (and OGG/Opus in browsers that decode them).

## Things to know

- Browsers can't remember a folder between launches, so choose the folder again each time you open the page.
- Each loaded deck holds its track decoded in memory, roughly 100 MB per 5-minute track. Ten full decks is fine on a modern Mac. Eject what you're not using.
- Closing or reloading the tab while a deck is playing or paused asks for confirmation first.
  - The browser pauses all audio while that warning is on screen. This can't be changed from the page, but audio carries on as soon as you choose to stay.
  - To avoid closing it by accident, **pin the tab**: right-click the tab and choose **Pin Tab**. In Safari, ⌘W doesn't close a pinned tab.
- Leave the browser tab open (it can be in the background), and keep the Mac from sleeping while on air.
