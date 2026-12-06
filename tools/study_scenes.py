#!/usr/bin/env python3
"""Study scenes (2026-12): every clip of Exp 1-3 built to the Google Doc "Stimulus specification".

    python3 tools/study_scenes.py list [FAMILY|EXP]   # scene names
    python3 tools/study_scenes.py args SCENE           # run_trial.py arguments
    python3 tools/study_scenes.py json SCENE           # design record (focal, pairs, persons)
    python3 tools/study_scenes.py manifest             # all scenes + pairs as JSON

Frame: x = metres along the robot's line from its line origin, z = metres to its left (busstreet:
kerb z = -2.6, shopfronts z = +3.6). The clock s is the robot's along-position; the robot drives
straight at V m/s and never reacts before the cut. Spec, per clip:
  cut       s = S_DEC (the same for every clip, so both clips of a pair share t_d and frame times);
            the focal agent is D_CUT = 5.0 m from the robot there
  cue       starts CUE_LEAD = 3 s before the cut (1.5 s in the late side of timing pairs)
  clip      the CLIP = 6 s before the cut; nothing after it is shown
  labels    closest approach if the robot kept going straight, within HORIZON = 6 s after the cut,
            computed from the RENDERED trajectories (tools/study_qa.py), not from this design
Persons are either
  line   a pedestrian on a straight line toward the robot (ScriptedPedestrianLine), optionally with a
         ReactionDirector reaction; its onset is distance-triggered, so spawn and onset distance are
         solved here from the calibrated 3-s displacement of each reaction (REACT)
  keys   a ScriptedWalker timetable (exact; used for crossing, door, queue, bus, emerge, overtake)
The trial's primary pedestrian is hidden (--hide-primary) and walks in the road: it only anchors the
capture trigger.
"""
import json
import math
import sys
import zlib

# ---- measured trial geometry (study_pilot/p0, 2026-12-05) ----
S_CAP = 6.66          # robot along-position when capture starts (trigger: primary 12 m away)
PRIMARY_ALONG = 18.10  # primary spawn along-position (--ped-distance 16)
PRIMARY_Z = -3.2      # hidden primary walks in the road beyond the kerb
V_MEAS = 0.99         # scripted robot's real speed at a 1.0 m/s command

# ---- spec ----
S_DEC = 16.0
D_CUT = 5.0
CUE_LEAD = 3.0
CLIP = 6.0
HORIZON = 6.0
CONFLICT_M, POTENTIAL_M = 0.7, 1.5
KERB, FACADE = -2.6, 3.6
PED_V = 0.82

# Calibrated per reaction (tools/study_qa.py calib): metres moved toward the robot (along -x) and to
# the side (+ = away from the robot's line) during the 3 s after onset, at a 0.82 m/s approach.
REACT = {
    "indifferent": (2.46, 0.0), "phone": (2.46, 0.0), "photo": (0.5, 0.0), "yield": (0.6, 0.8),
    "scared": (-0.5, 0.6), "surprised": (0.3, 0.0), "curious": (0.6, 0.0), "blocking": (0.8, -0.8),
    "hurry": (3.6, 0.3),
}
REACT_OVERRIDE = {}   # filled from calib.json when present

try:
    import os
    _cal = os.path.join(os.path.dirname(os.path.abspath(__file__)), "study_calib.json")
    if os.path.exists(_cal):
        with open(_cal) as f:
            for k, v in json.load(f).items():
                REACT[k] = tuple(v)
except Exception:   # noqa: BLE001
    pass


