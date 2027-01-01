"""Compare the four warmed runs. Standard library only, no transcript data."""
from collections import Counter, defaultdict
from math import ceil
from pathlib import Path

root = Path("outputs/stage2")
english = {"en", "short-en", "quiet-en", "return"}
mandarin = {"zh", "short-zh", "quiet-zh"}
groups = {"English": english, "Mandarin": mandarin, "Mixed": {"mixed"}, "Navigation": {"device"}}
sources = ("stage1", "Auto", "Mandarin", "English")


def load(source):
    lines = (root / (source + ".txt")).read_text(encoding="utf-8-sig").splitlines()
    assert any("backend=Vulkan" in line for line in lines)
    counts = Counter()
    rows = {}
    for line in lines:
        if " codes=" not in line:
            continue
        key, *fields = line.split()
        row = dict(f.split("=", 1) for f in fields)
        gaps = row["gaps"] == "True"
        for field in ("first", "stable", "bg", "detect", "passes", "retries", "submissions"):
            row[field] = int(row[field])
        for field in ("match", "shown", "leak"):
            row[field] = row[field] == "True"
        codes = [c for c in row["codes"].split(",") if c not in ("", "-")]
        row["cost"] = [int(x) for x in row["cost"].split(",") if x]
        assert len(row["cost"]) + row["retries"] == row["passes"]
        assert 0 <= row["detect"] <= row["passes"]
        if source in ("Mandarin", "English"):
            assert row["detect"] == 0
            assert all(c == ("en" if source == "English" else "zh") for c in codes)
        expected = "en" if key in english else "zh"
        row["switch"] = sum(a != b and b != expected for a, b in zip(codes, codes[1:]))
        row["wrong_last"] = int(bool(codes) and codes[-1] != expected)
        row["clip"] = key
        counts[key, gaps] += 1
        rows[key, gaps, counts[key, gaps]] = row
    keys = set.union(*groups.values())
    if source == "Mandarin":
        keys -= english
    if source == "English":
        keys -= mandarin | {"device"}
    assert set(counts) == {(k, g) for k in keys for g in (True, False)}
    assert len(set(counts.values())) == 1
    return rows


def times(values):
    a = sorted(x for x in values if x >= 0)
    if not a:
        return "–"
    return f"{len(a)}: {a[ceil(.5*len(a))-1]}/{a[ceil(.95*len(a))-1]}"


def report(label, subset, mixed=False):
    def total(name):
        return sum(r[name] for r in subset)
    missing = sum(not r["shown"] for r in subset)
    switches = "–" if mixed else f'{total("switch")}/{total("wrong_last")}'
    fields = [label, f'{total("match")}/{len(subset)}', missing, len(subset)-missing-total("match"),
              total("passes"), total("detect"), switches, times(r["first"] for r in subset),
              times(r["stable"] for r in subset), times(x for r in subset for x in r["cost"]),
              total("leak"), total("retries"), total("submissions"), total("bg")]
    print("|", " | ".join(map(str, fields)), "|")


def heading(title):
    print(f"\n## {title}\n")
    print("| Run | Match | Blank | Miss | Passes | Detect | Wrong switches/last | First | Stable | Decode | Han | Retry | Submit | BG |")
    print("|---|" + "---:|" * 13)


data = {source: load(source) for source in sources}
assert data["stage1"].keys() == data["Auto"].keys() == data["English"].keys() | data["Mandarin"].keys()
print("# Stage 2 synthetic replay\n")
print("Times give sample count then nearest-rank median/p95 in ms. Miss means something appeared but the final state missed the pattern.")
print("Wrong switches count transitions to an incorrect code. Last counts wrong last accepted codes. Mixed has no single expected code.")
print("Passes include recovery. Detect counts decoder calls with detection enabled. BG counts background passes.")
for group, clips in groups.items():
    heading(group)
    for gap in (False, True):
        for source, rows in data.items():
            subset = [r for (k, g, _), r in rows.items() if g == gap and k in clips]
            if subset:
                report(f"{source} {'on' if gap else 'off'}", subset, group == "Mixed")

fixed = {i: data["English" if i[0] in english else "Mandarin"][i] for i in data["Auto"] if i[0] != "mixed"}
compare = {"stage1": data["stage1"], "Auto": data["Auto"], "Fixed": fixed}
for group, clips in [("Single-language dialogue", english | mandarin),
                     ("Single-language plus navigation", english | mandarin | {"device"}),
                     ("Same successful dialogue", english | mandarin)]:
    heading(group)
    for gap in (False, True, None):
        indices = [i for i in fixed if i[0] in clips and gap in (None, i[1])]
        if group.startswith("Same"):
            indices = [i for i in indices if all(rows[i]["match"] for rows in compare.values())]
        for name, rows in compare.items():
            report(name+" "+{None:"both", True:"on", False:"off"}[gap], [rows[i] for i in indices])

for key in sorted(set.union(*groups.values())):
    heading(key)
    for name, rows in data.items():
        subset = [r for (k, _, _), r in rows.items() if k == key]
        if subset:
            report(name, subset, key=="mixed")
    routes = defaultdict(Counter)
    for name, rows in data.items():
        for (k, g, _), r in rows.items():
            if k == key:
                routes[name][r["route"]] += 1
    print("\nFinal routing. " + ". ".join(name+" "+", ".join(f"{k} ×{v}" for k, v in c.items())
                                           for name, c in routes.items()) + ".")
