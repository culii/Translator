### Translator now runs on .NET 10

The Windows installer includes the .NET 10 desktop runtime. You can install or update Translator without downloading .NET separately. Both speech libraries now use their .NET 10 builds, removing the previous compatibility warning about `Microsoft.Bcl.AsyncInterfaces`.

### Setup opens automatically

After a successful install or upgrade, Windows Installer opens Translator for you. On a new PC, model setup appears so you can click **Download** when you're ready. If your models are ready, you go straight to the overlay. Silent installations, repairs and uninstalls skip automatic startup.

### Updating and testing

Choose **… → Check for updates** or run **Translator-win-x64.msi** over your existing installation. When Translator opens, check for **1.4.3** at the bottom of the **…** menu. Your verified AI models and saved preferences carry over.

If you're still at model setup, close it and run the MSI directly. Click **Download** when setup appears. Leave existing files in place so setup can verify and reuse them.

To test the upgrade, play Mandarin and English speech in your selected app. Turn on **… → Show diagnostics** to check the backend and processing times. The speech models and language support are unchanged.