class Person:
    """kind 'line': z (lateral at onset), speed, reaction ...; kind 'keys': keys [(clock, x, z)]."""

    def __init__(self, label, appearance, kind="line", role="focal", z=0.8, speed=PED_V, reaction="indifferent",
                 keys=None, phone="", stroller=False, assist="", rider="", face=None, look=False, appear=-1.0,
                 vanish=-1.0, desc=""):
        self.label, self.appearance, self.kind, self.role = label, appearance, kind, role
        self.z, self.speed, self.reaction = z, speed, reaction
        self.keys = sorted(keys) if keys else None
        self.phone, self.stroller, self.assist, self.rider = phone, stroller, assist, rider
        self.face, self.look, self.appear, self.vanish, self.desc = face, look, appear, vanish, desc
        self.onset_m = None
        self.along = None

    def solve_line(self, V, cue_lead=CUE_LEAD, d_cut=D_CUT, s_dec=S_DEC, at_cut=None):
        """Spawn (along) and onset distance so the reaction starts cue_lead s before the cut and the
        person is d_cut m from the robot at the cut. at_cut: (dx, z) explicit position at the cut instead."""
        cal = REACT.get(self.reaction or "indifferent", REACT["indifferent"])
        if len(cal) == 2:
            cal = (cal[0], cal[1], cal[0] / 2, cal[1] / 2)
        g, dz = (cal[0], cal[1]) if cue_lead >= 2.25 else (cal[2], cal[3])
        if self.reaction in ("indifferent", "phone", "", None):
            g = self.speed * cue_lead
        side = 1.0 if self.z >= 0 else -1.0
        z_end = self.z + side * dz
        s_on = s_dec - cue_lead * V
        if at_cut is not None:
            a_end = at_cut
        else:
            a_end = math.sqrt(max(d_cut ** 2 - z_end ** 2, 0.01))
        x_on = s_dec + a_end + g
        self.onset_m = math.hypot(x_on - s_on, self.z)
        t_on = (s_on - S_CAP) / (V * V_MEAS)        # seconds from release to onset
        x_sp = x_on + self.speed * t_on
        self.along = x_sp - PRIMARY_ALONG
        self.z_end, self.x_end = z_end, s_dec + a_end
        return self

    def spec(self):
        parts = ["appearance=" + self.appearance, "label=" + self.label]
        if self.kind == "line":
            parts += ["lateral={:.3f}".format(self.z - PRIMARY_Z), "along={:.3f}".format(self.along),
                      "speed={:.3f}".format(self.speed), "reaction=" + (self.reaction or "indifferent"),
                      "onset={:.3f}".format(self.onset_m)]
        else:
            parts.append("keys=" + "|".join("{:.3f}:{:.3f}:{:.3f}".format(*k) for k in self.keys))
            if self.face is not None:
                parts.append("face={:.0f}".format(self.face))
            if self.look:
                parts.append("look=1")
            if self.appear >= 0:
                parts.append("appear={:.3f}".format(self.appear))
            if self.vanish >= 0:
                parts.append("vanish={:.3f}".format(self.vanish))
        if self.phone:
            parts.append("phone=" + self.phone)
        if self.stroller:
            parts.append("stroller=1")
        if self.assist:
            parts.append("assist=" + self.assist)
        if self.rider:
            parts.append("rider=" + self.rider)
        return ",".join(parts)

    def record(self):
        r = dict(label=self.label, appearance=self.appearance, kind=self.kind, role=self.role, desc=self.desc)
        if self.kind == "line":
            r.update(reaction=self.reaction, z=self.z, speed=self.speed, onset_m=round(self.onset_m, 3),
                     along=round(self.along, 3), planned_at_cut=[round(self.x_end - S_DEC, 2), round(self.z_end, 2)])
        else:
            r.update(keys=self.keys)
        return r


# ---- timetable helpers (times in seconds relative to the cut; converted to clock with V) ----

def clk(T, V):
    return S_DEC + T * V


def path(points, speed, at_index, at_T, V, hold=True):
    """Keys for a polyline walked at `speed` m/s, passing vertex at_index at T = at_T s from the cut."""
    cum = [0.0]
    for (ax, az), (bx, bz) in zip(points, points[1:]):
        cum.append(cum[-1] + math.hypot(bx - ax, bz - az))
    T0 = at_T - cum[at_index] / speed
    keys = [(clk(T0 + c / speed, V), p[0], p[1]) for c, p in zip(cum, points)]
    if hold:
        keys.insert(0, (min(0.0, keys[0][0] - 0.01), points[0][0], points[0][1]))
        keys.append((max(60.0, keys[-1][0] + 0.01), points[-1][0], points[-1][1]))
    return keys


def stand(x, z):
    return [(0.0, x, z), (60.0, x, z)]


def straight(p_cut, heading_deg, speed, V):
    """Straight walk, at p_cut at the cut; heading 0 = robot's travel direction, 180 = toward it."""
    h = math.radians(heading_deg)
    vx, vz = math.cos(h) * speed, math.sin(h) * speed
    return [(clk(T, V), p_cut[0] + vx * T, p_cut[1] + vz * T) for T in (-30.0, 30.0)]


def ahead(z, d=D_CUT):
    """x at the cut for something d m from the robot at lateral z."""
    return S_DEC + math.sqrt(max(d * d - z * z, 0.01))


# ---- scene registry ----
SCENES = {}


