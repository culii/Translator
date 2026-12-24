# Translator

Translator automatically detects speech from one Windows application and displays English subtitles. **Only two language pairs are supported.**

| Spoken language | English subtitles |
| --- | --- |
| Mandarin → English | Live translation with optional background revisions |
| English → English | Direct transcription |

No language switch is needed. Detection runs on short audio windows. Very short phrases, overlapping speech and mid-sentence language changes can cause mistakes. Other languages are unsupported. The overlay stays above other windows and colours up to four speakers.

**[Download Translator for Windows x64](https://github.com/culii/Translator/releases/latest/download/Translator-win-x64.msi)** · [Release notes and SHA-256 checksum](https://github.com/culii/Translator/releases/latest)

## What's new in v1.4.2

- **Setup recovery.** A checksum comparison used to reject a valid `context.gguf` file when the hexadecimal letters differed in case. Setup now checks an existing partial file before downloading again. Every model still needs to match its full SHA-256 checksum.
- **Speaker colours.** The app matches each draft to voice checks from the same audio window and waits for evidence before switching colours. Learning happens after a turn is screened for device prompts, so a new voice may stay white until the end of a phrase.
- **Navigation and device audio.** Detected English GPS directions and device announcements are suppressed. Detected Mandarin prompts can appear as background captions during gaps in conversation. They do not receive speaker colours.

**Stuck at model setup in an older version?** Close the setup window, run the [v1.4.2 installer](https://github.com/culii/Translator/releases/download/v1.4.2/Translator-win-x64.msi) over your existing copy, open Translator from Start and click **Download**. No manual deletion or uninstall is required. Leave `context.gguf.part` in place. A complete, valid file will be reused and an incomplete or damaged file will be downloaded again. Remaining missing models still need internet access.

## Install

1. On Windows 11 x64, download and run **Translator-win-x64.msi**. The installer includes the app, .NET and the local inference engine. The installer is unsigned, so Windows may show an unknown publisher warning. Use the official release and compare the published SHA-256 checksum if needed.
2. Open **Translator** from Start. Click **Download** to fetch about **7.2 GB** of AI models from GitHub and Hugging Face. Allow at least 10 GB free for the installation. A Vulkan-capable GPU with room for multiple models is recommended. Processing speed depends on the hardware.
3. Keep the app open while it checks each file. If a download fails, choose **Retry**. Completed models are reused. An interrupted file starts over.

## Select an application

1. Open your browser or player, such as Firefox, Chrome, Edge, VLC or mpv. Play Mandarin or English audio.
2. Click **Select source** or press Ctrl+O. Search by app name, window title or process ID. Double-click a row or choose **Select source**. The overlay hides while this opaque picker is open.
3. Speak or play either language. The detector switches automatically. English captions skip the Mandarin context pass.
4. Hover over the overlay and click **Select new source** to switch. **… → Stop capture** disconnects. On launch Translator reconnects if exactly one running app matches your last selection. If it is closed or ambiguous, select the app manually. Changing the foreground window does not change capture.

The list shows visible applications and processes with playback sessions. **Playing** means Windows reports an active, unmuted session. It can also appear during silence. **Muted** reflects an active session muted in the Windows mixer. **Idle** apps can be selected before playback. If an app is missing, start playback, then click **Refresh**. Some apps use a separate audio process. Try the entry marked Playing.

**Browser audio includes all audible tabs and windows in the selected process tree.** Mute unwanted tabs in the browser. A browser extension, sharing link or microphone is not required. If you used the old Firefox helper, you can remove it or restart Firefox.

Translator uses Windows WASAPI process loopback. It captures the selected process and its child processes. Independent apps are excluded. Windows master volume is separate from app audio, so use **Stop capture** to guarantee disconnection. Protected streams, exclusive audio output and apps with restricted permissions may not work. If a player is silent, try its standard shared Windows audio output.

## Read the captions

The transparent toolbar hides during playback. Hover to bring it back. Drag the subtitle area to move the overlay or drag its lower-right grip to resize. Right-click, press F10 or use **…** to open Options. **Backdrop** defaults to 36% opacity and only affects the background. The outlined text stays bright. Subtitle size and backdrop are saved.

**Show diagnostics** is off by default. Turn it on for a compact status strip while the pointer is away. It reports the backend and latest translation, voice analysis and context timings in milliseconds. Voice and context jobs run separately, so adding these numbers does not give the delay from speech to screen.

| Control or indicator | What it does |
| --- | --- |
| A · cyan / B · gold / C · mint / D · lavender | Voices are assigned in the order they are confirmed. Coloured letters indicate learned voices. The current subtitle includes its speaker letter. |
| White subtitle | The voice is new or uncertain. Playback and captions continue while the app checks the match. |
| Reset voices | Clears all four profiles and the current captions. Use this when the conversation changes. Switching applications, stopping or closing the app also resets voices. Pause keeps the profiles. |
| Context revisions | Toggles background revisions. The first translation appears without waiting for the context model. Both passes share hardware, so heavy GPU use can affect latency. |
| ✓ | The context model returned a subtitle. It may still contain mistakes. |
| Pause | Stops adding samples to the caption buffer. Use the play button or Space to resume. |

### How voice matching works

A streaming noise reducer and speech detector run before captioning. A separate worker compares recent speech against up to four profiles, checks both halves of the sample and looks for agreement with a longer sample. It keeps only the latest pending job and a short in-memory history of completed checks. Captions can appear before a voice is known. Learning a colour takes at least two consistent samples separated in time. Strong matches slowly update the profile while retaining its original reference.

**Live singing** is detected automatically during gaps in conversation. A ♪ before a line marks a lyric caption. Mandarin vocals are translated into English and English vocals are transcribed. The app uses the original audio mix when it detects vocals, including group singing that the speech filter may suppress. There is no separate song mode. Singing can still be missed, especially with overlapping voices or loud backing tracks.

**Background in gaps** is on by default. Translator uses speech level, known voices and an audio classifier to prioritise dialogue. During pauses, quieter speech may appear as a smaller background caption. Music, singing or chatter labels require repeated classifier agreement. Detected background samples are excluded from learning. You can switch this off to hide background captions. These are estimates from one audio mix. Loud lyrics and nearby voices can still be mistaken for conversation.

The app looks for navigation wording, synthetic speech and repeated device voices. It can miss a prompt, mistake a human giving directions for a device or briefly display part of a prompt before the rest is recognised. The **Background in gaps** setting controls Mandarin prompt captions.

Returning speakers can keep their colours across pauses. The app never adds a fifth slot or evicts a confirmed voice to make room. An unfamiliar voice may stay white. Similar voices, music, laughter, rapid interruptions and simultaneous speech can still cause incorrect matches. Translator cannot separate overlapping voices or identify people by name.

### Translation and language

The app wakes the caption worker on incoming audio and paints new lines immediately. It starts with short drafts and can reuse an agreed language for one intermediate update. It detects again on new turns and final passes. Processing starts during a brief pause while the audio is still available if speech resumes.

For Mandarin, the context model checks the English draft against a Mandarin transcript and up to four previous turns. When recognition is uncertain, the background worker can compare the filtered Mandarin transcript with a second reading of the original audio with quieter syllables lifted. This extra check is skipped when the worker is busy. The context model considers sound-alike words and regional pronunciations. Heavy accents, slurring and incomplete words can still cause errors. Rapid speaker changes can skip revisions to keep up. A late result can update its own visible line but cannot replace a newer one. Translator does not censor profanity. The model is asked to preserve the speaker's tone, including explicit language. If a revision adds masking or drops detected profanity, the draft stays visible. Either model can still mishear, omit or soften a phrase.

## Privacy and storage

Audio capture starts on selection or automatic reconnection. A local SHA-256 fingerprint of the last executable path and preferences are stored in the current user’s Windows registry under `Software\Translator`. The app does not record the whole desktop. The translation models run locally. The context engine listens on a loopback address with a per-session key. Translator keeps recent audio, voice features and dialogue in memory. It does not save audio, transcripts or voice profiles.

Listening longer does not create a growing voice database. Four speaker profiles, up to four unconfirmed examples, 32 recent checks and up to three device references are kept in RAM. The input buffer holds at most ten seconds and the background work queues are bounded. Model downloads, partial downloads, updates and system caches can use disk space independently of conversation length.

The installer places the program in `%LOCALAPPDATA%\Programs\Translator`. Verified AI models stay in `%LOCALAPPDATA%\Translator\Models` so updates can reuse them. To uninstall, close the app and remove **Translator** in Windows Settings → Apps → Installed apps. To reclaim the model space too, remove that Models folder after uninstalling.

## Updates

### Update from v1.4.0 or v1.4.1 to v1.4.2

1. Hover over the overlay and choose **… → Check for updates**. If the startup check has already found the release, choose **Install v1.4.2**.
2. Confirm the download and finish Windows Installer. Translator closes during the update.
3. Reopen **Translator** from Start. Check the version at the bottom of **…**. A second update check should report that you have the latest release.

The installer upgrades an existing Start menu installation in place. If you run `dist\Translator.exe` from a development folder, the installer creates or updates a separate Start menu copy. That copy uses its own model cache and may ask for the models on first launch.

### Older versions and update settings

Coming from v1.3 or earlier? Close Translator and run the [latest MSI](https://github.com/culii/Translator/releases/latest/download/Translator-win-x64.msi) once. v1.4 adds about 16 MB of audio models. Click **Download** when prompted. Existing verified models are reused.

From v1.4, Translator contacts GitHub for the latest stable release on startup. Turn off **… → Check at startup** to disable this request. A cyan dot on the menu signals an available update. Choose **Check for updates** or **Install v…** and confirm. Translator downloads the official MSI, checks its size and SHA-256 against the GitHub release, launches Windows Installer and closes. Finish the installation and reopen Translator from Start. No recompilation is needed. The installer is unsigned. The digest checks the download against GitHub metadata and does not authenticate a publisher independently.

## Build from source

For development, install PowerShell 7, the .NET 8 SDK and Visual Studio Build Tools with Desktop development with C++ and a recent Windows 11 SDK. In a Windows checkout run

```powershell
./setup.ps1
./dist/Translator.exe
```

The source build downloads models into dist. The small Silero speech detector is bundled with the installer. Packaging clears its own temporary staging folder on exit, including failed builds. Existing models and other project files are left alone. The packaged build uses a separate per-user cache. The model manifest lists direct URLs and SHA-256 hashes.

## Publish a release

Maintainers can push tested changes to main, then select **Actions → Windows installer → Run workflow** on main. Enter a new three-part version such as `1.4.3` without a leading v. Alternatively, push a new tag such as `v1.4.3`. Use one method per version. A regular push to main does not publish an installer.

GitHub Actions compiles the Windows audio component, checks speaker assignment, reset and subtitle wording, builds a self-contained x64 MSI, checks installation and removal on a clean runner, and publishes the installer and its SHA-256 checksum. No local compilation is required. To package locally, install the Visual Studio C++ build tools with the x64 CRT redistributable files, then run `./packaging/build.ps1 -Version 1.4.3` in PowerShell 7. The output is in release. The smoke test installs and uninstalls the app and is intended only for a clean test account.

## Components

- [Whisper.net](https://github.com/sandrohanea/whisper.net) and [Whisper models](https://huggingface.co/ggerganov/whisper.cpp) for Large-v3 language detection, translation and transcription and Medium Mandarin transcription
- [DPDFNet](https://k2-fsa.github.io/sherpa/onnx/speech-enhancement/dpdfnet.html) for noise reduction and [CED Tiny](https://huggingface.co/k2-fsa/sherpa-onnx-ced-tiny-audio-tagging-2024-04-19) for background classification
- [Silero VAD](https://github.com/snakers4/silero-vad) for background speech detection
- [sherpa-onnx](https://github.com/k2-fsa/sherpa-onnx) and [3D-Speaker](https://github.com/modelscope/3D-Speaker) for voice matching
- [llama.cpp](https://github.com/ggml-org/llama.cpp) and [Qwen3-4B-Instruct-2507](https://huggingface.co/unsloth/Qwen3-4B-Instruct-2507-GGUF) for contextual revisions

See [third-party notices](packaging/notices) and the respective projects for their terms.
