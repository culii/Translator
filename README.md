# Kick Duo Captions

A Windows overlay for following a two-person Mandarin conversation in English on Kick. Live captions appear first. A local language model can revise a completed line while the next line is being translated.

## Build and run

Use 64-bit Windows 11, PowerShell 7, the .NET 8 SDK and Visual Studio Build Tools with Desktop development with C++ and a recent Windows SDK. A Vulkan GPU with room for several models is recommended. Allow about 10 GB of disk space for dependencies and models.

From the repository folder in PowerShell 7, run

    ./setup.ps1

The setup script compiles the app, restores NuGet packages and downloads the models and inference engine. It checks the SHA-256 hashes of direct downloads. If a download fails, rerun setup. If an existing file fails its checksum, remove only that file and retry.

Open a Kick stream as the active tab in one Firefox instance. Then run

    ./dist/Live.exe

Keep the dist folder together. Drag the title bar to position the overlay. The first run may take a while to warm up. If the app cannot find the stream, make sure the Firefox window title contains “on KICK” and reopen the app.

## Follow the conversation

- **A** is cyan and **B** is gold. White means the voice match is uncertain. The app tries to learn two voices automatically.
- For more consistent colours, wait for one person to speak alone for three seconds and immediately click **Learn A**. Repeat with the other person and **Learn B**. The app uses the preceding three seconds. A locked voice stays fixed until retrained, reset or closed. If you see **Retry**, wait for a clearer sample.
- **Reset voices** clears both matches. Overlapping speech, music, very short replies and extra voices can still confuse the matcher. Names are never inferred.
- A check mark means the context model returned a revision. It does not certify accuracy. The model sees up to four previous turns. It can make mistakes. Click **Context on** to turn revisions off. The models remain loaded. Late results cannot replace a newer line.
- **Pause** stops adding audio to the caption buffer. Close the overlay to end the session.

## Capture and privacy

Windows process loopback captures the Firefox process tree that showed Kick at launch. Other audible tabs in that instance are included. Use a dedicated Firefox profile or mute other tabs for isolation. Close the overlay when you finish watching. It keeps following that Firefox instance even after a tab switch.

After setup, inference runs locally. The app keeps a rolling audio buffer, voice features and recent dialogue in memory. It does not save a transcript or voice profiles. The local llama.cpp process listens on a random loopback port with a per-session key. Inference shares GPU resources with the live translator, so a busy GPU can still slow the first pass.

## Components

- [Whisper.net](https://github.com/sandrohanea/whisper.net) and [Whisper models](https://huggingface.co/ggerganov/whisper.cpp) for Large-v3 live translation and Medium Mandarin transcription
- [sherpa-onnx](https://github.com/k2-fsa/sherpa-onnx) and [3D-Speaker](https://github.com/modelscope/3D-Speaker) for voice matching
- [llama.cpp](https://github.com/ggml-org/llama.cpp) and [Qwen3-4B-Instruct-2507 GGUF](https://huggingface.co/unsloth/Qwen3-4B-Instruct-2507-GGUF) for background revisions

This repository contains source and setup instructions. External dependencies and models are distributed by their respective projects under their own terms. This is an independent project.
