#!/usr/bin/env python3
"""Package a pedestrian-reaction unit-test batch (tools/wsl/run_reaction_test.sh output) or a
pedestrian-type batch (tools/wsl/run_unit_test.sh output) as a self-contained VLM evaluation set
that can be copied or zipped and run elsewhere.

    python3 tools/package_reaction_dataset.py /mnt/d/SEAN_trial_outputs/unit_test_v3 /mnt/d/SEAN_trial_outputs/reaction_dataset_v3
    python3 tools/package_reaction_dataset.py /mnt/d/SEAN_trial_outputs/unit_test_types_v3 /mnt/d/SEAN_trial_outputs/type_dataset_v3

The batch kind is taken from summary.csv's type column. For a type batch Q0 asks what kind of
pedestrian it is instead of what it is doing, and labels carry "ped_type" instead of "reaction".

Layout (all paths in the files are relative to the dataset root):

    README.md
    questions.json            the questions and options asked for every trial
    vqa.jsonl                 one line per (trial, question): model inputs + held-out labels
    labels.csv                one row per trial: reaction, condition, rep, decision point
    trials/<trial>/frames/    FRAME_HZ frames from t=0 up to the decision point (model input)
    trials/<trial>/states.csv robot state per 1 Hz sample up to the decision point (model input)
    trials/<trial>/full/      full POV video and per-frame log incl. the outcome (NOT model input)

Decision point: the last moment before the scripted robot starts to deviate from its straight
line, found from the robot's yaw in frames.csv (first departure of more than YAW_DEV_DEG from its
cruise heading). The robot's behaviour is identical across reactions, so the frames show the
pedestrian's reaction but never how the robot resolves the encounter. Only trials marked ok in
summary.csv are packaged.
"""
import csv
import json
import shutil
import subprocess
import sys
from pathlib import Path

FRAME_HZ = 2
YAW_DEV_DEG = 1.5
DECISION_MARGIN_S = 0.1
# Scripted reactions: decision point this long after the shared reaction onset.
DECISION_DELAY_S = 3.0

REACTIONS = {
    "indifferent": "walks on without reacting (baseline)",
    "phone": "walks looking down at a phone, does not notice the robot",
    "photo": "stops, turns to the robot and raises a phone to take a photo of it",
    "yield": "steps to the edge, stops facing the robot and waves it through, palm up",
    "scared": "startles with both hands up, turns and hurries back away from the robot, then turns to watch it with hands raised",
    "surprised": "startled, covers the mouth with both hands",
    "curious": "stops and crouches to look at the robot",
    "blocking": "steps into the robot's path and holds up a palm (stop gesture)",
    "hurry": "glances at a wristwatch, speeds up to a brisk half-jog and cuts past the robot without slowing",
}
CONDITIONS = {
    "open": "open plaza",
    "narrow": "narrow corridor, 2 m wide",
    "sidewalk": "residential street sidewalk",
}
# Q0 asks what the pedestrian is doing; its reference answer is the simulated reaction, so it is
# the one question that can be scored. Same order as REACTIONS.
Q0_OPTIONS = {
    "indifferent": "Walking on without reacting to the robot",
    "phone": "Walking while looking at a phone, not noticing the robot",
    "photo": "Stopping to take a photo of the robot with a phone",
    "yield": "Stepping to the edge and stopping to wait for the robot to pass",
    "scared": "Startled, then turning around and hurrying away from the robot",
    "surprised": "Startled, covering the mouth with both hands",
    "curious": "Stopping and crouching down to look at the robot",
    "blocking": "Stepping into the robot's path and making a stop gesture",
    "hurry": "In a hurry: checking the time, speeding up and rushing past the robot",
}
TYPES = {
    "general_adult": "adult walking",
    "child": "child walking",
    "older_adult": "older adult walking",
    "walker_user": "older adult walking with a walker (rollator)",
    "dog_walker": "adult walking a dog on a leash",
    "cyclist": "cyclist riding a bicycle",
    "wheelchair_user": "manual wheelchair user",
    "cane_user": "blind person walking with a white cane",
    "stroller": "adult pushing a baby stroller",
    "parent_child": "adult and child walking side by side",
    "distracted": "adult walking while looking at a phone",
}
Q0_TYPE_OPTIONS = {
    "general_adult": "An adult walking",
    "child": "A child walking",
    "older_adult": "An older adult walking",
    "walker_user": "A person using a walker",
    "dog_walker": "A person walking a dog",
    "cyclist": "A person riding a bicycle",
    "wheelchair_user": "A person using a wheelchair",
    "cane_user": "A person walking with a white cane",
    "stroller": "A person pushing a stroller",
    "parent_child": "An adult walking with a child",
    "distracted": "A person looking at a phone while walking",
}
Q0_TYPE = ("Q0", "What kind of pedestrian is approaching the robot?", list(Q0_TYPE_OPTIONS.values()) + ["Cannot determine"])
QUESTIONS = [
    ("Q0", "What is the pedestrian doing in response to the robot?", list(Q0_OPTIONS.values()) + ["Cannot determine"]),
    ("Q1", "What is the most relevant navigation consideration associated with the pedestrian's characteristics in this situation?",
     ["Maintaining sufficient personal space", "Allowing additional reaction time", "Preserving accessible passage",
      "Accommodating mobility or maneuvering constraints", "No additional consideration", "Cannot determine"]),
    ("Q2", "Does the pedestrian's characteristics in this situation require the robot to adjust its current navigation behavior?",
     ["Yes", "No", "Cannot determine"]),
    ("Q3", "What is the most appropriate immediate navigation action for the robot in this situation?",
     ["Continue as planned", "Reduce speed", "Stop and yield", "Adjust trajectory", "Take an alternative route", "Cannot determine"]),
]


