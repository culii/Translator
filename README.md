# Translator

Live English subtitles for Mandarin audio from one browser tab on Windows. Use it with a livestream, a video or a two-person conversation. The overlay stays above the browser, colours each speaker and can revise a line using the preceding conversation.

**[Download Translator for Windows x64](https://github.com/culii/Translator/releases/latest/download/Translator-win-x64.msi)** · [Release notes and SHA-256 checksum](https://github.com/culii/Translator/releases/latest)

## Install

1. On Windows 11 x64, download and run **Translator-win-x64.msi**. The installer includes the app, .NET and the local inference engine. The installer is unsigned, so Windows may show an unknown publisher warning. Use the official release and compare the published SHA-256 checksum if needed.
2. Open **Translator** from Start. Click **Download** to fetch about **7.2 GB** of AI models from GitHub and Hugging Face. Allow at least 10 GB free for the installation. A Vulkan-capable GPU with room for multiple models is recommended. Processing speed depends on the hardware.
3. Keep the app open while it checks each file. If a download fails, choose **Retry**. Completed models are reused. An interrupted file starts over.

## Chrome, Edge and other browsers with tab audio

1. Play the audio in a tab in **Chrome or Edge**. You can try other desktop browsers that support sharing a tab with audio.
2. Click **Share tab** in the overlay to open the local sharing page in your default browser. To use a different browser, click **Copy link** and paste it into a new tab in the browser playing the stream. Keep this session link private.
3. Click **Choose tab** on the page. Select the stream under the browser's tabs, turn on **Share tab audio** and confirm. A window, an entire screen or a tab without an audio track will be rejected.
4. Leave the sharing page open and return to the stream. Drag the overlay by its title bar to position it. Switching tabs does not change what is translated. To change sources, click **Stop sharing**, then choose another tab.

If a browser only offers windows or screens, the normal picker will not work. Translator never falls back to desktop or browser-wide audio.

## Firefox on Windows

Translator 1.1 includes a temporary Firefox add-on for selecting **one playing video or audio element**. It works separately from the browser sharing picker. You do not need to change Firefox preferences.

1. Click **Firefox** in the desktop app to open the helper folder. The installed path is `%LOCALAPPDATA%\Programs\Translator\firefox`.
2. In Firefox open `about:debugging#/runtime/this-firefox`, click **Load Temporary Add-on…** and select **manifest.json** in that folder. Firefox removes temporary add-ons on restart. Repeat this step after restarting Firefox or updating Translator.
3. Click **Copy link** in the desktop app. In the Firefox tab you want to translate, start playback and open **Translator • Firefox audio** from the Extensions menu.
4. Paste the private session link, choose the playing video or audio element and click **Share this player**. The link stays in the helper's memory for the session. Copy a new link if the desktop app restarts.
5. Click **Stop sharing** in the helper to disconnect. Changing tabs does not change the source. If the site replaces the player, refreshes the page or ends playback, select the player again.

The helper uses temporary access to the tab you invoke it on. It sends audio only to the desktop app on this PC. It cannot capture every site. Protected media, cross-origin restrictions, embedded frames and players that do not use standard audio or video elements can block capture. Thirty seconds of continuous silence during playback ends the connection. Try the regular browser picker in Chrome or Edge if the player is unavailable.

## Read the captions

| Control or indicator | What it does |
| --- | --- |
| Cyan A / gold B | Automatically matches two voices. White means the match is uncertain. |
| Learn A / Learn B | After someone speaks alone for three seconds, click their button. It uses the **previous** three seconds. Repeat for the other person. Retry if the sample was unclear. |
| Reset voices | Clears learned voices. Changing the shared source or closing the app also clears them. |
| Context on / off | Toggles background revisions. The first translation appears without waiting for the context model. Both passes share hardware, so heavy GPU use can affect latency. |
| ✓ | The context model returned a subtitle. It may still contain mistakes. |
| Pause | Stops adding samples to the caption buffer. Use **Stop sharing** in the browser to end the audio connection. |

The app estimates who is speaking. It does not identify people by name. Overlapping voices, music, slang and very short replies can cause mistakes. The context model checks the English draft against a Mandarin transcript and up to four previous turns. A late result can update its own visible line but cannot replace a newer one.

## Privacy and storage

The standard sharing picker requires a video track. The sharing page rejects non-tab sources, disables the video track and sends only mono audio to a local loopback connection. It does not read video frames or request a microphone. The Firefox helper reads only the chosen media element and stops any captured video tracks. The context engine also runs on loopback. The app keeps recent speech and voice features in memory and does not save transcripts or voice profiles.

The installer places the program in `%LOCALAPPDATA%\Programs\Translator`. Verified AI models stay in `%LOCALAPPDATA%\Translator\Models` so updates can reuse them. To uninstall, close the app and remove **Translator** in Windows Settings → Apps → Installed apps. To reclaim the model space too, remove that Models folder after uninstalling.

## Updates

Close Translator, download the [latest MSI](https://github.com/culii/Translator/releases/latest/download/Translator-win-x64.msi) and run it over the existing installation. There is no automatic update check. You only need to download new model files when their checksums change or files are missing or damaged.

## Build from source

For development, install PowerShell 7, the .NET 8 SDK and the x64 Visual C++ runtime. In a Windows checkout run

```powershell
./setup.ps1
./dist/Translator.exe
```

The source build downloads models into dist. The packaged build uses a separate per-user cache. The model manifest lists direct URLs and SHA-256 hashes.

## Publish a release

Maintainers can push tested changes to main, then select **Actions → Windows installer → Run workflow** on main. Enter a new three-part version such as `1.1.1` without a leading v. Alternatively, push a new tag such as `v1.1.1`. Use one method per version. A regular push to main does not publish an installer.

GitHub Actions runs the picker tests, builds a self-contained x64 MSI, checks installation and removal on a clean runner, and publishes the installer and its SHA-256 checksum. No local compilation is required. To package locally, install the Visual Studio C++ build tools with the x64 CRT redistributable files, then run `./packaging/build.ps1 -Version 1.1.1` in PowerShell 7. The output is in release. The smoke test installs and uninstalls the app and is intended only for a clean test account.

## Components

- [Whisper.net](https://github.com/sandrohanea/whisper.net) and [Whisper models](https://huggingface.co/ggerganov/whisper.cpp) for Large-v3 translation and Medium Mandarin transcription
- [sherpa-onnx](https://github.com/k2-fsa/sherpa-onnx) and [3D-Speaker](https://github.com/modelscope/3D-Speaker) for voice matching
- [llama.cpp](https://github.com/ggml-org/llama.cpp) and [Qwen3-4B-Instruct-2507](https://huggingface.co/unsloth/Qwen3-4B-Instruct-2507-GGUF) for contextual revisions

See [third-party notices](packaging/notices) and the respective projects for their terms.
