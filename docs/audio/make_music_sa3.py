#!/usr/bin/env python3
"""Overgrown music from Stable Audio 3 (audio-studio-mcp), replacing the pure-python tunes of make_music.py.

Every track is generated longer than it plays (so the model's intro and ending can be skipped), then a bar-aligned
window is cut out of the middle and closed into a seamless loop with a crossfade (process_audio loop). The win jingle is
the exception: it plays once, with a fade-out. Results are deterministic on Apple Silicon (same seed -> same audio).

Usage (from docs/audio):
  python3 make_music_sa3.py gen   [track ...]   generate CANDIDATES takes per track into ~/Projects/AudioStudio/outputs
  uv run --python 3.11 --with numpy --with soundfile --with librosa python make_music_sa3.py loops [track ...]
                                                score each take and print its best loop window (take / start / bars)
  python3 make_music_sa3.py build [track ...]   cut / loop / normalise the chosen take (TRACKS[..]["take"], "start",
                                                "bars") and write Game/Assets/Audio/Music/<track>.ogg (the old .wav's
                                                .meta is kept: same GUID)
Default track list: all. To swap a take: listen to og_<track>_<n>.wav, run `loops`, edit take / start / bars, `build`.
"""
import json, os, shutil, subprocess, sys
from sa3_client import Studio, STUDIO

OUT = os.path.join(STUDIO, "outputs")
MUSIC = os.path.abspath(os.path.join(os.path.dirname(__file__), "..", "..", "Game", "Assets", "Audio", "Music"))
CANDIDATES = 3          # takes per track (seeds seed, seed+1, ...)
LUFS = -16.0            # game BGM loudness (the old tunes sat at -13 .. -17 after Unity's normalise)
XFADE = 2.0             # loop crossfade, seconds (soft, no hard drum hits on the seam)
SKIP_BARS = 4           # bars skipped at the start of a take (the model's intro)

