# Local caption replay

Run from the project root in PowerShell 7 with the .NET 10 SDK, the normal project
dependencies and installed models in `dist`. Use the same PC, backend and PCM
for all builds. The runner needs both Git tags for the reference runs.

```powershell
./tests/replay.ps1 v1.4.3 both 2
./tests/replay.ps1 v1.4.4 both 2
./tests/replay.ps1 current both 2
```

The second argument can be **sim**, **audio**, **both** or **windows**. The third
argument repeats the audio suite with Background in gaps off and on each time.
An optional fourth argument selects **Auto**, **Mandarin** or **English** for
startup and audio replay. The scripted
checks compare both reference tags and assert the protected behaviour on current.
The current scripted suite includes one separately reported integration check
using the synthetic Mandarin PCM and real forced translation after a deliberately
invalid first result.

The script builds disposable copies under work, never checks out a tag and never
changes the shipping executable. It runs a hidden WinForms message loop without
showing the form, opening a source, starting the context server or checking for
updates. Test-only probes wrap the decoder, count context submissions and observe
caption, history and notice state at each refresh. They fail if expected insertion
points move. Each run warms the production Whisper processor first. The scripted
suite injects labelled 32 ms frames and decoder results into Live.Input and Live.Run.
Audio replay feeds synthetic mono 16 kHz signed 16-bit PCM in real time through
the denoiser, VAD, scene, speaker, recognition and UI callback paths. Each clip has
512 ms lead-in, about 2 seconds trailing silence and a new source epoch. No capture
device, live recordings or stored recognition text are used.

## Comparing language modes

Keep existing reports. Use a fresh output directory or rename previous runs before
repeating this example. The optional local Stage 1 baseline uses the saved
`outputs/stage2/stage1-source.zip` containing the pre-change project at its root.
The original Stage 1 text reports lack the new detector and routing counters.

```powershell
./tests/replay.ps1 stage1 both 3 | Tee-Object outputs/stage2/stage1.txt
./tests/replay.ps1 current sim | Tee-Object outputs/stage2/sim.txt
foreach ($mode in 'Auto','Mandarin','English') {
    ./tests/replay.ps1 current audio 3 $mode | Tee-Object "outputs/stage2/$mode.txt"
}
python -X utf8 tests/compare.py > outputs/stage2/comparison.md
./tests/replay.ps1 current windows 3 | Tee-Object outputs/stage2/windows.txt
./tests/startup.ps1 | Tee-Object outputs/stage2/startup.txt
```

Fixed runs include only the corresponding language and the mixed clip. The mixed
clip is separate in the comparison, as is navigation. Use the comparison tables
for language errors. Early console summaries counted mixed speech as Mandarin.
Counts use actual processor
calls, excluding warmup. Detection means the pass invoked a detection-enabled
processor, including passes without accepted segments. The current probe also
checks the pinned Whisper.net processor options before decoding. A changed
Whisper.net version may require updating the reflection check. Replay uses an
isolated temporary preferences key. The simulation always starts its checks in
Auto and then exercises switches and both fixed modes.

The audio suite disables context. Scripted tests intercept queue acceptance and
exercise callbacks. The last final or pause preview is labelled by its route and
whether cleaned text matched before device filtering. Speech and main are frame
counts before and after dialogue classification. The windows control passes
identical padded fixture samples as labelled foreground speech to Live.Input in
one batch, then confirms the final. It skips the front end, tests one final pass
per mode, alternates order and checks the reference before device filtering.
Keep these results separate from end-to-end replay.

The startup script runs separate instrumented Release processes offscreen using
the real context engine, native capture and installed files. It requires an NTFS
checkout with dist and work on the same volume for model hard links. It isolates
preferences, disables update checks, uses only silent helper processes for source
tests and feeds synthetic Mandarin for real reviews. Run it separately from timed
replays. RAM is process working set and private bytes. Dedicated GPU usage comes
from Windows process counters, when available. Snapshots after warmup or context
readiness are idle samples, not peaks.

## Creating the fixtures once

Use the same generated files under outputs/replay across runs. If absent, use
Python 3.12 and the MIT-licensed MyShell MeloTTS bilingual model packaged by
sherpa-onnx. This is only a synthetic speech generator for tests.

```powershell
New-Item -ItemType Directory -Force work | Out-Null
$url='https://github.com/k2-fsa/sherpa-onnx/releases/download/tts-models/vits-melo-tts-zh_en.tar.bz2'
curl.exe -fsSL $url -o work/melo.tar.bz2
if ((Get-FileHash work/melo.tar.bz2).Hash -ne '826530766943389DAD1512371DB97997F51676922039268178105D79B5DB8217') { throw 'Check the fixture model' }
tar.exe -xf work/melo.tar.bz2 -C work
python -m pip install --target work/tts sherpa-onnx==2.0.4 numpy==2.6.0
$env:PYTHONPATH="$PWD/work/tts"
python tests/fixtures.py
```

## Reading the score

- Each clip reports accepted segment language codes, background decode count,
  visible Han, any caption shown, and whether the last caption meets the reference
  pattern in Replay.cs.txt. An empty code list means no decode. A dash means
  a decode with no accepted language. A forced intermediate pass can repeat a
  language code, so these codes are not independent detector votes.
- The patterns check selected concepts, numbers or negation. They can miss
  paraphrases or accept inaccurate sentences. The device prompt is reported
  separately from the eight dialogue turns. Quiet peaks are 0.003. The returning
  English clip uses seeded noise. This is a single synthetic voice, with no
  representative conversation, song or held-out recording.
- First is onset to the first matching caption. Stable is speech end to the last
  text change when the final text matches, floored at zero. Times end at UI state
  changes, before physical screen refresh. A missing match is -1. Summaries show
  sample count, median and nearest-rank 95th percentile in milliseconds.
  Compare matched clips as well as overall counts when coverage changes.
- Scripted failures and the injected recovery probe are separate from audio
  accuracy and latency. The scripted timeout exercises cooperative cancellation.
  Device, lyrics and background routing are tested even if no audio clip
  naturally triggers those paths.
