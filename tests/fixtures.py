"""Make only synthetic test audio. Run once and reuse the same PCM for every build."""
from pathlib import Path
import numpy as np
import sherpa_onnx as so

model = Path("work/vits-melo-tts-zh_en")
config = so.OfflineTtsConfig(model=so.OfflineTtsModelConfig(
    vits=so.OfflineTtsVitsModelConfig(
        model=str(model / "model.onnx"), lexicon=str(model / "lexicon.txt"),
        tokens=str(model / "tokens.txt"), dict_dir=str(model / "dict"),
        noise_scale=0.0, noise_scale_w=0.0), num_threads=2))
tts = so.OfflineTts(config)
out = Path("outputs/replay")
out.mkdir(parents=True, exist_ok=True)
for key, text, peak in [
    ("en", "Please close the window before you leave.", .5),
    ("zh", "明天早上八点我们在学校门口见。", .5),
    ("short-en", "Yes.", .5),
    ("short-zh", "谢谢。", .5),
    ("mixed", "我今天要去 London 开会。", .5),
    ("quiet-en", "I cannot find my keys.", .003),
    ("quiet-zh", "我不喜欢喝咖啡。", .003),
    ("device", "前方两百米右转。", .5),
    ("return", "The train arrives at nine.", .5),
]:
    speech = tts.generate(text, sid=0, speed=1.0)
    x = np.array(speech.samples)
    x = np.interp(np.arange(0, len(x), speech.sample_rate / 16000), np.arange(len(x)), x)
    x *= peak / np.max(np.abs(x))
    if key == "return":
        x += np.random.default_rng(42).normal(0, .01, len(x))
    active = np.where(np.abs(x) > peak * .015)[0]
    if key != "return":
        x = x[active[0]:active[-1]+1]
    np.rint(x * 32767).astype("<i2").tofile(out / (key + ".pcm"))
    print(key, len(x) // 16, "ms")