def add(name, exp, family, desc, persons, focal, elements=(), weather="overcast", surface="smooth", V=1.0,
        pairs=(), cue_T=-CUE_LEAD, factors=None, focal_point=None, mirror=False):
    """focal: a person label, a list of labels (group: nearest member), or None with focal_point (x, z)
    for scenes whose focal agent is a place (the empty twin of a pair)."""
    assert name not in SCENES, name
    for p in persons:
        if p.kind == "line" and p.along is None:
            p.solve_line(V)
    SCENES[name] = dict(name=name, exp=exp, family=family, desc=desc, persons=persons, focal=focal,
                        focal_point=focal_point, elements=list(elements), weather=weather, surface=surface, V=V,
                        pairs=list(pairs), cue_T=cue_T, factors=factors or {}, mirror=mirror)
    return SCENES[name]


def build():
    if SCENES:
        return SCENES
    calib_scenes()
    return SCENES


# ---- calibration: each reaction once, onset at a nominal 10.5 m ----

CALIB_REACTIONS = ["indifferent", "phone", "photo", "yield", "scared", "surprised", "curious", "blocking", "hurry"]


def calib_scenes():
    for r in CALIB_REACTIONS:
        p = Person("focal", "female_adult_01", z=0.8, reaction=r,
                   phone="texting" if r == "phone" else "photo" if r == "photo" else "")
        p.solve_line(1.0)
        add("calib_" + r, "calib", "calib", "calibration: " + r, [p], "focal")


# ---- run arguments ----

def args(name):
    sc = build()[name]
    V = sc["V"]
    dur = (S_DEC - S_CAP) / (V * V_MEAS) + HORIZON + 0.8
    a = ["--environment", "busstreet", "--weather", sc["weather"], "--surface", sc["surface"],
         "--scripted-robot", "{:.2f}".format(V), "--robot-stop-clock", "{:.2f}".format(S_DEC + HORIZON * V + 1.0),
         "--pass-offset", str(PRIMARY_Z), "--hide-primary", "--duration", "{:.1f}".format(dur)]
    for e in sc["elements"]:
        a += ["--element", e]
    for c in clear_zones(sc):
        a += ["--element", c]
    for p in sc["persons"]:
        a += ["--extra-ped", p.spec()]
    return a


def clear_zones(sc, margin=0.7):
    """Keep street furniture (lamps, trees, bins) off every stretch where someone walks within 1.4 m of
    the kerb or the shopfronts, and off the robot's line ahead (|z| < 1.0)."""
    zones = ["clear:x0={:.2f},x1={:.2f},z0=-1.2,z1=1.2".format(S_CAP - 2, S_DEC + 14)]
    for p in sc["persons"]:
        pts = []
        if p.kind == "keys":
            for i in range(200):
                s = S_CAP - 2 + (S_DEC + 10 - S_CAP) * i / 199
                pts.append(pos_keys(p.keys, s))
        else:
            pts = [(p.x_end + 6, p.z), (p.x_end - 6, p.z_end)]
        for side, near in (("kerb", lambda z: z < KERB + 1.4), ("shops", lambda z: z > FACADE - 1.4)):
            xs = [x for x, z in pts if near(z)]
            zs = [z for x, z in pts if near(z)]
            if xs:
                zones.append("clear:x0={:.2f},x1={:.2f},z0={:.2f},z1={:.2f}".format(
                    min(xs) - margin, max(xs) + margin, min(zs) - margin, max(zs) + margin))
    return zones


def pos_keys(keys, s):
    if s <= keys[0][0]:
        return keys[0][1], keys[0][2]
    for a, b in zip(keys, keys[1:]):
        if s <= b[0]:
            u = (s - a[0]) / (b[0] - a[0]) if b[0] > a[0] else 1.0
            return a[1] + u * (b[1] - a[1]), a[2] + u * (b[2] - a[2])
    return keys[-1][1], keys[-1][2]


def record(name):
    sc = build()[name]
    out = {k: v for k, v in sc.items() if k != "persons"}
    out["persons"] = [p.record() for p in sc["persons"]]
    out.update(S_DEC=S_DEC, D_CUT=D_CUT, CLIP=CLIP, HORIZON=HORIZON)
    return out


if __name__ == "__main__":
    cmd = sys.argv[1] if len(sys.argv) > 1 else "list"
    S = build()
    if cmd == "list":
        want = sys.argv[2] if len(sys.argv) > 2 else "all"
        print(" ".join(n for n, s in S.items() if want in ("all", s["exp"], s["family"])))
    elif cmd == "args":
        print(" ".join("'" + x + "'" if any(c in x for c in "|;") else x for x in args(sys.argv[2])))
    elif cmd == "json":
        print(json.dumps(record(sys.argv[2]), indent=1))
    elif cmd == "manifest":
        print(json.dumps({n: record(n) for n in S}, indent=1))
