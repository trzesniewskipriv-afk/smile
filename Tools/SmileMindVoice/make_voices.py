#!/usr/bin/env python3
"""
make_voices.py - records every sentence the Smile robots can say, in four robot voices.

It reads the sentences straight out of Assets/SmileMind/Runtime/MindVoice.cs (everything between the
"// <speech>" and "// </speech>" lines), speaks them with the free eSpeak NG speech engine, runs each voice
through a small "robot" effect and writes, per voice:

    Assets/SmileMind/Resources/SmileMindSpeech/voiceN_0.ogg, voiceN_1.ogg, ...   the recordings, packed
    Assets/SmileMind/Resources/SmileMindSpeech/voiceN_index.bytes                where each sentence starts

Run it again whenever a sentence in MindVoice.cs was changed, added or removed:

    pip install kokoro-onnx numpy scipy soundfile
    download kokoro-v1.0.onnx and voices-v1.0.bin from
    https://github.com/thewh1teagle/kokoro-onnx/releases/tag/model-files-v1.0 into Tools/SmileMindVoice/models/
    python Tools/SmileMindVoice/make_voices.py            (from the project folder)

Since Dec 15 2026 the voices are spoken by Kokoro (a natural-sounding neural speech engine, Apache 2.0) and get
only a LIGHT robot touch, so the robots sound like people talking through a small tin speaker instead of a 1980s
speak-and-spell. The old eSpeak voices can still be made: set engine="espeak" on a voice (and pip install
espeakng-loader). The old settings are kept below as OLD_ESPEAK_VOICES.

A sentence with a number in it ("Unit {u} needs a break") is recorded in pieces ("Unit" / "needs a break") and the
numbers 0-100 are recorded once; the game glues them together. The cutting rules here must stay the same as in
Assets/SmileMind/Runtime/MindSpeech.cs (Segments / AddText / NumberHash).
"""
import argparse
import ctypes
import os
import re
import struct
import sys

import numpy as np
from scipy import signal

TOKENS = "uotbrpd"
GAP = 0.25            # silence between two recordings in a packed file (s)
CHUNK_SECONDS = 120   # a packed file is about this long
MAX_NUMBER = 100

# name, engine, voice, speed, effect settings. The robot touch is kept small on purpose:
#   ring  = (Hz, depth)   a faint electric buzz (depth 0.3+ = full classic robot)
#   comb  = (s, gain)     a short metallic ring, like a tin-can speaker (gain 0.4+ = very tinny)
#   echo  = (s, gain)     a soft echo;  chorus = a second wobbling copy (dreamy)
#   band  = (low, high)   the speaker's frequency range in Hz
VOICES = [
    dict(name="classic", engine="kokoro", voice="am_michael", speed=1.0,  ring=(60.0, 0.07),  comb=(0.0046, 0.16), echo=None, chorus=0.0, band=(110.0, 7500.0)),
    dict(name="bright",  engine="kokoro", voice="af_heart",   speed=1.05, ring=(115.0, 0.05), comb=(0.0026, 0.14), echo=None, chorus=0.0, band=(130.0, 8000.0)),
    dict(name="deep",    engine="kokoro", voice="am_onyx",    speed=0.95, ring=(42.0, 0.09),  comb=(0.0072, 0.18), echo=None, chorus=0.0, band=(80.0, 7000.0)),
    dict(name="soft",    engine="kokoro", voice="af_nicole",  speed=1.1 , ring=None,          comb=(0.0034, 0.10), echo=(0.105, 0.12), chorus=0.15, band=(110.0, 8000.0)),
]

# the voices as they were before Dec 15 2026 (eSpeak, heavy robot effect). eSpeak settings: speed in words/min,
# pitch 0-99, pitch range 0-99. To go back: VOICES = OLD_ESPEAK_VOICES
OLD_ESPEAK_VOICES = [
    dict(name="classic", engine="espeak", voice="en-us+m3", rate=168, pitch=42, range=18, ring=(62.0, 0.32), comb=(0.0046, 0.42), echo=None, chorus=0.0),
    dict(name="bright",  engine="espeak", voice="en-us+f3", rate=178, pitch=62, range=34, ring=(118.0, 0.22), comb=(0.0026, 0.36), echo=None, chorus=0.0),
    dict(name="deep",    engine="espeak", voice="en-us+m7", rate=154, pitch=24, range=12, ring=(41.0, 0.40), comb=(0.0072, 0.46), echo=None, chorus=0.0),
    dict(name="soft",    engine="espeak", voice="en+f4", rate=150, pitch=50, range=45, ring=None, comb=(0.0034, 0.25), echo=(0.105, 0.22), chorus=0.35),
]

