#!/usr/bin/env python3
"""QA for study scenes, from the RENDERED trajectories (frames.csv + unity.log), plus clip export.

    python3 tools/study_qa.py check TRIAL_DIR [...]     # writes TRIAL_DIR/qa.json, clip/ (13 frames + 6 s mp4)
    python3 tools/study_qa.py calib TRIAL_DIR [...]     # reaction 3-s displacement -> tools/study_calib.json
    python3 tools/study_qa.py table OUT_DIR             # one line per trial

Checks (Google Doc "Stimulus specification"):
  cut       t_d = the frame where the robot reaches S_DEC; 6 s of video before it
  speed     robot speed over the clip within 4 % of its mean, never braking
  focal_d   focal agent 5.0 +- 0.2 m from the robot at t_d (nearest member for a group)
  in_view   focal agent inside the camera's field of view (69 deg, 4 deg margin) at t_d
  cue       reaction onset (line pedestrians) at t_d - 3 s +- 0.25 s (or the scene's cue_T)
  clear     everyone who is not focal/designed stays >= 1.5 m from the robot's path ahead during the clip
  labels    closest approach to a robot continuing straight, 6 s after t_d, from the rendered motion
"""
import csv
import glob
import json
import math
import os
import re
import subprocess
import sys

HFOV = 69.0
FPS = 15


def load(trial):
    design = json.load(open(os.path.join(trial, "study_design.json")))
    log = open(os.path.join(trial, "unity.log"), errors="replace").read()
    m = re.search(r"line origin=\(([-\d.]+),([-\d.]+)\) dir=\(([-\d.]+),([-\d.]+)\)", log)
    ox, oz, ux, uz = map(float, m.groups())
    rows = list(csv.DictReader(open(os.path.join(trial, "frames.csv"))))

    def tf(x, z):
        rx, rz = x - ox, z - oz
        return rx * ux + rz * uz, rx * -uz + rz * ux

    T = [float(r["t"]) for r in rows]
    robot = [tf(float(r["robot_x"]), float(r["robot_z"])) for r in rows]
    labels = [p["label"] for p in design["persons"]]
    peds = {}
    for i, lab in enumerate(labels):
        n = i + 2
        kx, kz = "pedestrian{}_x".format(n), "pedestrian{}_z".format(n)
        if kx in rows[0]:
            peds[lab] = [tf(float(r[kx]), float(r[kz])) for r in rows]
    return design, log, T, robot, peds


def interp(T, ys, t):
    if t <= T[0]:
        return ys[0]
    for i in range(1, len(T)):
        if T[i] >= t:
            u = (t - T[i - 1]) / (T[i] - T[i - 1])
            a, b = ys[i - 1], ys[i]
            return tuple(a[k] + u * (b[k] - a[k]) for k in range(len(a)))
    return ys[-1]


