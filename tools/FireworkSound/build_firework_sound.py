"""The admin window's fireworks, with their sound (the owner, 2026-12-11: "sounds need to be added from freesound.org
or something"). Effect frames are 30 a second.

Each firework is the game's own festival firework (bgcommon/world/common/vfx_for_bg/eff/w_hanabi01_o.avfx: a rocket
climbing from frame 0, its burst emitter starting at frame 99) with three changes:
  - its clip box, 0.5 round its foot in the game's file, made 160 round (0, 90, 0), so the burst high over its foot
    isn't culled while the foot is out of sight;
  - no smoke on the climb: the climb's light model (the game's smoke column, with a heat shimmer) is never made, only
    its glowing head (the owner, 2026-12-11: "they look like smoke bursts while flying up");
  - a climb of CLIMB x 150 (the climb's and the burst's height curves scaled), the burst as big as ever: stood at its
    burst less 150 x its size, a big firework's climb started far under the walls and the stage, out of sight, and the
    volley looked like bursts alone (the owner: "it should also start with launching, not immediately explosions").
    Now the deck stands each just over the walls and it climbs 50 x its size, all of it seen.
Its name carries a hash of what it holds (the game keeps a file it has loaded by its path until it restarts); the
deck finds them by their names' start (vfx/gridstage/stage_firework_).

The sound is the deck's own, not the effects': an effect the deck stands in the world (a VfxObject) played its
sound emitter's SCD to nobody (the owner, 2026-12-11, of the fireworks with a sound emitter each: "still no sound on
fireworks explosions", "or whistling on launch"). So the deck plays these through Windows (Stage/StageSounds.cs),
alike everywhere (the owner: "sounds should not have distance, should be heard everywhere"):
  - stage_volley.wav: a volley of VOLLEY rockets GAP apart, each rocket's cue from its launch: the whoosh as it
    climbs, then a boom with crackle on its burst (frame 99). Two cues (a, b) from different cuts of the recordings,
    in turn as the deck fires the two effects in turn, so a volley doesn't repeat one sound.
  - stage_countdown.wav: a radio time signal's pip each second as the screens show 10 down to 1, its long beep on
    zero (the owner: "countdown sound should be there also maybe?"); the countdown's volley plays its own.

The owner approved these five Freesound CC0 previews on 2026-12-11 (clips/; SOURCES below). None is used in another
of the owner's mods. Nothing is synthesised; every cut is picked by measurement (where the launch's whoosh ends,
the 10 ms a boom goes off in) and no stretch of a firework recording is used twice (the time signal's five pips
are, each twice, for ten seconds).

Writes the effects into WorldProps/Assets/Stage/DeckEffects and its deck_effects.json (the deck's own effects, which
tools/embed-stage-effects.ps1 never touches), the sounds into WorldProps/Assets/Stage/DeckSounds, plus copies of each
cue to listen to in --work.

    python build_firework_sound.py <w_hanabi01_o.avfx> --work <folder>

Needs numpy and soundfile, ffmpeg at C:/ffmpeg/bin, and the VFX project's tools beside this repository (avfxlib,
validate). Extract the game's firework with tools/PropBuilder: extract <game path> <file>.
"""
from __future__ import annotations

import argparse
import gzip
import hashlib
import json
from pathlib import Path
import struct
import subprocess
import sys

import numpy as np
import soundfile as sf

HERE = Path(__file__).resolve().parent
REPO = HERE.parent.parent
sys.path.insert(0, str(REPO.parent / "VFX" / "tools"))
import avfxlib as A  # noqa: E402
from validate import hard_checks  # noqa: E402

RATE, FPS = 48000, 30
# What the deck plays: mono 16-bit at this rate (the crackle's fizz reaches past 12 kHz).
OUT_RATE = 32000
FFMPEG = "C:/ffmpeg/bin/ffmpeg.exe"
CLIPS = HERE / "clips"
OUT = REPO / "WorldProps" / "Assets" / "Stage" / "DeckEffects"
SOUNDS = REPO / "WorldProps" / "Assets" / "Stage" / "DeckSounds"
LIST = OUT / "deck_effects.json"

SOURCES = {
    "launch": ("695731_8779949-hq.mp3", 'Freesound 695731, Bryce835, "Bottle Rocket Launch #2.wav"', "CC0"),
    "boom": ("736643_7966491-hq.mp3", 'Freesound 736643, vialgames, "Fireworks3"', "CC0"),
    "crack": ("336011_4921277-hq.mp3", 'Freesound 336011, Rudmer_Rotteveel, "Sharp Explosion 4 (of 5)"', "CC0"),
    "crackle": ("117617_1160789-hq.mp3", 'Freesound 117617, soundmary, "fireworks.wav"', "CC0"),
    "pips": ("696048_13817463-hq.mp3", 'Freesound 696048, Musik-Fan, "Up to the top of the hour Beep"', "CC0"),
}

