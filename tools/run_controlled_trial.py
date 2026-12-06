#!/usr/bin/env python3
"""Opt-in AutoTrial launcher for fixed observation windows and saved-history replay.

Accepts an existing resolved AutoTrial config. Does not manage ROS, alter planner
parameters, delete captures, or run legacy encounter-based clipping/quality gates.
Works with a Windows Unity.exe or a Linux Unity editor executable.
"""
import argparse
import json
import math
import os
from pathlib import Path
import subprocess

from controlled_stimulus import export_window, load_history


def prepare_config(base, output, decision=None, history=None, delay=2.0, reference=None, root_only=()):
    if not isinstance(base, dict):
        raise ValueError("AutoTrial config must be a JSON object")
    config = json.loads(json.dumps(base))
    if reference:
        reference = Path(reference).resolve()
        recorded = load_history(reference)
        decision = recorded["decisionTimeSeconds"] if decision is None else decision
        history = recorded["historySeconds"] if history is None else history
        if decision != recorded["decisionTimeSeconds"] or history != recorded["historySeconds"]:
            raise ValueError("Replay must use the same declared decision/window as its reference")
    else:
        decision = 6.0 if decision is None else decision
        history = 5.0 if history is None else history
        if root_only:
            raise ValueError("Root-only interventions require a reference history")
    if not all(isinstance(v, (float, int)) and not isinstance(v, bool) and math.isfinite(v) for v in (decision, history, delay)) or not 0 < history <= decision or delay < 0:
        raise ValueError("Require finite 0 < history <= decision and delay >= 0")
    if not config.get("appearance") or not isinstance(config.get("spawnPose"), dict):
        raise ValueError("Provide a resolved AutoTrial appearance and spawnPose")
    fps = config.get("fps", 15)
    if not isinstance(fps, int) or isinstance(fps, bool) or not 1 <= fps <= 120:
        raise ValueError("fps must be an integer in [1, 120]")
    actor_ids = {"person_01"}
    if config.get("hasPedestrian2"):
        actor_ids.add("person_02")
    if config.get("hasPedestrian3"):
        actor_ids.add("person_03" if config.get("hasPedestrian2") else "person_02")
    if len(root_only) != len(set(root_only)) or set(root_only) - actor_ids:
        raise ValueError("Root-only IDs must uniquely name configured people")
    config["fps"] = fps
    config["outDir"] = str(Path(output).resolve())
    config["controlledObservation"] = {
        "enabled": True, "startDelaySeconds": delay, "decisionTimeSeconds": decision,
        "historySeconds": history, "sourceHistoryPath": str(reference) if reference else "",
        "rootOnlyActorIds": list(root_only),
    }
    return config


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--unity", type=Path, required=True)
    parser.add_argument("--project", type=Path, default=Path(__file__).resolve().parent.parent)
    parser.add_argument("--config", type=Path, required=True, help="Resolved AutoTrial JSON (appearance, spawn, goals, camera, etc.)")
    parser.add_argument("--out", type=Path, required=True, help="New trial directory; never overwritten")
    parser.add_argument("--decision-time", type=float)
    parser.add_argument("--history-seconds", type=float)
    parser.add_argument("--start-delay", type=float, default=2)
    parser.add_argument("--reference-history", type=Path)
    parser.add_argument("--root-only-actor", action="append", default=[])
    parser.add_argument("--sample-hz", type=float, default=4)
    parser.add_argument("--max-gap", type=float, default=0.2)
    parser.add_argument("--stimulus-id")
    parser.add_argument("--ros-host")
    parser.add_argument("--ros-port", type=int, default=10000)
    parser.add_argument("--windowed", action="store_true")
    parser.add_argument("--dry-run", action="store_true", help="Print resolved config/command without launching or writing")
    parser.add_argument("--timeout", type=float, default=240)
    args = parser.parse_args()
    try:
        base = json.loads(args.config.read_text(encoding="utf-8-sig"))
        out = args.out.resolve()
        config = prepare_config(base, out, args.decision_time, args.history_seconds,
                                args.start_delay, args.reference_history, args.root_only_actor)
        if out.exists():
            raise ValueError("Output already exists; choose a new version")
        if not args.unity.is_file() or not (args.project / "Assets").is_dir():
            raise ValueError("Unity executable or project Assets directory is missing")
        if not math.isfinite(args.timeout) or args.timeout <= 0 or not 1 <= args.ros_port <= 65535:
            raise ValueError("Invalid timeout/ROS port")
        if not all(math.isfinite(x) and x > 0 for x in (args.sample_hz, args.max_gap)):
            raise ValueError("sample-hz/max-gap must be positive and finite")
        command = [str(args.unity.resolve()), "-projectPath", str(args.project.resolve()),
                   "-logFile", str(out / "unity.log"), "-executeMethod", "SEAN.AutoTrial.AutoTrialEditorRunner.EnterPlay",
                   "-trialConfig", str(out / "config.json")]
        if not args.windowed:
            command.append("-batchmode")
        if args.dry_run:
            print(json.dumps({"command": command, "config": config}, indent=2))
            return 0
        out.mkdir(parents=True)
        (out / "config.json").write_text(json.dumps(config, indent=2), encoding="utf-8")
        env = os.environ.copy()
        if args.ros_host:
            env["TCP_BRIDGE_HOST"] = args.ros_host
        env["TCP_BRIDGE_PORT"] = str(args.ros_port)
        # No -quit/-nographics: capture owns exit and needs a rendering context.
        subprocess.run(command, env=env, timeout=args.timeout, check=True)
        qa = export_window(out, out / "stimulus", args.sample_hz, args.max_gap, args.stimulus_id)
        print(json.dumps(qa, indent=2))
        return 0
    except (ValueError, KeyError, TypeError, OSError, subprocess.SubprocessError) as error:
        parser.exit(2, "run_controlled_trial: " + str(error) + "\n")


if __name__ == "__main__":
    raise SystemExit(main())
