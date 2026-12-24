**If an earlier version keeps failing on context.gguf**, close model setup, run **Translator-win-x64.msi** over your current installation, reopen Translator from Start and click **Download**. Keep the existing files. No uninstall or manual cleanup is needed.

- Setup now accepts both lowercase and uppercase SHA-256 checksums. It verifies an existing partial download before requesting another copy. Complete valid files are reused. Incomplete or damaged files are downloaded again.
- Voice checks follow caption timing more closely. A single uncertain reading has less influence on speaker colours.
- English GPS directions and similar device prompts are suppressed when detected. Mandarin directions can appear as background captions during gaps in conversation. Recognised device prompts do not take a speaker colour. Overlapping speech and short phrases can still cause mistakes.

If your v1.4.0 or v1.4.1 overlay opens normally, you can also choose **… → Check for updates**. The Windows x64 installer is unsigned. [Read the update guide](https://github.com/culii/Translator#updates).