# how to say a few things Kokoro would read oddly
KOKORO_SAY_AS = [
    (r"\bShh\b", "Shhh"),
    (r"\bHmm\b", "Hmmm"),
    (r"\bHm\b", "Hmmm"),
    (r"\bMmm\b", "Mmmm"),
]

# how to say a few things eSpeak would spell out letter by letter ([[...]] = eSpeak phonemes)
SAY_AS = [
    (r"\bShh\b", "[[S::::]]"),
    (r"\bHmph\b", "humph"),
    (r"\bHmm\b", "hmmm"),
    (r"\bHm\b", "hmmm"),
    (r"\bMmm\b", "[[m::::]]"),
]


# ----------------------------------------------------------------------------- the sentences
def read_templates(cs_path):
    src = open(cs_path, encoding="utf-8").read()
    m = re.search(r"// <speech>(.*?)// </speech>", src, re.S)
    if not m:
        sys.exit("No // <speech> ... // </speech> block in " + cs_path)
    out = []
    for lit in re.findall(r'"((?:[^"\\]|\\.)*)"', m.group(1)):
        text = lit.replace('\\"', '"').replace("\\\\", "\\")
        if any(ord(c) > 126 or ord(c) < 32 for c in text):
            sys.exit("Only plain English letters please (no accents, no emoji): " + text)
        if text not in out:
            out.append(text)
    return out


def is_token(t, i):
    return t[i] == "{" and i + 2 < len(t) and t[i + 2] == "}" and t[i + 1] in TOKENS


def pieces(template):
    """The spoken pieces of a sentence, cut exactly like MindSpeech.Segments does."""
    out, start, i = [], 0, 0
    while i <= len(template):
        end = i == len(template)
        if not end and not is_token(template, i):
            i += 1
            continue
        seg = template[start:i]
        a, b = 0, len(seg)
        while a < b and (seg[a].isspace() or seg[a] in ".,!?;:"):
            a += 1
        while b > a and seg[b - 1].isspace():
            b -= 1
        seg = seg[a:b]
        if any(c.isalnum() for c in seg):
            out.append(seg)
        if end:
            break
        i += 3
        start = i
    return out


def fnv1a(text):
    h = 2166136261
    for c in text.encode("ascii"):
        h ^= c
        h = (h * 16777619) & 0xFFFFFFFF
    return h


# ----------------------------------------------------------------------------- eSpeak
class Espeak:
    def __init__(self):
        import espeakng_loader
        self.lib = ctypes.CDLL(espeakng_loader.get_library_path())
        self.lib.espeak_Initialize.restype = ctypes.c_int
        self.rate = self.lib.espeak_Initialize(1, 0, espeakng_loader.get_data_path().encode(), 0)   # 1 = hand the sound back
        if self.rate <= 0:
            sys.exit("eSpeak NG did not start")
        self.buf = []
        cb_type = ctypes.CFUNCTYPE(ctypes.c_int, ctypes.POINTER(ctypes.c_short), ctypes.c_int, ctypes.c_void_p)

        def cb(wav, n, events):
            if wav and n > 0:
                self.buf.append(np.ctypeslib.as_array(wav, shape=(n,)).copy())
            return 0
        self.cb = cb_type(cb)
        self.lib.espeak_SetSynthCallback(self.cb)

    def voice(self, v):
        if self.lib.espeak_SetVoiceByName(v["voice"].encode()) != 0:
            print("  (voice %s not found, using plain en-us)" % v["voice"])
            self.lib.espeak_SetVoiceByName(b"en-us")
        self.lib.espeak_SetParameter(1, v["rate"], 0)    # speed
        self.lib.espeak_SetParameter(3, v["pitch"], 0)   # pitch
        self.lib.espeak_SetParameter(4, v["range"], 0)   # how much the pitch moves (low = monotone robot)

    def say(self, text):
        for pattern, repl in SAY_AS:
            text = re.sub(pattern, repl, text)
        self.buf.clear()
        data = text.encode("utf-8")
        self.lib.espeak_Synth(data, len(data) + 1, 0, 0, 0, 0x1 | 0x100, None, None)   # UTF-8 text, [[phonemes]] allowed
        self.lib.espeak_Synchronize()
        if not self.buf:
            return np.zeros(0, np.float32)
        return np.concatenate(self.buf).astype(np.float32) / 32768.0


