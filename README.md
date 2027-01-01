# Translator

Live English subtitles for audio from a Windows app you choose. Translator automatically switches between **Mandarin → English** translation and **English → English** transcription. These are the only supported language pairs.

**[Download for Windows 11 x64](https://github.com/culii/Translator/releases/latest/download/Translator-win-x64.msi)** · [Release notes and checksums](https://github.com/culii/Translator/releases)

![Translator overlay showing the toolbar and two speakers with blue and gold subtitles](docs/screenshots/overlay.png)

## Get started

1. Run **Translator-win-x64.msi**. The installer is unsigned, so Windows may show an unknown publisher warning.
2. Translator opens automatically. In **Model setup**, click **Download**. The models need about 7.2 GB. Allow 10 GB of free space. A Vulkan-capable GPU is recommended.
3. Play your stream or video, click **Select source** and choose the browser or player. **Mute any unwanted browser tabs** because the app captures all audible tabs in that browser.

Translator remembers your selection and reconnects on startup if it finds one matching app. Audio processing stays on your PC. Translator saves no recordings, transcripts or speaker profiles.

![Audio source picker with Firefox playing and Chrome, mpv and VLC idle](docs/screenshots/source-picker.png)

## Using the overlay

Hover to show controls. Drag to move the overlay or use the bottom-right corner to resize it. Open **…** for subtitle size, backdrop opacity and diagnostics.

- **Space** pauses or resumes. **Ctrl+O** changes the source.
- **… → Input language** defaults to **Auto**. Choose **Mandarin → English** or **English → English** for a single language. You can switch during playback. Translator remembers your choice.
- **A–D** identify up to four speakers by colour. White means the voice is uncertain. Choose **Reset voices** when the conversation changes.
- **✓** marks a revised translation. **♪** marks lyrics. During pauses, **Background** marks distant speech. Turn off **… → Background in gaps** to hide it and lyrics.

## Updates

Choose **… → Check for updates** and follow the installer prompts. Translator reopens automatically. If needed, open it from Start.

**Stuck at model setup?** Close Translator and run the [latest installer](https://github.com/culii/Translator/releases/latest/download/Translator-win-x64.msi) over your existing copy. When setup opens, click **Download**. Leave existing files in place. Setup verifies and reuses complete downloads.

[Build from source](BUILDING.md) · [Third-party notices](packaging/notices)
