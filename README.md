# Translator

Live English subtitles for Mandarin audio from a Windows application you choose. Use it with a livestream, a video or a group conversation. The overlay stays above other windows, automatically colours up to four speakers and can revise a line using the preceding conversation.

**[Download Translator for Windows x64](https://github.com/culii/Translator/releases/latest/download/Translator-win-x64.msi)** · [Release notes and SHA-256 checksum](https://github.com/culii/Translator/releases/latest)

## Install

1. On Windows 11 x64, download and run **Translator-win-x64.msi**. The installer includes the app, .NET and the local inference engine. The installer is unsigned, so Windows may show an unknown publisher warning. Use the official release and compare the published SHA-256 checksum if needed.
2. Open **Translator** from Start. Click **Download** to fetch about **7.2 GB** of AI models from GitHub and Hugging Face. Allow at least 10 GB free for the installation. A Vulkan-capable GPU with room for multiple models is recommended. Processing speed depends on the hardware.
3. Keep the app open while it checks each file. If a download fails, choose **Retry**. Completed models are reused. An interrupted file starts over.

## Select an application

1. Open your browser or player, such as Firefox, Chrome, Edge, VLC or mpv. Play the Mandarin audio.
2. In Translator click **Select application**. Search by app name, window title or process ID (PID). Double-click a row or highlight it and click **Select**.
3. Drag the overlay to position the captions. The title bar shows the selected process and PID. Switching windows does not switch the source.
4. To change the source, click **Select application** again. **Stop** disconnects. If the app exits, choose its new instance after it restarts.

The list shows visible applications and processes with playback sessions. **Playing** means Windows reports an active, unmuted session. It can also appear during silence. **Muted** reflects an active session muted in the Windows mixer. **Idle** apps can be selected before playback. If an app is missing, start playback, then click **Refresh**. Some apps use a separate audio process. Try the entry marked Playing.

**Browser audio includes all audible tabs and windows in the selected process tree.** Mute unwanted tabs in the browser. A browser extension, sharing link or microphone is not required. If you used the old Firefox helper, you can remove it or restart Firefox.

Translator uses Windows WASAPI process loopback. It captures the selected process and its child processes. Independent apps are excluded. Windows master volume is separate from app audio, so use **Stop** to guarantee disconnection. Protected streams, exclusive audio output and apps with restricted permissions may not work. If a player is silent, try its standard shared Windows audio output.

## Read the captions

| Control or indicator | What it does |
| --- | --- |
| A · cyan / B · gold / C · mint / D · lavender | Voices are assigned in the order they are confirmed. Grey letters are unused slots, coloured letters are learned voices and a filled letter marks the current caption. |
| White subtitle | The voice is new or uncertain. Playback and captions continue while the app checks the match. |
| Reset voices | Clears all four profiles and the current captions. Use this when the conversation changes. Switching applications, stopping or closing the app also resets voices. Pause keeps the profiles. |
| Context on / off | Toggles background revisions. The first translation appears without waiting for the context model. Both passes share hardware, so heavy GPU use can affect latency. |
| ✓ | The context model returned a subtitle. It may still contain mistakes. |
| Pause | Stops adding samples to the caption buffer. Click **Resume** to continue with the same application or **Stop** to disconnect. |

### How voice matching works

No manual training is required. The first caption uses a short voice sample. A background worker checks for speech, compares the beginning and end of the sample and can correct a visible speaker label. Learning a colour takes at least two consistent samples separated in time. Each colour has a fixed reference and a slowly adapting profile. Only strong matches update it.

Returning speakers can keep their colours across pauses. The app never adds a fifth slot or evicts a confirmed voice to make room. An unfamiliar voice may stay white. Similar voices, music, laughter, rapid interruptions and simultaneous speech can still cause incorrect matches. Translator cannot separate overlapping voices or identify people by name.

### Translation and language

The context model checks the English draft against a Mandarin transcript and up to four previous turns. A late result can update its own visible line but cannot replace a newer one. Translator does not censor profanity. The model is asked to preserve the speaker's tone, including explicit language. If a revision adds masking or drops detected profanity, the draft stays visible. Either model can still mishear, omit or soften a phrase.

## Privacy and storage

Audio capture starts only after you select an application. The app does not record the whole desktop. The translation models run locally. The context engine listens on a loopback address with a per-session key. Translator keeps recent audio, voice features and dialogue in memory. It does not save audio, transcripts or voice profiles.

Listening longer does not create a growing voice database. Four reference profiles, four adaptive profiles and up to four unconfirmed examples are kept in RAM. The input buffer holds at most ten seconds and the background work queues are bounded. Model downloads, partial downloads, updates and system caches can use disk space independently of conversation length.

The installer places the program in `%LOCALAPPDATA%\Programs\Translator`. Verified AI models stay in `%LOCALAPPDATA%\Translator\Models` so updates can reuse them. To uninstall, close the app and remove **Translator** in Windows Settings → Apps → Installed apps. To reclaim the model space too, remove that Models folder after uninstalling.

## Updates

Close Translator, download the [latest MSI](https://github.com/culii/Translator/releases/latest/download/Translator-win-x64.msi) and run it over the existing installation. There is no automatic update check. You only need to download new model files when their checksums change or files are missing or damaged.

## Build from source

For development, install PowerShell 7, the .NET 8 SDK and Visual Studio Build Tools with Desktop development with C++ and a recent Windows 11 SDK. In a Windows checkout run

```powershell
./setup.ps1
./dist/Translator.exe
```

The source build downloads models into dist. The small Silero speech detector is bundled with the installer. Packaging clears its own temporary staging folder on exit, including failed builds. Existing models and other project files are left alone. The packaged build uses a separate per-user cache. The model manifest lists direct URLs and SHA-256 hashes.

## Publish a release

Maintainers can push tested changes to main, then select **Actions → Windows installer → Run workflow** on main. Enter a new three-part version such as `1.3.1` without a leading v. Alternatively, push a new tag such as `v1.3.1`. Use one method per version. A regular push to main does not publish an installer.

GitHub Actions compiles the Windows audio component, checks speaker assignment, reset and subtitle wording, builds a self-contained x64 MSI, checks installation and removal on a clean runner, and publishes the installer and its SHA-256 checksum. No local compilation is required. To package locally, install the Visual Studio C++ build tools with the x64 CRT redistributable files, then run `./packaging/build.ps1 -Version 1.3.1` in PowerShell 7. The output is in release. The smoke test installs and uninstalls the app and is intended only for a clean test account.

## Components

- [Whisper.net](https://github.com/sandrohanea/whisper.net) and [Whisper models](https://huggingface.co/ggerganov/whisper.cpp) for Large-v3 translation and Medium Mandarin transcription
- [Silero VAD](https://github.com/snakers4/silero-vad) for background speech detection
- [sherpa-onnx](https://github.com/k2-fsa/sherpa-onnx) and [3D-Speaker](https://github.com/modelscope/3D-Speaker) for voice matching
- [llama.cpp](https://github.com/ggml-org/llama.cpp) and [Qwen3-4B-Instruct-2507](https://huggingface.co/unsloth/Qwen3-4B-Instruct-2507-GGUF) for contextual revisions

See [third-party notices](packaging/notices) and the respective projects for their terms.
