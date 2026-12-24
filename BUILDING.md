# Building Translator

## Requirements and setup

For development, install PowerShell 7, the .NET 10 SDK and Visual Studio Build Tools with Desktop development with C++ and a recent Windows 11 SDK. In a Windows checkout run

```powershell
./setup.ps1
./dist/Translator.exe
```

The source build downloads models into dist. The small Silero speech detector is bundled with the installer. Packaging clears its own temporary staging folder on exit, including failed builds. Existing models and other project files are left alone. The packaged build uses a separate per-user cache. The model manifest lists direct URLs and SHA-256 hashes.

## Publish a release

Update `packaging/release.md` with a few user-facing changes and any action required to upgrade. Keep release history on GitHub.

Maintainers can push tested changes to main, then select **Actions → Windows installer → Run workflow** on main. Enter a new three-part version such as `1.4.4` without a leading v. Alternatively, push a new tag such as `v1.4.4`. Use one method per version. A regular push to main does not publish an installer.

GitHub Actions compiles the Windows audio component, checks speaker assignment, reset and subtitle wording, builds a self-contained x64 MSI, checks installation, upgrades and removal on a clean runner, and publishes the installer and its SHA-256 checksum. No local compilation is required. To package locally, install the Visual Studio C++ build tools with the x64 CRT redistributable files, then run `./packaging/build.ps1 -Version 1.4.4` in PowerShell 7. The output is in release. The smoke test installs and uninstalls the app and is intended only for a clean test account.

## Components

- [Whisper.net](https://github.com/sandrohanea/whisper.net) and [Whisper models](https://huggingface.co/ggerganov/whisper.cpp) for Large-v3 language detection, translation and transcription and Medium Mandarin transcription
- [DPDFNet](https://k2-fsa.github.io/sherpa/onnx/speech-enhancement/dpdfnet.html) for noise reduction and [CED Tiny](https://huggingface.co/k2-fsa/sherpa-onnx-ced-tiny-audio-tagging-2024-04-19) for background classification
- [Silero VAD](https://github.com/snakers4/silero-vad) for background speech detection
- [sherpa-onnx](https://github.com/k2-fsa/sherpa-onnx) and [3D-Speaker](https://github.com/modelscope/3D-Speaker) for voice matching
- [llama.cpp](https://github.com/ggml-org/llama.cpp) and [Qwen3-4B-Instruct-2507](https://huggingface.co/unsloth/Qwen3-4B-Instruct-2507-GGUF) for contextual revisions

See [third-party notices](packaging/notices) and the respective projects for their terms.
