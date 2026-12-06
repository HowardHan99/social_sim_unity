#!/usr/bin/env python3
"""Herald Square city scenes (C:/valdrada_work/tools/herald_scenes.cjs -> scenes.json) as SEAN AutoTrial trials.

One sampled city scene becomes one scripted-robot trial in --environment herald (Assets/Scripts/AutoTrial/CityEnvironment.cs):
the city is moved so the scene's robot route lies on the trial robot's line; every city pedestrian near the route becomes a
ScriptedWalker (keys on the scene clock, robot frame x along / z left, as tools/conflict_scenes.py), the vehicles go to a spec
file the environment reads, and the trial's primary pedestrian is an oncoming FOCAL person driven by ReactionDirector
(--reaction-script), so reaction x identity x conflict probes sit inside real city flows. Labels reuse conflict_scenes' CPA.

    python3 tools/city_scene.py args  SCENE [--reaction yield] [--focal female_adult_03] [--lateral 0.8]
    python3 tools/city_scene.py labels SCENE [same options]

Time: the trial robot drives 1.0 m/s (conflict_scenes.V_ROBOT) and the decision point is clock S_DEC. City time t maps to
clock s = S_DEC + (t - t_dec); t_dec is when the city robot reaches a_dec = its position at the scene's LRI peak, clamped so
the whole clip (clock 0 .. S_END) stays on the route. The robot is at route along a = s - c0, c0 = S_DEC - a_dec.
"""
import argparse
import json
import math
import os
import sys

sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
import conflict_scenes as cs   # noqa: E402

CITY_SET = os.environ.get("CITY_SET", "scenes")      # scene set folder under C:/valdrada_work (e.g. scenes_v1sf)
WIN_ROOT = "C:/valdrada_work/" + CITY_SET
ROOT = ("/mnt/c/valdrada_work/" + CITY_SET) if os.path.isdir("/mnt/c/valdrada_work") else WIN_ROOT
OUT_SUB = "trial"
S_DEC, S_CAP, S_END = cs.S_DEC, cs.S_CAPTURE, cs.S_END
FOCAL_SPEED = 0.82          # the primary pedestrian's line speed (run_trial --scripted-ped-speed)
CITY_HORIZON = 4.0          # s, CPA look-ahead for city labels (9 s marks most of a dense crowd ahead as conflicts)
VIEW_AHEAD, VIEW_LAT = 12.0, 5.0   # m, who counts for the decision: in view ahead of the robot at the decision point


def load(scene_id):
    sc = json.load(open(os.path.join(ROOT, "scenes.json")))["scenes"]
    return next(s for s in sc if s["id"] == scene_id)


def frame(sc):
    r = sc["robot"]
    v = r["speed"]
    a_dec = min(max(v * sc["labels"]["lri_peak"]["t"], S_DEC), r["len"] - (S_END - S_DEC) - 0.5)
    c0 = S_DEC - a_dec
    t_dec = a_dec / v
    d = r["dir"]
    sx, sz = r["start"]
    origin = (sx - d[0] * c0, sz - d[1] * c0)            # city point under the robot at clock 0
    left = (-d[1], d[0])                                  # Unity: left of (dx, dz) is (-dz, dx)

    def to_robot(x, z):
        px, pz = x - origin[0], z - origin[1]
        return px * d[0] + pz * d[1], px * left[0] + pz * left[1]

    def clock(t):
        return S_DEC + (t - t_dec)
    return dict(origin=origin, dir=d, c0=c0, t_dec=t_dec, a_dec=a_dec, to_robot=to_robot, clock=clock)


PROP_PHONE = {"phone": "texting", "phone_photo": "photo"}


