# Blender -> Unity pipeline (T02)

Blender **5.2.2 LTS**, Unity 6000.6.9f1. Sources stay in `Source/Blender/`; never put `.blend` in `Game/Assets/`.

## Export in 3 commands (Blender, via MCP `execute_blender_code`)
```python
S = '/Users/anton.podkletnov/Projects/PlantGame/Source/Blender/scripts/'
exec(open(S + 'export_fbx.py').read())          # also loads pipeline_common.py and validate_export.py
export_collections(['Plant_Bridge_01'])          # validates, then writes Source/Blender/exports/Plant_Bridge_01.fbx
```
Then copy into Unity from the sandbox shell: `python3 Source/Blender/scripts/sync_to_unity.py` (add `--dry` to preview).
Plants go to `Game/Assets/Art/Models/Plants/`, the player to `.../Characters/`. `Source/Blender/exports/` is git-ignored: the copies under `Game/Assets/Art/Models/` are what the repo keeps.
Each Blender call is a fresh Python namespace, so re-run the `exec` lines in every call.

## Pinned FBX settings (`pipeline_common.FBX_SETTINGS`)
| Setting | Value |
|---------|-------|
| `axis_forward` / `axis_up` | `Z` / `Y` (measured in Unity: `-Z` rotated models 180° about Y) |
| `apply_scale_options` | `FBX_SCALE_UNITS` (1 Blender unit = 1 m) |
| `bake_space_transform` | `True` |
| `global_scale` | `1.0` |
| `use_selection` | `True` (the exporter selects the collection) |
| `object_types` | `EMPTY`, `MESH` |
| `colors_type` | `LINEAR` (growth_t is data, no sRGB curve), `prioritize_active_color=False` |
| `mesh_smooth_type` / modifiers | `FACE` / applied (Unity reads the exported normals, so smooth faces and sharp edges set in Blender carry over) |
| `add_leaf_bones`, `bake_anim` | `False` |
Settings the running Blender does not know are dropped with a printed note, so upgrades do not crash the export.

## Rebuilding the plants
Every plant kind is rebuilt from its script (`build_all()` bakes its variants into `plants.blend` and saves it: 3 bridges, 3 beanstalks, 3 mushroom patches, 2 collectors, each with its own `STYLES` entry); all four kinds live in the one file. Beanstalks stay 11 m tall and every mushroom patch ends on the same last cap (5.03 m out, 3.6 m up), so any variant fits any gap.
```python
S = '/Users/anton.podkletnov/Projects/PlantGame/Source/Blender/scripts/'
for f in ('plants_bridge.py', 'plants_ladder.py', 'plants_platform.py', 'plants_collector.py'):
    ns = {'__name__': f}; exec(open(S + f).read(), ns); ns['build_all']()
exec(open(S + 'export_fbx.py').read())
export_collections(sorted(c.name for c in bpy.data.collections if c.name.startswith('Plant_')))
```
Then `sync_to_unity.py` and the four `PlantGame > Plants > ... Prefabs` menus. Rules the bakes follow:
- **Cards are two-sided.** `PlantGrow` culls back faces, so a leaf made of one layer of faces is invisible from behind. Leaf blades are joined with a flipped copy (`two_sided` in `plants_bridge.py`).
- **Shading:** `shade_by_angle` (smooth, sharp above 80 degrees). A tube needs five or more sides to shade round.
- **Beanstalk:** the steps are on Blender -Y (the side the player climbs, Unity -Z); foliage goes to the flanks and stays out of the climb column.
- **Beanstalk bark and steps:** the stalk profile is fluted (`RIDGES` 7, the sides alternate 12 % in and out) and winds up by `FIBRE_TWIST` (curve tilt); `bake_variant` marks the flute grooves sharp (`FIBRE_SHARP` 30 degrees), so the fibres read as crisp strips. The steps are thick oval leaf pads (8-sided outline, extruded with a *linked* offset vector: a constant offset on Extrude Mesh is ignored and the normal field extrudes 1 m) that unroll from the stalk like the leaves (`lf`). Steps sit every 2 x `RungSpacing` (about 1-1.2 m), leaves 1.12 and pods 1.05 per metre of height (2026-11-27: thinned from every `RungSpacing`, 1.6 and 1.5); variants are 6.5k-7.9k tris.
- **Bridge petals:** `rounded_petal` (a cupped two-sided hexagon teardrop, 8 tris) replaced the 3-sided cones; the bridges are 6.7k-9.3k tris.
- **Mushroom platform:** the node group only lays out the walkable caps; `build_patch` rebuilds the visible patch at bake time (stems routed round the other caps by `plan_stem`, cap shapes per variant in `CAPS`). `build_all` reports `stem_hits` (stem samples inside another cap or stem; keep it at 0) and the jump check; variants 02 and 05 report a 3.21-3.24 m hop against the 3.2 m limit (layout unchanged since T08; the old check measured after cutting a hole in the first cap).
- **Collector:** the `Reservoir` must stay inside the basin's outer wall at every fill; `WaterCollector.ApplyFill` widens it as it rises.
- **Vertex colour `growth_t`:** R growth, G part id, B sway weight, A flower opening (contract 5.3). A part that should bend in the breeze stores `swayw` with its root at the origin before it is instanced (`store_sway` in `plants_bridge.py`); anything without `swayw` stays still. Leave A at 1 unless the part is a flower with its centre in the UV maps. A leaf that should unroll stores its root in the UV maps and 1 + its unroll growth_t in `UVPivotY`.y (bridge / ladder: `lf` and the instance position on the instance domain; collector: per vertex); keep `UVPivotY`.y at 0 on everything else.
- **Bridge silhouettes:** `STYLES` gives each variant a leaf shape (`blade`, `broad`, `willow`, `clover`) and a flower shape (`FLOWERS`: `classic`, `daisy`, `cup`, `star`); `bake_variant` rebuilds the node group for its style, so a new style is a new entry in those tables. White and yellow flowers share their points on a rail, so each reads as one two-tone flower.
- **Mesh space:** Unity's mesh space is Blender (x, z, y) for the plants (measured from the bounds); data stored for the shader must use that order.