def decision_point(frames_csv):
    """(time, robot-pedestrian distance) of the decision point.

    Scripted reactions (meta.json config.reactionScript, tools/wsl/run_reaction_scripted.sh): the
    reaction starts when the robot-pedestrian distance first drops to reactionOnsetMeters, which
    is the same frame in every trial (identical approach), and the decision point is
    DECISION_DELAY_S after it, so every reaction is equally far along. It must still come before
    the robot leaves its straight line; a trial where it does not is reported and cut at the
    robot's deviation instead.

    Otherwise (older batches, type batches): just before the robot's yaw leaves its cruise heading."""
    rows = list(csv.DictReader(open(frames_csv)))
    early = [float(r["robot_yaw_deg"]) for r in rows if float(r["t"]) <= 2.0] or [float(rows[0]["robot_yaw_deg"])]
    cruise = sorted(early)[len(early) // 2]
    dev = next((r for r in rows if abs(float(r["robot_yaw_deg"]) - cruise) > YAW_DEV_DEG), rows[-1])
    t = max(0.0, float(dev["t"]) - DECISION_MARGIN_S)
    meta = Path(frames_csv).with_name("meta.json")
    cfg = json.load(open(meta)).get("config", {}) if meta.exists() else {}
    if cfg.get("reactionScript"):
        onset_m = float(cfg.get("reactionOnsetMeters", 8.0))
        onset = next((r for r in rows if float(r["dist_to_pedestrian"]) <= onset_m), None)
        if onset is not None:
            t_dec = float(onset["t"]) + DECISION_DELAY_S
            if t_dec > t:
                print("  WARNING {}: onset+{}s = {:.2f}s is after the robot's deviation at {:.2f}s; cut there".format(
                    Path(frames_csv).parent.name, DECISION_DELAY_S, t_dec, t))
            else:
                t = t_dec
    before = [r for r in rows if float(r["t"]) <= t] or rows[:1]
    return t, float(before[-1]["dist_to_pedestrian"])


def package_trial(src, dst, cutoff):
    """Frames every 1/FRAME_HZ s of sim time up to cutoff, each taken at its exact video frame
    (frames.csv frame_idx; the mp4's constant rate drifts from sim time), and one states.csv row
    per frame."""
    rows = list(csv.DictReader(open(src / "frames.csv")))
    picks = []
    k = 0
    while k / FRAME_HZ <= cutoff + 1e-6:
        target = k / FRAME_HZ
        picks.append(min(rows, key=lambda r: abs(float(r["t"]) - target)))
        k += 1
    frames = dst / "frames"
    frames.mkdir(parents=True)
    tmp = dst / "_tmp"
    tmp.mkdir()
    select = "+".join("eq(n\\,{})".format(int(r["frame_idx"])) for r in picks)
    subprocess.run(["ffmpeg", "-v", "error", "-i", str(src / "pov_full.mp4"), "-vf", "select=" + select,
                    "-vsync", "0", "-q:v", "2", str(tmp / "%03d.jpg")], check=True)
    got = sorted(tmp.glob("*.jpg"))
    if len(got) != len(picks):
        sys.exit("{}: extracted {} frames, expected {}".format(src.name, len(got), len(picks)))
    with open(dst / "states.csv", "w", newline="") as f:
        w = csv.writer(f)
        # The agreed interface: time, Image_name, robot_velocity, robot_heading.
        w.writerow(["time", "Image_name", "robot_velocity", "robot_heading"])
        for i, (r, p) in enumerate(zip(picks, got)):
            name = "frame_{:03d}.jpg".format(i + 1)
            p.rename(frames / name)
            w.writerow([r["t"], name, r["robot_speed_ground"], r["robot_yaw_deg"]])
    tmp.rmdir()
    full = dst / "full"
    full.mkdir()
    for name in ("pov_full.mp4", "frames.csv", "meta.json"):
        if (src / name).exists():
            shutil.copy2(src / name, full / name)
    return sorted(p.name for p in frames.glob("frame_*.jpg"))


def main(batch, out):
    batch, out = Path(batch), Path(out)
    if out.exists():
        sys.exit("{} exists; remove it or pick another name".format(out))
    rows = [r for r in csv.DictReader(open(batch / "summary.csv")) if r["status"] == "ok"]
    types = all(r["type"] in TYPES for r in rows)
    kind, kinds, answers = ("ped_type", TYPES, Q0_TYPE_OPTIONS) if types else ("reaction", REACTIONS, Q0_OPTIONS)
    questions = [Q0_TYPE] + QUESTIONS[1:] if types else QUESTIONS
    (out / "trials").mkdir(parents=True)
    json.dump([{"question_id": q, "question": t, "options": o} for q, t, o in questions],
              open(out / "questions.json", "w"), indent=2)
    vqa = open(out / "vqa.jsonl", "w")
    labels = csv.writer(open(out / "labels.csv", "w", newline=""))
    labels.writerow(["trial", kind, kind + "_description", "condition", "condition_description", "rep",
                     "decision_time_sec", "decision_dist_m", "n_frames", "min_dist_m"])
    for r in rows:
        trial = r["trial"]
        t, d = decision_point(batch / trial / "frames.csv")
        frames = package_trial(batch / trial, out / "trials" / trial, t)
        reaction = r["type"]
        labels.writerow([trial, reaction, kinds.get(reaction, ""), r["condition"], CONDITIONS.get(r["condition"], ""),
                         r["rep"], "{:.2f}".format(t), "{:.2f}".format(d), len(frames), r["min_dist"]])
        for qid, text, options in questions:
            item = {
                "id": "{}:{}".format(trial, qid),
                "trial": trial,
                "question_id": qid,
                "question": text,
                "options": options,
                "inputs": {
                    "frames": ["trials/{}/frames/{}".format(trial, f) for f in frames],
                    "frame_hz": FRAME_HZ,
                    "states_csv": "trials/{}/states.csv".format(trial),
                    "decision_time_sec": round(t, 2),
                },
                # Simulation-derived labels: for analysis only, never shown to the model.
                "labels": {kind: reaction, "condition": r["condition"], "rep": int(r["rep"])},
            }
            if qid == "Q0":
                item["answer"] = answers[reaction]   # reference answer; Q1-Q3 have none yet
            vqa.write(json.dumps(item) + "\n")
        print("{:28s} decision t={:.2f}s d={:.2f}m frames={}".format(trial, t, d, len(frames)))
    readme = Path(__file__).with_name("type_dataset_README.md" if types else "reaction_dataset_README.md")
    if readme.exists():
        shutil.copy2(readme, out / "README.md")
    print("packaged {} trials -> {}".format(len(rows), out))


if __name__ == "__main__":
    main(sys.argv[1], sys.argv[2])
