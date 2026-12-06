#!/usr/bin/env python3
"""Export a predeclared observation window and audit replayed motion histories.

Only stdlib dependencies. Raw history/QA stay outside the participant-facing package.
No nearest-distance, event labels, planner outcome, or seed selects the frame window.
"""
import argparse
import csv
import hashlib
import json
import math
from pathlib import Path
import shutil


def finite(value):
    return isinstance(value, (int, float)) and not isinstance(value, bool) and math.isfinite(value)


def sha256(path):
    return hashlib.sha256(Path(path).read_bytes()).hexdigest()


def load_history(path):
    data = json.loads(Path(path).read_text(encoding="utf-8-sig"))
    if data.get("schemaVersion") != 1:
        raise ValueError("Unsupported history schema")
    decision, duration = data.get("decisionTimeSeconds"), data.get("historySeconds")
    if not finite(decision) or not finite(duration) or not 0 < duration <= decision:
        raise ValueError("Invalid declared decision/window")
    frames = data.get("frames", [])
    if len(frames) < 2:
        raise ValueError("Need at least two recorded samples")
    ids = None
    previous = -1
    for frame in frames:
        t = frame.get("time")
        if not finite(t) or not 0 <= t <= decision or t <= previous:
            raise ValueError("Nonfinite, nonmonotone, or future history timestamp")
        previous = t
        actors = frame.get("actors", [])
        current = [a.get("id") for a in actors]
        if any(not isinstance(i, str) or not i for i in current) or len(set(current)) != len(current):
            raise ValueError("Duplicate/missing actor ID")
        if ids is None:
            ids = set(current)
        if set(current) != ids or not {"robot", "camera"}.issubset(ids):
            raise ValueError("Actor census changes or robot/camera missing")
        projection = frame.get("projection", [])
        if len(projection) != 16 or not all(finite(x) for x in projection):
            raise ValueError("Invalid camera projection")
        for actor in actors:
            for key, size in (("position", 3), ("rotation", 4), ("scale", 3)):
                vector(actor.get(key), size)
            paths = set()
            for pose in actor.get("poses", []):
                if pose.get("path") in paths:
                    raise ValueError("Duplicate pose path")
                paths.add(pose.get("path"))
                for key, size in (("position", 3), ("rotation", 4), ("scale", 3)):
                    vector(pose.get(key), size)
            for animation in actor.get("optimizedAnimations", []):
                states, times, weights = (animation.get(k, []) for k in ("states", "times", "weights"))
                if not states or len(states) != len(times) or len(times) != len(weights) or not all(finite(x) for x in times + weights) or not all(isinstance(x, int) and not isinstance(x, bool) for x in states):
                    raise ValueError("Invalid optimized animation state")
                parameters = animation.get("parameters", [])
                names = [p.get("name") for p in parameters]
                if any(not isinstance(name, str) or not name for name in names) or len(names) != len(set(names)):
                    raise ValueError("Invalid/duplicate animation parameters")
                for parameter in parameters:
                    if not finite(parameter.get("floatValue", 0)):
                        raise ValueError("Nonfinite animation parameter")
    root_only = data.get("rootOnlyActorIds", [])
    if len(root_only) != len(set(root_only)) or set(root_only) - ids or set(root_only) & {"robot", "camera"}:
        raise ValueError("Root-only interventions must name existing people")
    return data


def vector(value, size):
    keys = ("x", "y", "z", "w")[:size]
    if not isinstance(value, dict) or not all(finite(value.get(k)) for k in keys):
        raise ValueError("Invalid pose vector")
    result = [value[k] for k in keys]
    if size == 4 and sum(x*x for x in result) < 1e-12:
        raise ValueError("Zero quaternion")
    return result


def distance(a, b, size=3):
    av, bv = vector(a, size), vector(b, size)
    if size == 4:
        # q and -q encode the same rotation; normalize before measuring error.
        av = [v / math.sqrt(sum(x*x for x in av)) for v in av]
        bv = [v / math.sqrt(sum(x*x for x in bv)) for v in bv]
        return min(math.dist(av, bv), math.dist(av, [-v for v in bv]))
    return math.dist(av, bv)