## Naming
- Meshes and collections `Type_Name_Variant`, e.g. `Plant_Bridge_03`, `Kit_Terrain_Flat_01`. Plant variants: `Plant_<Bridge|Ladder|Platform>_<01..03>`, `Plant_Collector_<01..02>`; one collection per variant, same name as its main mesh.
- Blender object names are unique per file, so helper objects carry the variant number: `Anchor_03`, `Tip_03`, `Land_03`, `CLIMB_03_<idx>`, `Reservoir_03`, `WaterMin_03`, `WaterMax_03`. The exporter strips the number for the export only (restored afterwards), so Unity sees the contract names `Anchor`, `Tip`, `Land`, `CLIMB_<idx>`, ...
- `COL_<NN>_<idx>` and `INTERACT_<NN>` keep their number (contract 5.3). Empties must be parented to the main mesh; the mesh pivot sits on `Anchor`.

## Validation (`validate_export.py`)
Checks: collection/mesh names, `growth_t` colour attribute (0..1 range), tri budget (<= 10000 per variant, `pipeline_common.MAX_TRIS`), `Anchor`/`Tip`, pivot on Anchor, `COL_*`, `CLIMB_*` for ladders, collector extras. `export_collections` stops on errors; call `print_report(name, 'plant')` to see them. Profile `'generic'` (kit pieces, tests) only checks scale.

### Parented hierarchies (characters, T31)
`bake_space_transform=True` breaks child objects (meshes under empties land rotated and offset in Unity). Character
collections export with `pipeline_common.CHAR_FBX_OVERRIDES` (`bake_space_transform=False`, `axis_forward='-Z'`) and
`ModelImportSettings` turns on `bakeAxisConversion` under `Art/Models/Characters/`. Measured with `Char_Player_01`: geometry
faces Unity +Z, left at -X, 1:1 scale; the FBX root empty keeps a ~90° X rotation, so code that rotates joints should work
in model space (see `PlayerAnimator`). Plants/kit pieces with nested parts should use the same overrides.

## Unity import (`Assets/Editor/ModelImportSettings.cs`)
Applied automatically on first import of any FBX under `Assets/Art/Models`: scale 1 with `useFileScale`, no material import, mesh compression off, Read/Write off, no tangents on `Plants/`, hierarchy preserved (empties kept), no animation/cameras/lights. Menu `PlantGame > Tools > Reapply Model Import Settings` re-applies after a preset change. `growth_t` is read with `mesh.colors[i].r`.