# The countdown (the deck's StageRig.CountFrom): a pip on each number, the long beep on zero. The time signal's pips
# start on its whole seconds 0 to 4, each under 0.25 s; its long beep runs 5.0 to 5.5 s. Levels: their loudest
# 10 ms at PIP_DBFS, under the fireworks' bangs.
COUNT_FROM = 10
PIPS = [(k, k + 0.25) for k in range(5)]
LONG_BEEP = (5.0, 5.75)
PIP_DBFS = -13.0
COUNT_FRAMES = round((COUNT_FROM + 0.9) * FPS)

BURST = 99                  # the burst emitter's first frame (its timeline item's StTm)
FRAMES = 255                # each rocket's cue: 8.5 s
CLIP_BOX = {"CBPx": 0.0, "CBPy": 90.0, "CBPz": 0.0, "CBSx": 160.0, "CBSy": 160.0, "CBSz": 160.0}
CLIMB = 1 / 3               # of the game's climb (150): the deck's StageRig.FireworkRise is 50

# The deck's volley (StageRig.VolleyRockets, VolleyGap): its rockets' cues GAP apart, a and b in turn. Its loudest
# 10 ms at VOLLEY_DBFS, the bangs' overlaps taken by the soft limiter.
VOLLEY, GAP, VOLLEY_DBFS = 8, 0.5, -4.0

# Levels against the bang's loudest 10 ms: the launch's whoosh and the crackle under it. The bang's loudest 10 ms is
# set to BANG_DBFS and the soft limiter takes its spikes, never more than LIMIT_DB of them.
LAUNCH_DB, CRACKLE_DB, BANG_DBFS, LIMIT_DB = -12.0, -11.0, -5.0, 4.0

# Each variant's cuts: (clip, from s, to s, its onset lands at s (None: its start at 0), dB to its level, fade in s,
# fade out s); the first is the bang the others are levelled against. The launch's whoosh is 0 to 2.45 s of its
# recording (a far pop follows at 2.87); the boom goes off at 2.75 s of its recording and rings for 4.5 s; the
# crackle's recording is dense bangs and fizz from 0 to 11.5 s, its loudest bang, close up, at 6.28 s.
VARIANTS = {
    "a": [
        ("boom", 2.60, 7.43, BURST / FPS, 0.0, 0.01, 1.20),
        ("launch", 0.00, 1.30, None, LAUNCH_DB, 0.01, 0.90),
        ("crackle", 1.80, 5.60, BURST / FPS + 0.45, CRACKLE_DB, 0.15, 1.20),
    ],
    "b": [
        ("crackle", 6.15, 10.60, BURST / FPS, 0.0, 0.02, 1.50),
        ("launch", 1.25, 2.45, None, LAUNCH_DB, 0.04, 0.80),
        ("crack", 0.00, 1.05, BURST / FPS, -4.0, 0.005, 0.30),
    ],
}


def load(name):
    raw = subprocess.run([FFMPEG, "-v", "error", "-i", str(CLIPS / SOURCES[name][0]), "-ac", "1", "-ar", str(RATE),
                          "-f", "f32le", "-"], capture_output=True, check=True).stdout
    return np.frombuffer(raw, dtype=np.float32).astype(np.float64)


def windows(x, seconds=0.01):
    w = int(seconds * RATE)
    n = len(x) // w
    return np.sqrt((x[: n * w].reshape(n, w) ** 2).mean(axis=1)) if n else np.zeros(1)


def loudest(x):
    return float(windows(x).max())


def onset(x):
    """Where a cut's bang goes off: its first 10 ms within 6 dB of its loudest, less 10 ms."""
    r = windows(x)
    first = int(np.argmax(r >= r.max() * 10 ** (-6 / 20)))
    return max(0.0, first * 0.01 - 0.01)


def fade(x, fade_in, fade_out):
    x = x.copy()
    a, b = int(fade_in * RATE), int(fade_out * RATE)
    if a:
        x[:a] *= np.linspace(0, 1, a)
    if b:
        x[-b:] *= np.linspace(1, 0, b)
    return x


