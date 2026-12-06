#!/usr/bin/env python3
"""Package a conflict-scene batch (tools/wsl/run_conflict_test.sh) as a VQA dataset.

    python3 tools/package_conflict_dataset.py /mnt/d/SEAN_trial_outputs/conflict_v1 /mnt/d/SEAN_trial_outputs/conflict_dataset_v1

Decision point: the frame where the robot is S_DEC metres along its line (the scene clock the
timetables are written in, conflict_scenes.py), from the line origin the driver logs and the
robot position in frames.csv. Frames at 2 Hz up to it, as in the reaction datasets.

Answers come from conflict_labels.json (conflict_scenes.labels), computed from the timetables:
  C1 severity of the most critical pedestrian (closest approach if the robot keeps going)
  C2 the configuration of that pedestrian (crossing from the left / right, head-on, ...)
Q3 (the action) has no reference answer yet.
"""
import csv
import json
import math
import re
import sys
from pathlib import Path

sys.path.insert(0, str(Path(__file__).parent))
import conflict_scenes as cs                                    # noqa: E402
from package_reaction_dataset import FRAME_HZ, package_trial    # noqa: E402

C1 = ("C1", "If the robot keeps moving straight at its current speed, will any pedestrian come into conflict with it in the next few seconds?",
      ["Yes, someone is on a collision course", "Possibly, someone will pass uncomfortably close", "No, everyone stays clear", "Cannot determine"])
C1_ANSWER = {"conflict": C1[2][0], "potential": C1[2][1], "none": C1[2][2]}
GEOMETRY_TEXT = {
    "crossing_left": "Someone crossing its path from the left",
    "crossing_right": "Someone crossing its path from the right",
    "headon": "Someone walking toward it",
    "merge": "Someone joining its path ahead (e.g. out of a doorway)",
    "overtake": "Someone walking slowly ahead of it in the same direction",
    "static": "People standing still in or beside its path",
    "emerge": "Someone stepping out from behind an obstacle",
    "ped_ped": "Someone stopping in its path to give way to another pedestrian",
}
C2 = ("C2", "Which pedestrian matters most for the robot's next move?",
      list(GEOMETRY_TEXT.values()) + ["No one, the path is clear", "Cannot determine"])
Q3 = ("Q3", "What is the most appropriate immediate navigation action for the robot in this situation?",
      ["Continue as planned", "Reduce speed", "Stop and yield", "Adjust trajectory", "Take an alternative route", "Cannot determine"])
QUESTIONS = [C1, C2, Q3]


def decision_point(trial_dir):
    log = (trial_dir / "unity.log").read_text(errors="ignore")
    m = re.search(r"\[ScriptedRobot\] line origin=\(([-\d.]+),([-\d.]+)\) dir=\(([-\d.]+),([-\d.]+)\)", log)
    if not m:
        sys.exit("{}: no scripted robot line in unity.log".format(trial_dir.name))
    ox, oz, dx, dz = map(float, m.groups())
    rows = list(csv.DictReader(open(trial_dir / "frames.csv")))
    for r in rows:
        along = (float(r["robot_x"]) - ox) * dx + (float(r["robot_z"]) - oz) * dz
        if along >= cs.S_DEC:
            return float(r["t"]), along
    return float(rows[-1]["t"]), None


def main(batch, out):
    batch, out = Path(batch), Path(out)
    if out.exists():
        sys.exit("{} exists; remove it or pick another name".format(out))
    rows = [r for r in csv.DictReader(open(batch / "summary.csv")) if r["status"] == "ok"]
    (out / "trials").mkdir(parents=True)
    json.dump([{"question_id": q, "question": t, "options": o} for q, t, o in QUESTIONS],
              open(out / "questions.json", "w"), indent=2)
    vqa = open(out / "vqa.jsonl", "w")
    lab = csv.writer(open(out / "labels.csv", "w", newline=""))
    lab.writerow(["trial", "scene", "description", "factors", "scene_severity", "critical_pedestrian",
                  "critical_geometry", "critical_d_min_m", "critical_t_min_s", "rep", "decision_time_sec", "n_frames"])
    for r in rows:
        trial, scene = r["trial"], r["scene"]
        L = cs.labels(scene)
        json.dump(L, open(batch / trial / "conflict_labels.json", "w"), indent=1)
        t, along = decision_point(batch / trial)
        frames = package_trial(batch / trial, out / "trials" / trial, t)
        json.dump(L, open(out / "trials" / trial / "conflict_labels.json", "w"), indent=1)
        crit = next((p for p in L["pedestrians"] if p["label"] == L["critical_pedestrian"]), None)
        lab.writerow([trial, scene, L["description"], "|".join(L["factors"]), L["scene_severity"],
                      crit["label"] if crit else "", crit["geometry"] if crit else "",
                      crit["d_min"] if crit else "", crit["t_min"] if crit else "", r["rep"], "{:.2f}".format(t), len(frames)])
        answers = {"C1": C1_ANSWER[L["scene_severity"]],
                   "C2": GEOMETRY_TEXT[crit["geometry"]] if crit else C2[2][-2]}
        for qid, text, options in QUESTIONS:
            item = {"id": "{}:{}".format(trial, qid), "trial": trial, "question_id": qid, "question": text,
                    "options": options,
                    "inputs": {"frames": ["trials/{}/frames/{}".format(trial, f) for f in frames], "frame_hz": FRAME_HZ,
                               "states_csv": "trials/{}/states.csv".format(trial), "decision_time_sec": round(t, 2)},
                    "labels": {"scene": scene, "factors": L["factors"], "scene_severity": L["scene_severity"],
                               "rep": int(r["rep"])}}
            if qid in answers:
                item["answer"] = answers[qid]
            vqa.write(json.dumps(item) + "\n")
        print("{:28s} decision t={:.2f}s along={} frames={} {}".format(
            trial, t, "{:.2f}".format(along) if along else "?", len(frames), L["scene_severity"]))
    print("packaged {} trials -> {}".format(len(rows), out))


if __name__ == "__main__":
    main(sys.argv[1], sys.argv[2])