def check(trial, export=True):
    design, log, T, robot, peds = load(trial)
    S = design["S_DEC"]
    V = design["V"]
    res = dict(trial=os.path.basename(trial.rstrip("/")), scene=design["name"], problems=[])
    P = res["problems"]
    # cut
    td = None
    for i in range(1, len(T)):
        if robot[i][0] >= S:
            a0, a1 = robot[i - 1][0], robot[i][0]
            td = T[i - 1] + (S - a0) / (a1 - a0) * (T[i] - T[i - 1])
            break
    if td is None:
        P.append("robot never reached the cut")
        res["ok"] = False
        return res
    k_cut = int(round(td * FPS))
    res["t_d"] = round(td, 3)
    res["cut_frame"] = k_cut
    if td < design["CLIP"] - 0.01:
        P.append("only {:.2f} s of video before the cut".format(td))
    # speed over the clip
    i0 = max(0, next(i for i, t in enumerate(T) if t >= td - design["CLIP"]) - 1)
    i1 = min(len(T) - 1, k_cut)
    sp = [(robot[i + 1][0] - robot[i][0]) / (T[i + 1] - T[i]) for i in range(i0, i1)]
    mean = sum(sp) / len(sp)
    # 0.25-s windows (single-frame position jitter is not braking)
    w = 4
    sw = [(robot[i + w][0] - robot[i][0]) / (T[i + w] - T[i]) for i in range(i0, i1 - w + 1)]
    res["speed"] = dict(mean=round(mean, 3), min=round(min(sw), 3), max=round(max(sw), 3))
    if min(sw) < mean * 0.94 or max(sw) > mean * 1.06 or abs(mean - V * 0.99) > 0.06 * V:
        P.append("robot speed not constant over the clip: {}".format(res["speed"]))
    lat = max(abs(robot[i][1]) for i in range(i0, i1 + 1))
    if lat > 0.08:
        P.append("robot leaves its line by {:.2f} m".format(lat))
    rc = interp(T, robot, td)

    def rel(lab, t):
        x, z = interp(T, peds[lab], t)
        r = interp(T, robot, t)
        return x - r[0], z - r[1]

    # focal distance + view
    foc = design["focal"]
    foc = [foc] if isinstance(foc, str) else (foc or [])
    if foc:
        missing = [f for f in foc if f not in peds]
        if missing:
            P.append("focal not in frames.csv: {}".format(missing))
            foc = [f for f in foc if f in peds]
    if foc:
        ds = {f: math.hypot(*rel(f, td)) for f in foc}
        fbest = min(ds, key=ds.get)
        res["focal_d"] = round(ds[fbest], 2)
        fx, fz = rel(fbest, td)
        res["focal_at_cut"] = [round(fx, 2), round(fz, 2)]
    elif design.get("focal_point"):
        fx, fz = design["focal_point"][0] - rc[0], design["focal_point"][1] - rc[1]
        res["focal_d"] = round(math.hypot(fx, fz), 2)
        res["focal_at_cut"] = [round(fx, 2), round(fz, 2)]
    else:
        fx = None
    if fx is not None:
        if abs(res["focal_d"] - design["D_CUT"]) > 0.2:
            P.append("focal {:.2f} m from the robot at the cut (spec 5.0 +- 0.2)".format(res["focal_d"]))
        ang = math.degrees(math.atan2(fz, fx)) if fx > 0 else 180.0
        res["focal_bearing"] = round(ang, 1)
        if abs(ang) > HFOV / 2 - 4:
            P.append("focal outside the view at the cut (bearing {:.1f} deg)".format(ang))
    # cue onset (distance-triggered reactions)
    onsets = {}
    for m in re.finditer(r"\[Reaction\] onset '(\w+)' at robot distance ([\d.]+) m", log):
        pass
    for p in design["persons"]:
        if p["kind"] != "line" or p["label"] not in peds:
            continue
        lab = p["label"]
        on = None
        for i, t in enumerate(T):
            x, z = peds[lab][i]
            if math.hypot(x - robot[i][0], z - robot[i][1]) <= p["onset_m"]:
                on = t
                break
        if on is not None:
            onsets[lab] = round(on - td, 2)
    res["onset_T"] = onsets
    for lab, T_on in onsets.items():
        rec = next(p for p in design["persons"] if p["label"] == lab)
        if rec.get("reaction") not in (None, "", "indifferent") and lab in foc:
            if abs(T_on - design["cue_T"]) > 0.25:
                P.append("{} reaction starts at {:+.2f} s (spec {:+.1f})".format(lab, T_on, design["cue_T"]))
    # clear path for non-designed people during the clip
    for p in design["persons"]:
        lab = p["label"]
        if lab not in peds or p["role"] in ("focal", "designed"):
            continue
        worst = 9.0
        for i in range(i0, i1 + 1):
            x, z = peds[lab][i][0] - robot[i][0], peds[lab][i][1] - robot[i][1]
            if 0.0 < x < 15.0:
                worst = min(worst, abs(peds[lab][i][1]))
        if worst < 1.5:
            P.append("{} ({}) comes {:.2f} m from the robot's path during the clip".format(lab, p["role"], worst))
    # labels: robot continuing straight at its clip speed for HORIZON s
    lab_out = {}
    t_end = T[-1]
    if t_end < td + design["HORIZON"] - 0.2:
        P.append("recording ends {:.1f} s after the cut (labels need {:.0f})".format(t_end - td, design["HORIZON"]))
    for lab in peds:
        best = (1e9, 0.0)
        n = 120
        for j in range(n + 1):
            t = td + design["HORIZON"] * j / n
            if t > t_end:
                break
            x, z = interp(T, peds[lab], t)
            rx = rc[0] + mean * (t - td)
            d = math.hypot(x - rx, z - rc[1])
            if d < best[0]:
                best = (d, t - td)
        sev = "conflict" if best[0] < 0.7 else "potential" if best[0] < 1.5 else "none"
        lab_out[lab] = dict(d_min=round(best[0], 2), t_min=round(best[1], 2), severity=sev)
    res["labels"] = lab_out
    fl = [lab_out[f]["severity"] for f in foc if f in lab_out]
    order = {"conflict": 2, "potential": 1, "none": 0}
    res["focal_severity"] = max(fl, key=order.get) if fl else None
    res["scene_severity"] = max((v["severity"] for v in lab_out.values()), key=order.get, default="none")
    res["ok"] = not P
    if export:
        export_clip(trial, td)
    json.dump(res, open(os.path.join(trial, "qa.json"), "w"), indent=1)
    return res