# ----------------------------------------------------------------------------- Kokoro
class Kokoro:
    rate = 24000

    def __init__(self, models):
        from kokoro_onnx import Kokoro as K
        onnx, voices = os.path.join(models, "kokoro-v1.0.onnx"), os.path.join(models, "voices-v1.0.bin")
        if not (os.path.exists(onnx) and os.path.exists(voices)):
            sys.exit("Kokoro model files missing: put kokoro-v1.0.onnx and voices-v1.0.bin in " + models)
        self.k = K(onnx, voices)
        self.v = None

    def voice(self, v):
        self.v = v

    def say(self, text):
        for pattern, repl in KOKORO_SAY_AS:
            text = re.sub(pattern, repl, text)
        s, r = self.k.create(text, voice=self.v["voice"], speed=self.v.get("speed", 1.0), lang="en-us")
        s = np.asarray(s, np.float32)
        if r != self.rate:
            s = signal.resample_poly(s, self.rate, r).astype(np.float32)
        return s


# ----------------------------------------------------------------------------- the robot effect
def trim(x, rate):
    if len(x) == 0:
        return x
    level = np.abs(x)
    loud = np.nonzero(level > max(0.004, level.max() * 0.02))[0]
    if len(loud) == 0:
        return x[:0]
    pad = int(0.012 * rate)
    return x[max(0, loud[0] - pad):min(len(x), loud[-1] + pad)]


def robotize(x, rate, v):
    if len(x) == 0:
        return x
    tail = int(0.12 * rate) if v["echo"] else int(0.03 * rate)
    x = np.concatenate([x, np.zeros(tail, np.float32)])
    t = np.arange(len(x)) / rate
    y = x.astype(np.float64)
    if v["chorus"] > 0:                               # two slightly wobbling copies: a dreamy, far-away voice
        d = (0.012 + 0.004 * np.sin(2 * np.pi * 0.9 * t)) * rate
        idx = np.clip(np.arange(len(y)) - d, 0, len(y) - 1)
        y = y + v["chorus"] * np.interp(idx, np.arange(len(y)), y)
    if v["ring"]:                                     # the classic robot buzz
        f, depth = v["ring"]
        y = y * ((1.0 - depth) + depth * np.sin(2 * np.pi * f * t))
    if v["comb"]:                                     # a short metallic ring, like talking through a tin can
        delay, g = v["comb"]
        n = max(1, int(delay * rate))
        a = np.zeros(n + 1)
        a[0], a[n] = 1.0, -g
        y = signal.lfilter([1.0 - g * 0.5], a, y)
    if v["echo"]:
        delay, g = v["echo"]
        n = int(delay * rate)
        e = np.zeros(len(y))
        e[n:] = y[:-n] * g
        y = y + e
    lo, hi = v.get("band", (140.0, 6500.0))
    sos = signal.butter(2, [lo, hi], btype="bandpass", fs=rate, output="sos")   # a small speaker
    y = signal.sosfilt(sos, y)
    fade = int(0.006 * rate)
    if len(y) > fade * 2:
        ramp = np.linspace(0.0, 1.0, fade)
        y[:fade] *= ramp
        y[-fade:] *= ramp[::-1]
    return y.astype(np.float32)


# ----------------------------------------------------------------------------- writing
def write_ogg(path, x, rate):
    import soundfile as sf
    with sf.SoundFile(path, "w", samplerate=rate, channels=1, format="OGG", subtype="VORBIS") as f:
        step = rate * 5                               # in small blocks: some libsndfile versions choke on one huge write
        for i in range(0, len(x), step):
            f.write(x[i:i + step])