def mix(variant):
    """The cue: every cut placed and levelled against the bang, soft-limited, faded out by its last frame."""
    clips = {name: load(name) for name in SOURCES}
    cue = np.zeros(round(FRAMES / FPS * RATE))
    cuts = []
    for name, start, end, at, db, fade_in, fade_out in VARIANTS[variant]:
        piece = clips[name][round(start * RATE): round(end * RATE)]
        if len(piece) == 0:
            raise ValueError(f"{variant}: {name} {start}-{end} is empty")
        cuts.append((name, piece, at, db, fade_in, fade_out))
    bang = loudest(cuts[0][1])
    for name, piece, at, db, fade_in, fade_out in cuts:
        gain = bang / loudest(piece) * 10 ** (db / 20)
        piece = fade(piece * gain, fade_in, fade_out)
        begin = 0 if at is None else round((at - onset(piece)) * RATE)
        if begin < 0:
            raise ValueError(f"{variant}: {name} would start before the cue")
        end = min(len(cue), begin + len(piece))
        cue[begin:end] += piece[: end - begin]
    burst = round(BURST / FPS * RATE)
    scale = 10 ** (BANG_DBFS / 20) / loudest(cue[burst:burst + RATE // 2])
    scale = min(scale, 0.95 * 10 ** (LIMIT_DB / 20) / np.abs(cue).max())
    over = 20 * np.log10(max(np.abs(cue).max() * scale / 0.95, 1e-9))
    cue = 0.95 * np.tanh(cue * scale / 0.95)
    print(f"  {variant}: peaks {max(0.0, over):.1f} dB over the limiter's 0.95")
    return fade(cue, 0.0, 0.5)


def countdown_mix():
    """Ten pips a second apart, the recording's five in turn, and its long beep on zero."""
    pips = load("pips")
    cue = np.zeros(round(COUNT_FRAMES / FPS * RATE))
    for n in range(COUNT_FROM + 1):
        start, end = LONG_BEEP if n == COUNT_FROM else PIPS[n % len(PIPS)]
        piece = fade(pips[round(start * RATE): round(end * RATE)], 0.003, 0.02)
        at = round(n * RATE)
        cue[at:at + len(piece)] += piece
    return fade(cue * 10 ** (PIP_DBFS / 20) / loudest(cue), 0.0, 0.05)


def volley_mix(cues):
    """The volley: each rocket's cue from its launch, GAP apart, the cues in turn; levelled, then soft-limited."""
    length = round((VOLLEY - 1) * GAP * RATE) + max(len(c) for c in cues)
    out = np.zeros(length)
    for i in range(VOLLEY):
        cue = cues[i % len(cues)]
        at = round(i * GAP * RATE)
        out[at:at + len(cue)] += cue
    out *= 10 ** (VOLLEY_DBFS / 20) / loudest(out)
    over = 20 * np.log10(max(np.abs(out).max() / 0.95, 1e-9))
    print(f"  volley: peaks {max(0.0, over):.1f} dB over the limiter's 0.95")
    return fade(0.95 * np.tanh(out / 0.95), 0.0, 0.5)


def write_sound(cue, work, stem):
    """A 16-bit mono .wav at OUT_RATE, for the deck (gzipped) and to listen to (in work)."""
    # Resampled by ffmpeg, written by soundfile: ffmpeg writing a .wav to a pipe leaves its sizes unset (0xFFFFFFFF).
    resampled = subprocess.run([FFMPEG, "-v", "error", "-f", "f64le", "-ar", str(RATE), "-ac", "1", "-i", "-",
                                "-ar", str(OUT_RATE), "-f", "f64le", "-"],
                               input=cue.astype("<f8").tobytes(), capture_output=True, check=True).stdout
    sf.write(str(work / f"{stem}.wav"), np.frombuffer(resampled, dtype="<f8"), OUT_RATE, subtype="PCM_16")
    raw = (work / f"{stem}.wav").read_bytes()
    if struct.unpack_from("<4sI4s", raw) != (b"RIFF", len(raw) - 8, b"WAVE"):
        raise ValueError(f"{stem}: its RIFF size isn't the file's")
    decoded, rate = sf.read(str(work / f"{stem}.wav"))
    if rate != OUT_RATE or abs(len(decoded) / rate - len(cue) / RATE) > 0.01:
        raise ValueError(f"{stem}: length or rate changed")
    if np.abs(decoded).max() >= 0.999:
        raise ValueError(f"{stem}: clips")
    (SOUNDS / f"{stem}.wav.gz").write_bytes(gzip.compress(raw, 9, mtime=0))
    return decoded


def set_i(node, tag, value):
    node.find(tag).data = struct.pack("<i", value)


def effect(source):
    """The game's firework: the clip box widened, no smoke on the climb, nothing else changed (no sound)."""
    root = A.load(str(source))
    header = root.children
    for tag, value in CLIP_BOX.items():
        next(n for n in header if n.tag == tag).data = struct.pack("<f", value)
    emitters = root.find_all("Emit")
    particles = root.find_all("Ptcl")
    # The climb (the first emitter) makes a glowing head (a powder) and the smoke column (a light model, PrVT 13).
    smoke = [it for it in emitters[0].find_all("ItPr") if particles[it.get_int("TgtB")].get_int("PrVT") == 13]
    if len(smoke) != 1:
        raise ValueError(f"expected the climb to make one light model, found {len(smoke)}")
    set_i(smoke[0], "bEnb", 0)
    # The heights: the climb's (0 to 150) and the burst's (150 to 155): each key's value is its third float.
    for emitter in emitters:
        axes = [a for a in emitter.find("Pos").children if a.tag == "Y"]
        if len(axes) != 1:
            raise ValueError("expected each emitter to move on Y alone")
        for keys in axes[0].find_all("Keys"):
            raw = bytearray(keys.data)
            for j in range(0, len(raw), 16):
                time, kind, a, b, value = struct.unpack_from("<hhfff", raw, j)
                struct.pack_into("<hhfff", raw, j, time, kind, a, b, value * CLIMB)
            keys.data = bytes(raw)
    return root


def check(root, source, name, work):
    """The game file's own problems allowed (its Modl[1] has no VDrw/VIdx), nothing new; it reads back the same."""
    known = set(hard_checks(A.load(str(source)), name))
    new = [e for e in hard_checks(root, name) if e not in known]
    if new:
        raise ValueError(f"{name}: {new}")
    data = A.serialize(root)
    (work / name).write_bytes(data)
    if A.serialize(A.load(str(work / name))) != data:
        raise ValueError(f"{name}: round trip differs")
    assert not any(e.find("SdNm") is not None for e in root.find_all("Emit")), "no sound emitter"
    tops = [struct.unpack_from("<hhfff", k.data, len(k.data) - 16)[4]
            for e in root.find_all("Emit") for a in e.find("Pos").children if a.tag == "Y" for k in a.find_all("Keys")]
    assert abs(tops[0] - 150 * CLIMB) < 1e-3, f"the climb tops at {tops[0]}"
    return data


def main():
    parser = argparse.ArgumentParser(description=__doc__.split("\n")[0])
    parser.add_argument("source_avfx", type=Path)
    parser.add_argument("--work", type=Path, required=True)
    args = parser.parse_args()
    args.work.mkdir(parents=True, exist_ok=True)
    OUT.mkdir(parents=True, exist_ok=True)
    SOUNDS.mkdir(parents=True, exist_ok=True)
    for old in OUT.glob("*.gz"):
        if old.name.startswith(("stage_firework_", "firework_", "stage_countdown_", "countdown_")):
            old.unlink()

    for old in SOUNDS.glob("*.gz"):
        old.unlink()

    listed = json.loads(LIST.read_text(encoding="utf-8"))["files"] if LIST.exists() else {}
    listed = {k: v for k, v in listed.items() if "firework" not in k and "countdown" not in k}
    report = []

    # The effect: one file (both cues play from the deck), its name its content's hash.
    root = effect(args.source_avfx)
    avfx_name = f"stage_firework_{hashlib.sha256(A.serialize(root)).hexdigest()[:12]}.avfx"
    data = check(root, args.source_avfx, avfx_name, args.work)
    (OUT / f"{avfx_name}.gz").write_bytes(gzip.compress(data, 9, mtime=0))
    listed[f"vfx/gridstage/{avfx_name}"] = avfx_name
    report.append(f"effect: vfx/gridstage/{avfx_name}")

    cues = [mix(variant) for variant in VARIANTS]
    volley = write_sound(volley_mix(cues), args.work, "stage_volley")
    report.append(f"stage_volley.wav: {len(volley) / OUT_RATE:.2f} s, peak {20 * np.log10(np.abs(volley).max()):.1f} "
                  f"dBFS, bursts from {BURST / FPS:.2f} s, every {GAP} s")
    countdown = write_sound(countdown_mix(), args.work, "stage_countdown")
    report.append(f"stage_countdown.wav: {len(countdown) / OUT_RATE:.2f} s, peak "
                  f"{20 * np.log10(np.abs(countdown).max()):.1f} dBFS, the long beep at {COUNT_FROM} s")

    LIST.write_text(json.dumps({"from": "tools/FireworkSound/build_firework_sound.py", "files": listed}, indent=2)
                    + "\n", encoding="utf-8")
    print("\n".join(report))
    print("Sources:", *(f"  {n}: {s[1]} ({s[2]})" for n, s in SOURCES.items()), sep="\n")


if __name__ == "__main__":
    main()