def audit_pair(reference_path, replay_path, tolerance=1e-5):
    if not finite(tolerance) or tolerance <= 0:
        raise ValueError("Tolerance must be positive and finite")
    reference, replay = load_history(reference_path), load_history(replay_path)
    errors = []
    for field in ("decisionTimeSeconds", "historySeconds"):
        if reference[field] != replay[field]:
            errors.append("Declared windows differ: " + field)
    if replay.get("sourceHistorySha256") != sha256(reference_path):
        errors.append("Replay is not linked to this exact reference file")
    if len(reference["frames"]) != len(replay["frames"]):
        errors.append("Frame counts differ")
    root_only = set(replay.get("rootOnlyActorIds", []))
    max_error = 0.0

    def check_pose(left, right, label):
        nonlocal max_error
        if left.get("active") != right.get("active"):
            errors.append(label + ": active state differs")
        for key, size in (("position", 3), ("rotation", 4), ("scale", 3)):
            error = distance(left[key], right[key], size)
            max_error = max(max_error, error)
            if error > tolerance:
                errors.append(label + ": " + key)

    for index, (left, right) in enumerate(zip(reference["frames"], replay["frames"])):
        prefix = "frame " + str(index)
        if abs(left["time"] - right["time"]) > tolerance:
            errors.append(prefix + ": timestamps differ")
        if max(abs(a-b) for a, b in zip(left["projection"], right["projection"])) > tolerance:
            errors.append(prefix + ": projection differs")
        la, ra = ({a["id"]: a for a in frame["actors"]} for frame in (left, right))
        if set(la) != set(ra):
            errors.append(prefix + ": actor census differs")
            continue
        for actor_id in la:
            a, b = la[actor_id], ra[actor_id]
            label = prefix + "/" + actor_id
            check_pose(a, b, label)
            if actor_id in root_only:
                continue
            ap, bp = ({p["path"]: p for p in actor.get("poses", [])} for actor in (a, b))
            if set(ap) != set(bp):
                errors.append(label + ": hierarchy differs")
                continue
            for path in ap:
                if ap[path]["name"] != bp[path]["name"]:
                    errors.append(label + ": hierarchy name differs")
                check_pose(ap[path], bp[path], label + "/" + path)
            aa, ba = (actor.get("optimizedAnimations", []) for actor in (a, b))
            if len(aa) != len(ba):
                errors.append(label + ": optimized animator census differs")
            for x, y in zip(aa, ba):
                if x["path"] != y["path"] or x.get("controller") != y.get("controller") or not x.get("controllerFingerprint") or x.get("controllerFingerprint") != y.get("controllerFingerprint") or x["states"] != y["states"] or x["transitioning"] or y["transitioning"]:
                    errors.append(label + ": optimized animation mismatch/unsupported transition")
                elif any(abs(u-v) > tolerance for key in ("times", "weights") for u, v in zip(x[key], y[key])):
                    errors.append(label + ": animation phase/weight differs")
                xp, yp = ({p["name"]: p for p in animation.get("parameters", [])} for animation in (x, y))
                if set(xp) != set(yp):
                    errors.append(label + ": animation parameters differ")
                for name in set(xp) & set(yp):
                    if xp[name].get("type") != yp[name].get("type") or xp[name].get("intValue") != yp[name].get("intValue") or xp[name].get("boolValue") != yp[name].get("boolValue") or abs(xp[name].get("floatValue", 0) - yp[name].get("floatValue", 0)) > tolerance:
                        errors.append(label + ": animation parameter differs: " + name)
    return {"passed": not errors, "errors": errors[:100], "errorCount": len(errors),
            "maxPoseComponentError": max_error, "rootOnlyActorIds": sorted(root_only),
            "referenceSha256": sha256(reference_path), "replaySha256": sha256(replay_path),
            "scope": "roots, camera projection, exposed hierarchy and supported animator states; not pixels or hidden intent"}