def main():
    here = os.path.dirname(os.path.abspath(__file__))
    project = os.path.abspath(os.path.join(here, "..", ".."))
    ap = argparse.ArgumentParser(description=__doc__, formatter_class=argparse.RawDescriptionHelpFormatter)
    ap.add_argument("--source", default=os.path.join(project, "Assets", "SmileMind", "Runtime", "MindVoice.cs"))
    ap.add_argument("--out", default=os.path.join(project, "Assets", "SmileMind", "Resources", "SmileMindSpeech"))
    ap.add_argument("--list", default=os.path.join(here, "lines.txt"), help="a plain list of everything that was recorded")
    ap.add_argument("--models", default=os.path.join(here, "models"), help="folder with the Kokoro model files")
    args = ap.parse_args()

    templates = read_templates(args.source)
    phrases = []
    for t in templates:
        for p in pieces(t):
            if p not in phrases:
                phrases.append(p)
    items = [(p, p) for p in phrases] + [("#%d" % n, str(n)) for n in range(MAX_NUMBER + 1)]   # (name, spoken text)
    hashes = {}
    for key, _ in items:
        h = fnv1a(key)
        if h in hashes:
            sys.exit("Two sentences got the same name (%s / %s): change one of them a little." % (hashes[h], key))
        hashes[h] = key
    print("%d sentences -> %d spoken pieces + %d numbers" % (len(templates), len(phrases), MAX_NUMBER + 1))

    os.makedirs(args.out, exist_ok=True)
    for name in os.listdir(args.out):                 # old recordings go, their .meta files stay (Unity keeps its links)
        if re.fullmatch(r"voice\d+_(\d+\.ogg|index\.bytes)", name):
            os.remove(os.path.join(args.out, name))

    engines = {}

    def engine_for(v):
        kind = v.get("engine", "espeak")
        if kind not in engines:
            engines[kind] = Kokoro(args.models) if kind == "kokoro" else Espeak()
        return engines[kind]
    for vi, v in enumerate(VOICES):
        engine = engine_for(v)
        rate = engine.rate
        gap = np.zeros(int(GAP * rate), np.float32)
        engine.voice(v)
        clips = [robotize(trim(engine.say(text), rate), rate, v) for _, text in items]
        # one loudness for the whole voice, so the pieces of a sentence match
        voiced = np.concatenate([c for c in clips if len(c)])
        gain = 0.11 / max(1e-6, float(np.sqrt(np.mean(voiced.astype(np.float64) ** 2))))
        chunks, entries, cur, pos = [], [], [gap.copy()], len(gap)
        for (key, _), c in zip(items, clips):
            if len(c) == 0:
                print("  ! nothing recorded for: " + key)
                continue
            c = np.tanh(c * gain * 1.2) / 1.2         # loud, but never clipping
            if pos > CHUNK_SECONDS * rate:
                chunks.append(np.concatenate(cur))
                cur, pos = [gap.copy()], len(gap)
            entries.append((fnv1a(key), len(chunks), pos, len(c)))
            cur += [c.astype(np.float32), gap]
            pos += len(c) + len(gap)
        chunks.append(np.concatenate(cur))
        for ci, data in enumerate(chunks):
            write_ogg(os.path.join(args.out, "voice%d_%d.ogg" % (vi, ci)), data, rate)
        with open(os.path.join(args.out, "voice%d_index.bytes" % vi), "wb") as f:
            f.write(b"SMV1" + struct.pack("<iii", rate, len(chunks), len(entries)))
            for h, chunk, start, length in entries:
                f.write(struct.pack("<Iiii", h, chunk, start, length))
        total = sum(len(d) for d in chunks) / rate
        print("voice %d (%s): %d recordings, %.1f minutes in %d files" % (vi, v["name"], len(entries), total / 60.0, len(chunks)))

    with open(args.list, "w", encoding="utf-8") as f:
        f.write("Everything the robots can say (made by make_voices.py from MindVoice.cs).\n\n")
        for t in templates:
            f.write(t + "\n")
    print("Done. Unity imports the new files by itself the next time its window gets the focus.")


if __name__ == "__main__":
    main()