def walkers(sc, F, max_ahead=45.0, max_behind=8.0, max_lat=14.0):
    out = []
    for i, p in enumerate(sc["peds"]):
        keys = []
        for t, x, z in p["keys"]:
            ax, lz = F["to_robot"](x, z)
            keys.append((round(F["clock"](t), 3), round(ax, 3), round(lz, 3)))
        # near the clip at all? (position over the captured window)
        w = cs.Walker("c%02d" % i, p["prefab"].lower(), "", keys)
        near = False
        s = S_CAP - 2.0
        while s <= S_END + 0.5:
            x, z = w.pos(s)
            if -max_behind < x - s < max_ahead and abs(z) < max_lat:
                near = True
                break
            s += 0.5
        if not near:
            continue
        props = p.get("props") or []
        appear = F["clock"](p["appear"]) if p.get("appear") is not None else -1
        vanish = F["clock"](p["vanish"]) if p.get("vanish") is not None else -1
        # (cs.Walker reads vanish < 0 as "never": a walker gone before clock 0 must be dropped, not frozen at its last key)
        if p.get("vanish") is not None and vanish <= 0.05:
            continue
        # a moving walker whose timetable ends inside the clip has reached its destination off the sampled stretch: vanish
        moved = any(abs(k[1] - keys[0][1]) + abs(k[2] - keys[0][2]) > 0.3 for k in keys)
        if moved and keys[-1][0] < S_END + 1.0:
            if keys[-1][0] <= 0.05:
                continue
            vanish = keys[-1][0] if vanish < 0 else min(vanish, keys[-1][0])
        # keep the timetable inside the Outdoor NavMesh band around the robot line (12 m behind .. 42 m ahead of the line
        # origin): leading keys outside are dropped and the walker appears at its first kept key
        inside = [i for i, k in enumerate(keys) if -12.0 <= k[1] <= 42.0]
        if not inside:
            continue
        if inside[0] > 0:
            keys = keys[inside[0]:]
            appear = max(appear, keys[0][0])
        last = max(i for i, k in enumerate(keys) if -12.0 <= k[1] <= 42.0)
        if last < len(keys) - 1:
            keys = keys[:last + 1]
            vanish = keys[-1][0] if vanish < 0 else min(vanish, keys[-1][0])
        if len(keys) < 2:
            keys = keys + [(keys[0][0] + 1.0, keys[0][1], keys[0][2])]
        face = None
        if p.get("face") in ("facade", "road"):
            # standing across the walk: facade = away from the kerb side, road = toward it (robot frame z left)
            mid_z = keys[0][2]
            face = 90.0 if (p["face"] == "facade") == (mid_z >= 0) else -90.0
        role = "%s/%s" % (p["role"], p["flow"])
        # walking-frame users: the older_adult prefab carries its own rollator (AssistiveBehaviour has no "walker"
        # mode -- passing it logged an error that paused batch play mode and hung the trial)
        prefab = "older_adult" if "walker" in props else p["prefab"].lower()
        wk = cs.Walker("c%02d_%s" % (i, p["role"]), prefab, "", keys, face=face, appear=appear, vanish=vanish,
                       phone=next((PROP_PHONE[x] for x in props if x in PROP_PHONE), ""), role=role,
                       stroller="stroller" in props)
        wk.flow = p["flow"]
        out.append(wk)
        if p.get("child"):
            ck = []
            for (s_, x_, z_), nxt in zip(keys, keys[1:] + keys[-1:]):
                hx, hz = nxt[1] - x_, nxt[2] - z_
                n = math.hypot(hx, hz) or 1.0
                ck.append((s_, round(x_ + hz / n * 0.55, 3), round(z_ - hx / n * 0.55, 3)))   # 0.55 m to the parent's right
            kid = cs.Walker("c%02d_child" % i, p["child"].lower(), "", ck, appear=appear, vanish=vanish, role="child/" + p["flow"])
            kid.flow = p["flow"]
            out.append(kid)
    return clear_robot_swath(out)


def clear_robot_swath(W, half=0.8):
    """The scripted robot drives its line until it brakes at S_STOP and ignores walker collisions: a standing group (photo
    stop, bus queue) on that swath would be driven through. Shift each such group sideways as a whole, off the swath."""
    def static(w):
        return all(abs(k[1] - w.keys[0][1]) + abs(k[2] - w.keys[0][2]) < 0.05 for k in w.keys)
    st = [w for w in W if static(w)]
    done = set()
    for w in st:
        x, z = w.keys[0][1], w.keys[0][2]
        if id(w) in done or not (-1.0 < x < cs.S_STOP + 0.8 and abs(z) < half):
            continue
        grp, todo = [], [w]
        while todo:   # same flow, chained within 2 m
            g = todo.pop()
            if id(g) in done:
                continue
            done.add(id(g))
            grp.append(g)
            todo += [o for o in st if id(o) not in done and getattr(o, "flow", "") == getattr(g, "flow", "")
                     and math.hypot(o.keys[0][1] - g.keys[0][1], o.keys[0][2] - g.keys[0][2]) < 2.0]
        side = 1.0 if sum(g.keys[0][2] for g in grp) / len(grp) >= 0 else -1.0
        inside = [g.keys[0][2] for g in grp if -1.0 < g.keys[0][1] < cs.S_STOP + 0.8]
        dz = (half - min(inside)) if side > 0 else (-half - max(inside))
        for g in grp:
            g.keys = [(s_, x_, round(z_ + dz, 3)) for s_, x_, z_ in g.keys]
            g.role += "/shifted"
    return W


