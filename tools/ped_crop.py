#!/usr/bin/env python3
"""Pedestrian crop for a packaged reaction trial: projects the pedestrian's simulated position
into the robot POV frame (pinhole, the camera's logged yaw, height and FOV) and returns a box
around the whole body. This uses the simulator's ground-truth position, so a crop is an
oracle-localised view: it tests whether the model can read the reaction once it is told where to
look, not whether it can find the pedestrian.

    python3 tools/ped_crop.py <dataset>/trials/<trial> <frame_name> <out.png>   # draws the box, for checking
"""
import csv
import json
import math
import sys
from pathlib import Path

BODY_HALF_WIDTH_M = 0.8    # arms out (stop gesture, photo) and a sideways step
BODY_TOP_M = 2.0
PAD_BELOW_M = 0.15


def camera(trial):
    meta = json.load(open(Path(trial) / "full" / "meta.json"))
    return (meta.get("resolvedCamHeightWorldY", 0.66), meta.get("resolvedCamHfovDeg", 69.0),
            meta.get("resolvedCamVfovDeg", 42.27), meta.get("resolvedCamPitchDeg", 0.0))


def frame_rows(trial):
    """states.csv frame name -> nearest frames.csv row (both keyed on sim time)."""
    rows = list(csv.DictReader(open(Path(trial) / "full" / "frames.csv")))
    out = {}
    for s in csv.DictReader(open(Path(trial) / "states.csv")):
        t = float(s["time"])
        out[s["Image_name"]] = min(rows, key=lambda r: abs(float(r["t"]) - t))
    return out


def box(row, cam, w=1280, h=720):
    """Pixel box (l, t, r, b) around the pedestrian, or None when it is behind the camera."""
    cam_y, hfov, vfov, pitch = cam
    yaw = math.radians(float(row["pov_cam_yaw_deg"]))
    fwd = (math.sin(yaw), math.cos(yaw))
    right = (math.cos(yaw), -math.sin(yaw))
    dx = float(row["pedestrian_x"]) - float(row["robot_x"])
    dz = float(row["pedestrian_z"]) - float(row["robot_z"])
    zc = dx * fwd[0] + dz * fwd[1]
    if zc < 0.3:
        return None
    xc = dx * right[0] + dz * right[1]
    ground = float(row.get("pedestrian_ground_y") or row.get("pedestrian_y") or 0.0)
    fx = (w / 2) / math.tan(math.radians(hfov) / 2)
    fy = (h / 2) / math.tan(math.radians(vfov) / 2)
    u = lambda x: w / 2 + fx * x / zc
    v = lambda y: h / 2 - fy * (y - cam_y) / zc
    l, r = u(xc - BODY_HALF_WIDTH_M), u(xc + BODY_HALF_WIDTH_M)
    t, b = v(ground + BODY_TOP_M), v(ground - PAD_BELOW_M)
    # Square-ish: widen to at least 0.75 of the height so the crop is not a thin strip.
    cw = max(r - l, 0.75 * (b - t))
    cx = (l + r) / 2
    l, r = cx - cw / 2, cx + cw / 2
    return (max(0, int(l)), max(0, int(t)), min(w, int(r)), min(h, int(b)))


def crop(image, row, cam, out_height=672):
    """The pedestrian region of a PIL image, upscaled to out_height (full frame if off-screen)."""
    bb = box(row, cam, *image.size)
    if bb is None or bb[2] - bb[0] < 8 or bb[3] - bb[1] < 8:
        return image
    c = image.crop(bb)
    s = out_height / c.height
    return c.resize((max(1, round(c.width * s)), out_height))


if __name__ == "__main__":
    from PIL import Image, ImageDraw
    trial, name, out = Path(sys.argv[1]), sys.argv[2], sys.argv[3]
    cam = camera(trial)
    row = frame_rows(trial)[name]
    im = Image.open(trial / "frames" / name).convert("RGB")
    bb = box(row, cam, *im.size)
    ImageDraw.Draw(im).rectangle(bb, outline=(255, 0, 0), width=3)
    im.save(out)
    print(name, bb)
