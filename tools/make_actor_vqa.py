#!/usr/bin/env python3
"""Build the Actor Reasoning VQA file for a unit-test batch (tools/wsl/run_unit_test.sh output).

    python3 tools/make_actor_vqa.py /mnt/d/SEAN_trial_outputs/unit_test_actor

Writes <batch>/actor_vqa.jsonl: one line per (trial, question), Q1-Q3 worded as in the paper's
Actor Reasoning table, with the trial's VLM inputs (FRAME_HZ frames cut from the clean
pov_full.mp4 into <trial>/actor_frames/, up to the decision point; states.csv) and the
simulation-derived labels (pedestrian type, spatial condition, repetition) kept separate from the
questions so they can be withheld from the model. Only trials marked ok in summary.csv are used.

Decision point: the frames end when the robot-pedestrian distance first drops to DECISION_DIST_M
(~4 s before contact at the ~1.4 m/s closing speed of the scripted-robot runs), so neither annotators nor the model see how the
robot actually resolved the encounter (the plan's Q3 note). A fixed distance rather than "closest
approach minus a lead" keeps the cue comparable across types: some encounters (a wheelchair in the
corridor) stall for many seconds near contact, and a time offset from the closest point would then
show the robot's whole negotiation.
"""
import csv
import json
import shutil
import subprocess
import sys
from pathlib import Path

DECISION_DIST_M = 6.0
# Scripted-robot clips start at 12 m and reach the decision point ~4 s later, so the 1 Hz
# vlm_eval/frames would leave only ~5 images; frames are cut from the video at this rate instead.
FRAME_HZ = 2

QUESTIONS = [
    ("Q1", "What is the most relevant navigation consideration associated with Person X's characteristics in this situation?",
     ["Maintaining sufficient personal space", "Allowing additional reaction time", "Preserving accessible passage",
      "Accommodating mobility or maneuvering constraints", "No additional consideration", "Cannot determine"]),
    ("Q2", "Does Person X's characteristics in this situation require the robot to adjust its current navigation behavior?",
     ["Yes", "No", "Cannot determine"]),
    ("Q3", "What is the most appropriate immediate navigation action for the robot in this situation?",
     ["Continue as planned", "Reduce speed", "Stop and yield", "Adjust trajectory", "Take an alternative route", "Cannot determine"]),
]


def decision_frames(trial_dir):
    """FRAME_HZ frames from t=0 up to the first time the robot-pedestrian distance is <= DECISION_DIST_M."""
    rows = list(csv.DictReader(open(trial_dir / "frames.csv")))
    if not rows:
        return [], None
    # frames.csv is the full-rate (15 Hz) capture log, so the cutoff is exact to one capture frame.
    near = next((r for r in rows if float(r["dist_to_pedestrian"]) <= DECISION_DIST_M), rows[-1])
    cutoff = float(near["t"])
    out = trial_dir / "actor_frames"
    shutil.rmtree(out, ignore_errors=True)
    out.mkdir()
    subprocess.run(["ffmpeg", "-v", "error", "-i", str(trial_dir / "pov_full.mp4"), "-t", "{:.3f}".format(cutoff + 1e-3),
                    "-vf", "fps={}".format(FRAME_HZ), str(out / "frame_%03d.jpg")], check=True)
    return sorted(p.name for p in out.glob("frame_*.jpg")), cutoff


def main(batch):
    batch = Path(batch)
    rows = [r for r in csv.DictReader(open(batch / "summary.csv")) if r["status"] == "ok"]
    out = open(batch / "actor_vqa.jsonl", "w")
    n = 0
    for r in rows:
        trial_dir = batch / r["trial"]
        frames, cutoff = decision_frames(trial_dir)
        for qid, text, options in QUESTIONS:
            out.write(json.dumps({
                "id": "{}:{}".format(r["trial"], qid),
                "capability": "actor_reasoning",
                "question_id": qid,
                "question": text.replace("Person X", "the pedestrian"),
                "options": options,
                "inputs": {
                    "frames": [str(trial_dir / "actor_frames" / f) for f in frames],
                    "frame_hz": FRAME_HZ,
                    "states_csv": str(trial_dir / "vlm_eval" / "states.csv"),
                    "decision_time_sec": cutoff,
                },
                # Simulation-derived labels: for analysis only, never shown to the model.
                "labels": {"pedestrian_type": r["type"], "appearance": r["appearance"],
                           "condition": r["condition"], "rep": int(r["rep"])},
            }) + "\n")
            n += 1
    print("wrote {} questions for {} trials -> {}".format(n, len(rows), batch / "actor_vqa.jsonl"))


if __name__ == "__main__":
    main(sys.argv[1] if len(sys.argv) > 1 else "/mnt/d/SEAN_trial_outputs/unit_test_actor")
