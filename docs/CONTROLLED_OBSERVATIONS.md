# Fixed observation windows and reusable motion history

This is an opt-in research mode for issues 2 and 3 in the pilot audit. The original
distance-triggered AutoTrial, CLI and event-selected exports keep their original behavior.
This mode is additive and does not fix population-generator/AutoTrial integration.

## Scope

1. Record from a declared origin after a fixed readiness warmup, not encounter distance.
2. Declare a decision time `t` and history length `H`. Export only actual samples in
   `[t-H,t]`; never find the closest approach or insert future event frames.
3. Replay the saved robot, camera and person samples at their original timestamps.
   This is saved-history playback, not another ROS/physics rollout with the same seed.
4. Read back and audit actual poses, camera projection, actor census, exposed hierarchy
   poses/active states and supported optimized-Animator states against the reference.
5. Write only clean images, a final still and neutral timing metadata into `stimulus/`.
   Raw state, config, actor/intervention labels and QA remain outside that package.

The supported actor set is the current AutoTrial robot/camera, primary person and up to
two extra people. A unified registry for arbitrary generated groups remains separate work.

## Prerequisites

- Use this worktree and Unity **2022.3.40f1**, matching ProjectVersion.txt. Do not open
  the extended project with the locally installed 2020 Editor.
- Start the existing Outdoor ROS backend and TCP bridge first. This launcher does not
  require Docker, install packages, change planner parameters or bring ROS up/down.
- Close any Unity Editor already using this worktree before batch capture.
- Python 3.8+ for the tools; no third-party Python packages are needed for these tools.
- Supply a resolved AutoTrial config. `tools/examples/controlled_trial.json` is a starting
  example based on the existing Outdoor corridor, **not a visually validated stimulus**.

## Record the reference (PowerShell)

Run from `D:\SEAN-SOCIAL-REASONING-controlled`. Replace the Unity path with an installed
2022.3.40f1 Editor. The example WSL IP must be rechecked after restarting WSL.

```powershell
python tools/run_controlled_trial.py `
  --unity "C:\Program Files\Unity\Hub\Editor\2022.3.40f1\Editor\Unity.exe" `
  --config tools/examples/controlled_trial.json `
  --out "D:\sean-controlled-output\reference-001" `
  --ros-host 192.168.120.158 `
  --decision-time 6 --history-seconds 5 --start-delay 2 `
  --sample-hz 4
```

Add `--dry-run` to inspect the fully resolved config and launch command without writing
or starting Unity. `--windowed` removes batchmode if capture requires a visible window.
The launcher never passes `-quit` or `-nographics`: capture owns process exit and needs rendering.

The fixed clock origin is **after AutoTrial readiness and this mode's warmup**, not Unity
process launch and not ROS wall time. People are released when controlled initialization
starts. A fixed warmup alone does not reproduce initial states; use reference playback to
hold history constant across variants.

## Replay for a paired variant

Prepare a variant config (e.g. an intentional corridor-layout intervention), then run:

```powershell
python tools/run_controlled_trial.py `
  --unity "C:\Program Files\Unity\Hub\Editor\2022.3.40f1\Editor\Unity.exe" `
  --config tools/examples/controlled_trial.json `
  --out "D:\sean-controlled-output\variant-001" `
  --ros-host 192.168.120.158 `
  --reference-history "D:\sean-controlled-output\reference-001\controlled_history.json"
```

The decision/window default to the reference. Explicit mismatched values fail. Root
transforms and camera are reapplied before each saved frame is rendered; live controllers,
tasks, camera smoothing and actor-side scripts are disabled in playback. Physics bodies are
frozen for capture. The standalone capture exits afterward; it is not an interactive mode
that returns you to a live scene.

For an **intentional person appearance/pose intervention**, add:

```text
--root-only-actor person_01
```

This fixes that person's root motion/scale/active state but deliberately allows a different
hierarchy/locally running Animator. It **does not** guarantee equal limb geometry or animation
history. The exception is recorded in history and QA, and cannot apply to robot or camera.
A static or separately authored Animator may be used for the intervention; semantic reaction
scripts are disabled, so this flag is not an automatic new behavior timeline system.

By default hierarchy/name mismatches fail. Exposed transform rigs replay saved local poses;
optimized rigs replay supported Animator states, normalized times, layer weights and non-trigger
parameters. Optimized-rig transitions are rejected rather than silently approximated. Controller
names/states and Editor asset dependency fingerprints must match. Optimized rigs require
asset-backed controllers and Editor mode. Custom IK, procedural rendering, shader time, material changes and
untracked objects are not guaranteed by this implementation. State QA is not a pixel-equivalence
or visual-naturalness test. Review rendered frames independently, especially for optimized rigs.

## Outputs and checks

```text
<trial>/
  config.json
  unity.log
  controlled_frames.csv      # actual timestamps and image correspondence
  controlled_history.json    # roots, camera projection, hierarchy/animation state
  controlled_raw/*.jpg       # raw clean capture, retained
  controlled_qa.json         # internal provenance, coverage and pair audit
  stimulus/
    stimulus.json            # ordered frames and timestamps, no hidden state
    frames/*.jpg
    final.jpg
```

The new mode does not produce legacy `frames.csv`, meta.json or full-trial MP4s. The old
run_trial.py must not be used to postprocess these outputs: its legacy gates expect different
files. Use the new launcher or export/audit commands below.

```powershell
python tools/controlled_stimulus.py audit-pair `
  "D:\sean-controlled-output\reference-001\controlled_history.json" `
  "D:\sean-controlled-output\variant-001\controlled_history.json"

python tools/controlled_stimulus.py export `
  "D:\sean-controlled-output\variant-001" `
  "D:\sean-controlled-output\variant-001-export-v2" --sample-hz 4

python -m unittest discover -s tools -p test_controlled_stimulus.py -v
```

Replay exports require the exact reference file (SHA-256 provenance) and passing pair QA.
Missing files, drift, duplicate/nonfinite/future timestamps, inconsistent census, unsupported
optimized transitions or excessive capture gaps fail. The default allowed capture gap is
0.2 seconds; adjust `--max-gap` only as an explicit study-protocol choice.

Live capture timestamps need not land exactly on `t`. The last image is the last actual
sample **at or before t**, with actual time recorded; missing coverage beyond the configured
gap fails. Replay uses exactly the saved instants, so paired samples share actual timestamps.
This is not a promise that live ROS/physics can be sampled at an arbitrary exact sub-frame instant.

Requested export sample times use the latest available source frame at or before each
scheduled instant, never a future frame. Existing output directories are never replaced.
No interpretation, intention, min-distance outcome or seed is used to choose the window.

## Verification status

Python tests cover temporal leakage/coverage, path safety, provenance, actor/camera/root/pose
drift and declared interventions. The new C# component has an independent API compile check
using locally available Unity assemblies and minimal project-type stubs. This is **not** full
Unity 2022 project compilation or end-to-end ROS/render verification. Those remain required
once the matching Editor is installed. No new scene or model calls are made by tests.