## Round-trip test (T02, done)
The axis / scale settings above were verified once with an asymmetric test object (`Test_Asym`). The fixture
(`t02_make_test_object.py`, `Test_Asym.fbx`, `Editor/PipelineRoundTripTest.cs`) was removed in the 2026-10-26 cleanup;
restore it from git history (commit before that date) if the export settings ever change.

## Status of the open questions
- **Verified in Blender (T02):** the exporter writes `Test_Asym.fbx`; the `_NN` stripping works and names are restored; validation passes on a plant skeleton.
- **Verified in Unity 6000.6.5f1 (Test_Asym round trip):** scale 1:1, no X mirror (arm +X, nub +Z) with `axis_forward='Z'`, `growth_t` readable from vertex colour R and drives the grow shader. 
- FBX is the default format; glTF only if vertex colours misbehave.

## Music (Stable Audio 3 via audio-studio-mcp)
All `music_*` clips in `Game/Assets/Audio/Music` are Stable Audio 3 loops made with
[audio-studio-mcp](https://github.com/kanaworksai-hue/audio-studio-mcp) (local, Apple Silicon / MLX, medium model,
Stability AI Community License). SFX and the `amb_*` beds are still synthesised by `docs/audio/make_audio.py`.
- **Install (done once):** `~/Projects/AudioStudio` holds the runtime (`runtime/`), the Hugging Face cache with the
  weights (`hf-cache/`, 7.4 GB) and every generated file (`outputs/`, each with a `.json` sidecar: prompt, seed, settings).
  The desktop app starts the server from `~/Library/Application Support/Claude/claude_desktop_config.json`
  (`audio-studio`: `uvx --python 3.11 audio-studio-mcp` with `HF_HUB_CACHE`, `AUDIO_STUDIO_HOME`,
  `AUDIO_STUDIO_OUTPUT_DIR`, `AUDIO_STUDIO_FFMPEG` pointing there); sessions started after that have the
  `mcp__audio-studio__*` tools (`generate_audio`, `edit_audio`, `process_audio`, `unload_models`; `generate_song` needs the
  optional YuE2 setup, not installed). Re-run setup: `uvx --python 3.11 audio-studio-mcp setup` with the same env vars.
- **Scripts:** `docs/audio/make_music_sa3.py` holds every prompt, BPM, seed, chosen take and loop window;
  `docs/audio/sa3_client.py` runs the same server over stdio, so the music rebuilds from a plain shell:
  `python3 make_music_sa3.py gen` (3 takes per track, ~65 s per track on an M3 Pro), `uv run --python 3.11 --with numpy
  --with soundfile --with librosa python make_music_sa3.py loops` (scores each take's best loop window),
  `python3 make_music_sa3.py build` (writes `<track>.ogg`, keeps the old clip's `.meta` so the GUID and every scene
  reference stay). Same seed = same audio on a Mac.
- **Loops:** each take is 150 s; the loop is a whole number of bars cut from its middle (start on a beat, 2-12 bars in,
  ending 12 s before the take does, so the model's intro and ending are skipped) and closed with a 2 s crossfade.
  Picked by seam similarity (log-mel + chroma) and no quiet dips inside the window, then checked on a spectrogram.
- **Level:** -16 LUFS integrated, true peak under -0.5 dBTP, stereo 44.1 kHz Ogg Vorbis (q 0.5, ~1.7 MB per track).
  Unity imports `music_*` without Force To Mono / Normalize (`MainSceneBuilder.SetupAudioImports`), so the exported level
  is what plays; the old synth tracks sat at -13 .. -17 LUFS after Unity's normalise, so the mix against SFX is unchanged.
- **Prompting:** English, one or two sentences, genre -> lead instruments -> supporting layers -> rhythm -> mood; BPM as
  a parameter; no vocal words. Keep the palette of the art bible (harp, pads, soft acoustic instruments) and give each
  level its own character. `make_music.py` (pure-python synth) is the model-free fallback; it refuses to run while
  the `.ogg` tracks are in place.
