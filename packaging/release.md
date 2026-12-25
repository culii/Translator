### Quiet speakers and background conversations

Translator now gives quiet replies more weight and keeps a speaker in the conversation when their voice drops mid-sentence. A recognisable voice can take priority even when the scene sounds like music or crowd chatter.

With **Background in gaps** enabled, Translator can start considering background speech after 576 ms of foreground silence, down from 1.1 seconds. It retains the start of the phrase and checks the original audio for voices lost during noise reduction. These captions appear as **Background** and give way when the conversation resumes. Actual display time depends on the speech and your hardware.

### Audio processing

Translator reuses audio buffers and wakes the recogniser less often. In a local speech test, the audio processing thread allocated about 35% fewer bytes than v1.4.3. Processing time was similar. The speech models are unchanged.

### How to update

Choose **… → Check for updates** or run **Translator-win-x64.msi** over your existing installation. Translator opens automatically and reuses verified models. To hide background speech and lyrics, turn off **… → Background in gaps**.