# name: prompt (<= ~45 words, no vocal words), bpm, generated length (s), loop bars, base seed, chosen take (1-based)
# and loop start (s; from `loops`).
# Palette (art bible): calm, airy, harp / pad, soft acoustic instruments; one character per level / theme.
TRACKS = {
    "music_menu": dict(bpm=80, gen=150, bars=32, seed=1100, take=1, start=18.750,
        prompt="Gentle fantasy title theme with a warm concert harp melody, soft airy string pad and a breathy wooden flute, "
               "light celesta sparkles, no drums, wistful and welcoming, like dawn over floating islands in the sky"),
    "music_gameplay": dict(bpm=100, gen=150, bars=48, seed=1200, take=2, start=19.800,       # level 1, random and seed-code levels
        prompt="Light cheerful acoustic adventure music with plucked harp and kalimba melody, soft marimba, warm round "
               "upright bass, gentle hand drum and shaker groove, airy pad, sunny and curious, relaxed exploration"),
    "music_autumn": dict(bpm=92, gen=150, bars=32, seed=1300, take=3, start=13.696,          # level 2 and autumn levels
        prompt="Warm autumn folk instrumental with fingerpicked nylon guitar and harp, mellow clarinet melody, soft cello, "
               "brushed frame drum, cosy and golden, a relaxed walk through falling leaves"),
    "music_rain": dict(bpm=80, gen=150, bars=40, seed=1400, take=3, start=14.250,            # level 3 and rain levels
        prompt="Soft rainy day ambient piece with gentle music box and kalimba notes like water drops, warm felt piano, "
               "misty string pad, no drums, peaceful and pretty, slightly melancholic"),
    "music_l4": dict(bpm=104, gen=150, bars=48, seed=1500, take=2, start=19.615,             # Skyfall (sunset)
        prompt="Soaring bright fantasy music with shimmering harp arpeggios, a lyrical flute melody, warm string ensemble "
               "swells, glockenspiel sparkles and a light tom pulse, uplifting sunset flight above the clouds"),
    "music_l5": dict(bpm=108, gen=150, bars=40, seed=1600, take=3, start=23.889,             # Stepping Stones
        prompt="Playful whimsical acoustic music with pizzicato strings and a hopping marimba melody, kalimba, light "
               "woodblock and shaker, bouncy upright bass, bright and cheerful, skipping across stepping stones"),
    "music_l6": dict(bpm=92, gen=150, bars=40, seed=1700, take=2, start=21.522,              # There and Back (sunrise)
        prompt="Hopeful sunrise acoustic music with warm piano and harp, a soft french horn melody, gentle strings and "
               "light shaker, optimistic and tender, the first light of morning"),
    "music_l7": dict(bpm=84, gen=150, bars=32, seed=1800, take=2, start=30.714,              # Snowed In (snow)
        prompt="Cosy winter fantasy music with celesta and glockenspiel melody, soft sleigh bells, warm harp and a gentle "
               "string pad, crisp and sparkling, quiet snowfall by a warm fire"),
    "music_l8": dict(bpm=116, gen=150, bars=56, seed=1903, take=3, start=17.069,             # Windy Summit (wind, spiral)
        prompt="Adventurous uplifting folk music with a driving fiddle melody, strummed acoustic guitar, harp runs, frame "
               "drum pulse and airy pads, wind swept mountain climb with rising energy"),
    "music_l9": dict(bpm=72, gen=150, bars=28, seed=2000, take=2, start=20.833,              # Into the Mist (fog)
        prompt="Dreamy ethereal ambient music with slow harp, glass harmonica, soft bowed strings and airy pads, distant "
               "bells, mysterious and floating, wandering through mist"),
    "music_l10": dict(bpm=112, gen=150, bars=48, seed=2100, take=2, start=19.286,            # Storm Season (rain + wind)
        prompt="Energetic stormy fantasy adventure music with an urgent harp ostinato, low strings and a tense cello "
               "melody, deep frame drums and soft timpani rolls, dramatic but hopeful"),
    "music_win": dict(bpm=96, gen=20, bars=0, seed=2200, take=2,               # plays once at the goal
        prompt="Short joyful fantasy victory fanfare with a bright harp glissando, warm french horns, strings and "
               "glockenspiel, triumphant and heartwarming, ending on a sustained major chord"),
}


def take_path(name, n): return os.path.join(OUT, f"og_{name}_{n}.wav")


def gen(studio, name):
    t = TRACKS[name]
    r = studio.call("generate_audio", prompt=t["prompt"], audio_type="music", duration_seconds=t["gen"], bpm=t["bpm"],
                    seed=t["seed"], variations=CANDIDATES, title=f"og_{name}",
                    original_idea="Overgrown: calm, airy fantasy music (harp / pad) for floating islands")
    r = json.loads(r) if isinstance(r, str) else r
    for i, c in enumerate(r["candidates"], 1):   # the server names candidates itself: rename to og_<name>_<n>.wav
        for ext in ("", ".json"):
            src = c["path"] + ext
            if os.path.exists(src) and src != take_path(name, i) + ext: shutil.move(src, take_path(name, i) + ext)
    print(f"{name}: {len(r['candidates'])} takes in {r.get('wall_seconds')} s")