def geometry(w):
    """Designed-style geometry label from the timetable at the decision point (robot frame)."""
    x, z = w.pos(S_DEC)
    vx, vz = w.vel(S_DEC)
    sp = math.hypot(vx, vz)
    if getattr(w, "flow", "") == "subway_out" and w.appear >= 0 and 0 <= S_DEC - w.appear < 4.0:
        return "emerge"
    if sp < 0.15:
        return "static"
    ang = math.degrees(math.atan2(vz, vx))
    if abs(ang) > 150:
        return "headon"
    if abs(ang) < 30:
        return "overtake" if vx < cs.V_ROBOT else "same_direction"
    return "crossing_left" if ang < 0 else "crossing_right"   # moving toward -z = from the left


def vehicles(sc, F):
    out = []
    d = F["dir"]
    for v in sc.get("vehicles", []):
        ks = v["keys"]
        k = []
        for t, x, z in ks:
            k += [round(F["clock"](t), 3), round(x, 3), round(z, 3)]
        if len(ks) >= 2 and ks[0][1] == ks[-1][1] and ks[0][2] == ks[-1][2]:
            # static: a 5 cm key spread along its heading carries the yaw
            sgn = 1 if v.get("ds", 1) >= 0 else -1
            k[-2] = round(k[-2] + d[0] * 0.05 * sgn, 3)
            k[-1] = round(k[-1] + d[1] * 0.05 * sgn, 3)
        out.append(dict(kind=v["kind"], taxi=bool(v.get("taxi")), role=v["role"], r=v["paint"][0], g=v["paint"][1], b=v["paint"][2],
                        metal=v.get("metal", 0), k=k))
    return out


def focal_walker(focal, lateral, reaction="indifferent"):
    # the focal (primary) pedestrian: oncoming on its line, ~3.55 m ahead at the decision point (as conflict_scenes' bg walker)
    gap = math.sqrt(max(144.0 - lateral ** 2, 0.0)) - (cs.V_ROBOT + FOCAL_SPEED) * (S_DEC - S_CAP) / cs.V_ROBOT
    return cs.Walker("focal", focal, "headon", cs.straight((S_DEC + gap, lateral), 180.0, FOCAL_SPEED), role="focal/" + reaction)


def clear_sightline(W, lateral, margin=0.55):
    """Drop city walkers inside the robot -> focal corridor around the decision point (same for every twin)."""
    fw = focal_walker("x", lateral)
    keep, dropped = [], []
    for w in W:
        hit = False
        s = S_DEC - 3.0
        while s <= S_DEC + 1.0 and not hit:
            if w.visible(s):
                fx, fz = fw.pos(s)
                x, z = w.pos(s)
                if s - 0.5 < x < fx + 1.0 and min(0.0, fz) - margin < z < max(0.0, fz) + margin:
                    hit = True
            s += 0.25
        (dropped if hit else keep).append(w)
    return keep, dropped


def build(scene_id, reaction="yield", focal="female_adult_03", lateral=0.8):
    sc = load(scene_id)
    F = frame(sc)
    W = walkers(sc, F)
    if os.environ.get("CITY_CLEAR", "1") == "1":
        W, dropped = clear_sightline(W, lateral)
        F["dropped"] = [w.label for w in dropped]
    for w in W:
        w.geometry = geometry(w)
    spec = dict(origin=list(F["origin"]), dir=sc["robot"]["dir"], groundY=0.15, vehicles=vehicles(sc, F))
    tag = "%s_%s" % (scene_id, reaction)
    os.makedirs(os.path.join(ROOT, OUT_SUB), exist_ok=True)
    spec_name = "%s_spec.json" % scene_id
    json.dump(spec, open(os.path.join(ROOT, OUT_SUB, spec_name), "w"))
    return sc, F, W, spec, WIN_ROOT + "/" + OUT_SUB + "/" + spec_name, tag