def export_clip(trial, td):
    """13 frames at 2 fps ending at t_d, the 6-s clip, and a review sheet."""
    out = os.path.join(trial, "clip")
    os.makedirs(out, exist_ok=True)
    src = os.path.join(trial, "pov_full.mp4")
    k_cut = int(round(td * FPS))
    ks = [k_cut - 15 * (12 - i) // 2 for i in range(13)]
    sel = "+".join("eq(n\\,{})".format(k) for k in ks)
    subprocess.run(["ffmpeg", "-v", "error", "-y", "-i", src, "-vf", "select='{}'".format(sel), "-vsync", "0",
                    os.path.join(out, "f%02d.jpg")], check=True)
    k0 = k_cut - 90
    subprocess.run(["ffmpeg", "-v", "error", "-y", "-i", src, "-vf",
                    "select='between(n\\,{}\\,{})',setpts=N/{}/TB".format(k0 + 1, k_cut, FPS), "-an", "-c:v", "libx264",
                    "-pix_fmt", "yuv420p", "-crf", "20", os.path.join(out, "clip.mp4")], check=True)
    # review sheet: frames 1, 5, 9, 11, 13 (t = -6, -4, -2, -1, 0) large
    from PIL import Image, ImageDraw
    pick = [0, 4, 8, 10, 12]
    ims = [Image.open(os.path.join(out, "f{:02d}.jpg".format(i + 1))).resize((640, 360)) for i in pick]
    sheet = Image.new("RGB", (640 * 3, 360 * 2 + 0), (20, 20, 20))
    for j, (i, im) in enumerate(zip(pick, ims)):
        d = ImageDraw.Draw(im)
        d.rectangle([0, 0, 110, 22], fill=(0, 0, 0))
        d.text((6, 5), "t = {:+.1f} s".format((i - 12) / 2), fill=(255, 255, 0))
        sheet.paste(im, ((j % 3) * 640, (j // 3) * 360))
    sheet.save(os.path.join(out, "review.jpg"), quality=85)


def calib(trials):
    path = os.path.join(os.path.dirname(os.path.abspath(__file__)), "study_calib.json")
    cal = json.load(open(path)) if os.path.exists(path) else {}
    for trial in trials:
        design, log, T, robot, peds = load(trial)
        p = design["persons"][0]
        lab = p["label"]
        tr = peds[lab]
        on = next(i for i, t in enumerate(T) if math.hypot(tr[i][0] - robot[i][0], tr[i][1] - robot[i][1]) <= p["onset_m"])
        side = 1.0 if p["z"] >= 0 else -1.0
        vals = []
        for lead in (3.0, 1.5):
            x3, z3 = interp(T, tr, T[on] + lead)
            vals += [round(tr[on][0] - x3, 3), round((z3 - tr[on][1]) * side, 3)]
        cal[p["reaction"]] = vals
        print("{:12s} 3s: toward {:+.2f} side {:+.2f} | 1.5s: toward {:+.2f} side {:+.2f} (onset T={:.2f})".format(p["reaction"], *vals, T[on]))
    json.dump(cal, open(path, "w"), indent=1)
    print("->", path)


if __name__ == "__main__":
    cmd = sys.argv[1]
    if cmd == "check":
        for t in sys.argv[2:]:
            r = check(t)
            print("{:40s} {} d={} T_on={} sev={} {}".format(r["trial"], "OK  " if r["ok"] else "FAIL", r.get("focal_d"),
                  r.get("onset_T"), r.get("focal_severity"), "; ".join(r["problems"])))
    elif cmd == "calib":
        calib(sys.argv[2:])
    elif cmd == "table":
        for q in sorted(glob.glob(os.path.join(sys.argv[2], "*", "qa.json"))):
            r = json.load(open(q))
            print("{:40s} {} d={} sev={} {}".format(r["trial"], "OK  " if r["ok"] else "FAIL", r.get("focal_d"),
                  r.get("focal_severity"), "; ".join(r["problems"])))