def export_window(trial_dir, output_dir, sample_hz=4.0, max_gap=0.2, stimulus_id=None):
    if not finite(sample_hz) or sample_hz <= 0 or not finite(max_gap) or max_gap <= 0:
        raise ValueError("sample_hz/max_gap must be positive and finite")
    trial_dir, output_dir = Path(trial_dir).resolve(), Path(output_dir).resolve()
    history_path = trial_dir / "controlled_history.json"
    history = load_history(history_path)
    decision, duration = history["decisionTimeSeconds"], history["historySeconds"]
    if history.get("sourceHistorySha256"):
        reference = json.loads((trial_dir / "config.json").read_text(encoding="utf-8-sig"))["controlledObservation"]["sourceHistoryPath"]
        reference_path = Path(reference)
        if not reference_path.is_absolute():
            raise ValueError("Reference history path must be absolute")
        audit = audit_pair(reference_path, history_path)
        if not audit["passed"]:
            raise ValueError("Pair QA failed: " + "; ".join(audit["errors"][:3]))
    else:
        audit = {"passed": True, "scope": "reference recording only; no paired replay has been validated"}
    with (trial_dir / "controlled_frames.csv").open(newline="", encoding="utf-8-sig") as stream:
        rows = list(csv.DictReader(stream))
    if len(rows) != len(history["frames"]):
        raise ValueError("Image/timestamp/history frame counts differ")
    available = []
    for index, (row, frame) in enumerate(zip(rows, history["frames"])):
        if int(row["frame_idx"]) != index or not finite(float(row["time"])) or abs(float(row["time"]) - frame["time"]) > 1e-5:
            raise ValueError("Image/history timestamps differ")
        image = (trial_dir / row["image"]).resolve()
        if image.parent != trial_dir / "controlled_raw" or image.name != "frame_{:05d}.jpg".format(index) or not image.is_file():
            raise ValueError("Expected clean controlled_raw frame is missing or outside trial")
        if decision - duration <= frame["time"] <= decision:
            available.append((frame["time"], image))
    if not available or available[0][0] - (decision-duration) > max_gap or decision - available[-1][0] > max_gap:
        raise ValueError("Observation window is not sufficiently covered")
    if any(b[0] - a[0] > max_gap for a, b in zip(available, available[1:])):
        raise ValueError("Source observation contains an excessive capture gap")
    # Causal sampling: for each scheduled instant choose the latest frame AT OR BEFORE it.
    selected = []
    cursor = 0
    count = math.ceil(duration * sample_hz)
    if count > 100000:
        raise ValueError("Requested sample count is excessive")
    for step in range(count + 1):
        scheduled = min(decision, decision-duration + step / sample_hz)
        while cursor + 1 < len(available) and available[cursor+1][0] <= scheduled:
            cursor += 1
        candidate = available[cursor]
        if candidate[0] <= scheduled and (not selected or candidate != selected[-1]):
            selected.append(candidate)
    if not selected or selected[-1] != available[-1]:
        selected.append(available[-1])
    if len(selected) < 2:
        raise ValueError("Need at least two distinct frames in the history window")
    # Validate before writing, never delete/replace an existing stimulus package.
    if output_dir.exists():
        raise ValueError("Output directory already exists; choose a new stimulus version")
    output_dir.mkdir(parents=True)
    (output_dir / "frames").mkdir()
    manifest = {"schemaVersion": 1, "stimulusId": stimulus_id or "stim_" + sha256(history_path)[:16],
                "decisionTimeSeconds": decision, "historySeconds": duration,
                "lastObservedTimeSeconds": selected[-1][0], "sampleHz": sample_hz, "frames": []}
    for index, (time, source) in enumerate(selected):
        name = "frames/frame_{:04d}.jpg".format(index)
        shutil.copyfile(source, output_dir / name)
        manifest["frames"].append({"file": name, "time": time, "sha256": sha256(output_dir / name)})
    shutil.copyfile(selected[-1][1], output_dir / "final.jpg")
    (output_dir / "stimulus.json").write_text(json.dumps(manifest, indent=2), encoding="utf-8")
    qa = {"pairAudit": audit, "historySha256": sha256(history_path), "sourceTrial": str(trial_dir),
          "visiblePackage": str(output_dir), "firstObservedTimeSeconds": selected[0][0],
          "lastObservedTimeSeconds": selected[-1][0], "frameCount": len(selected)}
    (trial_dir / "controlled_qa.json").write_text(json.dumps(qa, indent=2), encoding="utf-8")
    return qa


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    commands = parser.add_subparsers(dest="command", required=True)
    export = commands.add_parser("export")
    export.add_argument("trial_dir", type=Path)
    export.add_argument("output_dir", type=Path)
    export.add_argument("--sample-hz", type=float, default=4)
    export.add_argument("--max-gap", type=float, default=0.2)
    export.add_argument("--stimulus-id")
    audit = commands.add_parser("audit-pair")
    audit.add_argument("reference", type=Path)
    audit.add_argument("replay", type=Path)
    audit.add_argument("--tolerance", type=float, default=1e-5)
    args = parser.parse_args()
    try:
        if args.command == "export":
            result = export_window(args.trial_dir, args.output_dir, args.sample_hz, args.max_gap, args.stimulus_id)
        else:
            result = audit_pair(args.reference, args.replay, args.tolerance)
        print(json.dumps(result, indent=2))
        return 0 if result.get("passed", True) else 1
    except (ValueError, OSError, KeyError, TypeError) as error:
        parser.exit(2, "controlled_stimulus: " + str(error) + "\n")


if __name__ == "__main__":
    raise SystemExit(main())