def find_loops(names):
    """Score every take of each track and print the best loop window per take (needs numpy / soundfile / librosa:
    uv run --python 3.11 --with numpy --with soundfile --with librosa python make_music_sa3.py loops [track ...]).
    The window starts on any beat between 2 and 12 bars in, is a whole number of bars long (bars +/- 8, so the beat phase
    matches across the seam) and ends 12 s before the take does (the model's ending). Score = how different the audio is
    just after the loop end and just after the loop start (log-mel + chroma), plus a penalty for quiet dips (a break or
    an ending inside the loop). Copy the chosen take / start / bars into TRACKS."""
    import numpy as np, soundfile as sf, librosa
    for name in names:
        t = TRACKS[name]
        if not t["bars"]: continue
        beat = 60.0 / t["bpm"]; bar = 4 * beat
        for n in range(1, CANDIDATES + 1):
            p = take_path(name, n)
            if not os.path.exists(p): continue
            y, sr = sf.read(p, always_2d=True); mono = y.mean(1).astype(np.float32); dur = len(mono) / sr
            hop = 512; fps = sr / hop
            mel = librosa.power_to_db(librosa.feature.melspectrogram(y=mono, sr=sr, hop_length=hop, n_mels=48))
            chroma = librosa.feature.chroma_stft(y=mono, sr=sr, hop_length=hop)
            rms = librosa.feature.rms(y=mono, hop_length=hop)[0]; db = 20 * np.log10(rms + 1e-6)
            w = int(XFADE * fps)
            def feat(sec):
                i = int(sec * fps); return mel[:, i:i + w], chroma[:, i:i + w]
            best = None
            for sb in range(8, 49):                       # start beat (2..12 bars)
                s0 = sb * beat
                for nb in range(t["bars"] - 8, t["bars"] + 9, 4):
                    s1 = s0 + nb * bar
                    if s1 + XFADE > dur - 12: continue
                    ma, ca = feat(s0); mb, cb = feat(s1)
                    mel_d = float(np.mean(np.abs(ma - mb)))
                    cs = float(np.mean(np.sum(ca * cb, 0) / (np.linalg.norm(ca, axis=0) * np.linalg.norm(cb, axis=0) + 1e-9)))
                    seg = db[int(s0 * fps):int(s1 * fps)]
                    sec_db = seg[: len(seg) // int(fps) * int(fps)].reshape(-1, int(fps)).mean(1)
                    dips = int(np.sum(sec_db < np.median(sec_db) - 12))
                    score = mel_d + 10 * (1 - cs) + 2 * dips
                    if best is None or score < best[0]: best = (score, s0, nb, mel_d, cs, dips, float(np.median(sec_db)))
            sc, s0, nb, mel_d, cs, dips, med = best
            print(f"{name} take {n}: start={s0:.3f} bars={nb} ({nb * bar:.0f} s)  score={sc:.1f} mel={mel_d:.1f} chroma={cs:.2f} dips={dips} median={med:.1f} dB")


def build(studio, name):
    t = TRACKS[name]
    src = take_path(name, t["take"])
    bar = 240.0 / t["bpm"]
    if t["bars"]:   # loop: from `start`, `bars` long, plus the crossfade tail that process_audio folds into the head
        start = t.get("start", SKIP_BARS * bar)
        args = dict(start_seconds=start, end_seconds=start + t["bars"] * bar + XFADE, loop=True, loop_crossfade_ms=XFADE * 1000)
    else:           # one-shot: whole take, short fade-in guard and a fade-out
        args = dict(trim_silence=True, fade_in_ms=10, fade_out_ms=2500)
    r = studio.call("process_audio", input_audio=src, normalize="loudness", target_lufs=LUFS, peak_ceiling_db=-1.0,
                    format="ogg", sample_rate=44100, ogg_quality=0.5, title=f"og_{name}_final", **args)
    r = json.loads(r) if isinstance(r, str) else r
    out = r.get("path") or r.get("output") or os.path.join(OUT, f"og_{name}_final.ogg")
    dst = os.path.join(MUSIC, name + ".ogg")
    shutil.copyfile(out, dst)
    old = os.path.join(MUSIC, name + ".wav")
    if os.path.exists(old + ".meta") and not os.path.exists(dst + ".meta"): shutil.move(old + ".meta", dst + ".meta")
    if os.path.exists(old): os.remove(old)
    print(f"{name}: take {t['take']} -> {os.path.relpath(dst)}  ({r.get('seconds')} s, {r.get('output_lufs')} LUFS)")


if __name__ == "__main__":
    if len(sys.argv) < 2 or sys.argv[1] not in ("gen", "loops", "build"): sys.exit(__doc__)
    names = sys.argv[2:] or list(TRACKS)
    if sys.argv[1] == "loops": find_loops(names); sys.exit()
    studio = Studio()
    try:
        for n in names: (gen if sys.argv[1] == "gen" else build)(studio, n)
    finally:
        studio.close()