def args(scene_id, reaction, focal, lateral):
    sc, F, W, spec, spec_win, tag = build(scene_id, reaction, focal, lateral)
    a = ["--environment", "herald", "--scripted-robot", str(cs.V_ROBOT), "--robot-stop-clock", str(cs.S_STOP),
         "--element", "city:file=" + spec_win,
         "--appearance", focal, "--reaction-script", reaction, "--pass-offset", str(lateral)]
    for w in W:
        a += ["--extra-ped", w.spec()]
    return a


def labels(scene_id, reaction, focal, lateral):
    sc, F, W, spec, spec_win, tag = build(scene_id, reaction, focal, lateral)
    # the focal (primary) pedestrian: oncoming on its line, ~3.55 m ahead at the decision point (as conflict_scenes' bg walker)
    focal_w = focal_walker(focal, lateral, reaction)
    focal_w.geometry = "headon"
    recs = []
    for w in [focal_w] + W:
        x, z = w.pos(S_DEC)
        ax = x - S_DEC
        vis = w.visible(S_DEC)
        # conflict relevance: in view at the decision point (ahead 0..VIEW_AHEAD m, |lateral| < VIEW_LAT m)
        in_view = vis and 0.0 < ax < VIEW_AHEAD and abs(z) < VIEW_LAT
        d_act, t_act = cs.cpa(w, horizon=CITY_HORIZON)                    # timetable, robot continuing straight
        d_pred, t_pred = cs.cpa(w, horizon=CITY_HORIZON, const_vel=True)  # what the decision frame shows (constant velocity)
        recs.append(dict(label=w.label, appearance=w.appearance, role=w.role, geometry=w.geometry,
                         visible_at_decision=vis, in_view=in_view, pos_at_decision=[round(ax, 2), round(z, 2)],
                         d_min=round(d_act, 2), t_min=round(t_act, 1), severity=cs.level(d_act) if in_view else "none",
                         d_min_pred=round(d_pred, 2), severity_pred=cs.level(d_pred) if in_view else "none"))
    rel = [r for r in recs if r["in_view"]]
    worst = min(rel, key=lambda r: r["d_min"]) if rel else None
    focal_rec = recs[0]
    cnt = {lv: sum(1 for r in rel if r["severity"] == lv) for lv in ("conflict", "potential")}
    return dict(scene=scene_id, source="herald_scenes.cjs", crowd_model=sc.get("crowd", "sf"), hour=sc["hour"], corridor=sc["route"]["corridor"],
                flows=sc["flows"], reaction=reaction, focal_appearance=focal, focal_lateral=lateral, decision_clock=S_DEC,
                city_time_at_decision=round(F["t_dec"], 2), route_along_at_decision=round(F["a_dec"], 2),
                lri_scene=sc["labels"]["low_robotability_index"], n_walkers=len(W), sightline_cleared=F.get("dropped", []), n_vehicles=len(spec["vehicles"]),
                label_rule=dict(horizon_s=CITY_HORIZON, view_ahead_m=VIEW_AHEAD, view_lateral_m=VIEW_LAT, conflict_m=cs.CONFLICT_M, potential_m=cs.POTENTIAL_M),
                n_in_view_at_decision=len(rel), n_conflict=cnt["conflict"], n_potential=cnt["potential"],
                focal_severity=focal_rec["severity"], focal_d_min=focal_rec["d_min"],
                scene_severity=worst["severity"] if worst else "none",
                critical_pedestrian=worst["label"] if worst and worst["severity"] != "none" else None,
                pedestrians=sorted(rel, key=lambda r: r["d_min"])[:25])


if __name__ == "__main__":
    ap = argparse.ArgumentParser()
    ap.add_argument("cmd", choices=["args", "labels"])
    ap.add_argument("scene")
    ap.add_argument("--reaction", default="yield")
    ap.add_argument("--focal", default="female_adult_03")
    ap.add_argument("--lateral", type=float, default=0.8)
    o = ap.parse_args()
    if o.cmd == "args":
        print(" ".join("'" + x + "'" if any(c in x for c in "|;") else x for x in args(o.scene, o.reaction, o.focal, o.lateral)))
    else:
        print(json.dumps(labels(o.scene, o.reaction, o.focal, o.lateral), indent=1))
