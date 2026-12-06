#!/usr/bin/env python3
"""Conflict scenes (v6): spatial elements + pedestrian conflicts, composed factor by factor.

Every scene is designed here in the scripted robot's frame (x m along its line from its line
origin, z m to its left) on the scene clock s = the robot's distance along its line (0.6 m/s, so
1 s = 0.6 clock). Pedestrians other than the background walker are ScriptedWalkers: a timetable of
(s, x, z) keys, so every crossing angle, arrival time and position at the decision point is fixed
by design. The labels (conflict geometry + severity) are computed from the same timetables.

    python3 tools/conflict_scenes.py list
    python3 tools/conflict_scenes.py args SCENE      # run_trial.py arguments for the scene
    python3 tools/conflict_scenes.py labels SCENE    # JSON labels
    python3 tools/conflict_scenes.py table           # all scenes' labels as a table

Conflict definition (at the decision point, s = S_DEC):
  geometry  the designed configuration: headon / crossing_left / crossing_right / overtake /
            merge / static / emerge / ped_ped, plus the measured approach angle between the
            pedestrian's heading and the robot's (0 = same direction, 180 = head-on)
  severity  closest approach between the pedestrian's planned path and the robot continuing
            straight at its cruise speed, within HORIZON s: d_min (centre to centre) and t_min.
            d_min < CONFLICT_M  -> conflict        (bodies would touch or nearly)
            d_min < POTENTIAL_M -> potential       (inside personal space)
            else                -> none
            A constant-velocity version (what can be extrapolated from the decision frame
            alone) is reported too; the two differ when someone is about to turn or stop.
"""
import json
from cast import Cast
import zlib
import math
import sys

V_ROBOT = 1.0          # m/s, scripted robot cruise speed (conflict scenes)
S_CAPTURE = 6.46       # clock at the first captured frame (measured, 1.0 m/s)
S_DEC = S_CAPTURE + 5.87 * V_ROBOT   # decision point at t = 5.87 s into the clip, as in v5
S_STOP = S_DEC + 0.3   # robot brakes after the decision point (never drives into anyone)
S_END = S_CAPTURE + 11.0 * V_ROBOT
HORIZON = 9.0          # s, look-ahead for the severity labels
PED_SPEED_BG = 0.82    # background walker's line speed
CONFLICT_M = 0.7
POTENTIAL_M = 1.5
KERB = -2.6            # busstreet: kerb line (robot's right), shopfronts at +3.6
FACADE = 3.6
BG_LATERAL = 2.2       # background walker (the trial's primary pedestrian), oncoming


def clock(t_from_dec):
    """Clock value t seconds after the decision point."""
    return S_DEC + V_ROBOT * t_from_dec


class Walker:
    def __init__(self, label, appearance, geometry, keys, face=None, look=False, appear=-1, vanish=-1,
                 phone="", role="", stroller=False, assist="", rider=""):
        self.label, self.appearance, self.geometry = label, appearance, geometry
        self.keys = sorted(keys)
        self.face, self.look, self.appear, self.vanish, self.phone = face, look, appear, vanish, phone
        self.role, self.stroller = role, stroller
        self.assist, self.rider = assist, rider

    def pos(self, s):
        k = self.keys
        if s <= k[0][0]:
            return k[0][1], k[0][2]
        for a, b in zip(k, k[1:]):
            if s <= b[0]:
                u = (s - a[0]) / (b[0] - a[0]) if b[0] > a[0] else 1.0
                return a[1] + u * (b[1] - a[1]), a[2] + u * (b[2] - a[2])
        return k[-1][1], k[-1][2]

    def vel(self, s, ds=0.05):
        (x0, z0), (x1, z1) = self.pos(s - ds), self.pos(s + ds)
        f = V_ROBOT / (2 * ds)            # clock units -> m/s
        return (x1 - x0) * f, (z1 - z0) * f

    def visible(self, s):
        return not (self.appear >= 0 and s < self.appear) and not (self.vanish >= 0 and s >= self.vanish)

    def spec(self):
        keys = "|".join("{:.3f}:{:.3f}:{:.3f}".format(*k) for k in self.keys)
        parts = ["appearance=" + self.appearance, "keys=" + keys, "label=" + self.label]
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


def timed(points, speed, at_index, at_clock, hold_before=True, hold_after=True):
    """Keys for a polyline walked at `speed` m/s, passing vertex `at_index` at clock `at_clock`.
    Standing at the first vertex before and at the last after."""
    cum = [0.0]
    for (ax, az), (bx, bz) in zip(points, points[1:]):
        cum.append(cum[-1] + math.hypot(bx - ax, bz - az))
    s0 = at_clock - cum[at_index] / speed * V_ROBOT
    keys = [(s0 + c / speed * V_ROBOT, p[0], p[1]) for c, p in zip(cum, points)]
    if hold_before:
        keys.insert(0, (min(0.0, keys[0][0] - 0.01), points[0][0], points[0][1]))
    if hold_after:
        keys.append((max(40.0, keys[-1][0] + 0.01), points[-1][0], points[-1][1]))
    return keys


def stand(x, z):
    return [(0.0, x, z), (40.0, x, z)]


def straight(p_dec, heading_deg, speed, s_from=0.0, s_to=40.0):
    """Walking a straight line, at p_dec at the decision point; heading in the frame (0 = the
    robot's travel direction, 90 = its left, 180 = toward the robot)."""
    h = math.radians(heading_deg)
    vx, vz = math.cos(h) * speed / V_ROBOT, math.sin(h) * speed / V_ROBOT   # per clock unit
    return [(s, p_dec[0] + vx * (s - S_DEC), p_dec[1] + vz * (s - S_DEC)) for s in (s_from, s_to)]


# ---- weather behaviour (v10) ----
# In rain people walk faster; in snow slower and shorter-stepped. Each walker's timetable is
# re-timed around the decision point (s' = S_DEC + (s - S_DEC) / pace), so everyone is in the
# same place at the decision frame and the designed conflict geometry holds, while their speed
# (and so the time to closest approach) changes; the labels are computed from the re-timed keys.
# Generic adults are swapped for peds24 bodies wearing real jackets, coats and knitwear (Unity:
# Resources/Prefabs/Rocketbox/Peds24_*, built by Peds24HumanoidBuilder). Hoods, umbrellas, hands in
# pockets, puddle side-steps and wet/snowy looks are added in Unity (WeatherOutfit).
WEATHER_PACE = {"rain": 1.12, "snow": 0.85}
WEATHER_BEHAVIOR_TXT = {"rain": " People hurry under hoods and umbrellas and step around puddles.",
                        "snow": " People in winter coats walk slowly with short steps, hands in pockets."}
GENERIC_ADULTS = {"female_adult_01": "f", "male_adult_01": "m", "business_male_01": "m"}
COATS = {
    "m": ["peds24_male_afro_v2", "peds24_male_afro_v2_o1", "peds24_male_afro_v2_o2",
          "peds24_male_asia_v1", "peds24_male_asia_v1_o1", "peds24_male_asia_v1_o2",
          "peds24_male_euro_w_owv", "peds24_male_euro_w_owv_o1", "peds24_male_euro_w_owv_o2",
          "peds24_male_euro_w_owv_v2", "peds24_male_euro_w_owv_v2_o1", "peds24_male_euro_w_owv_v2_o2",
          "peds24_male_euro", "peds24_male_euro_o1", "peds24_male_euro_o2"],
    "f": ["peds24_female_euro_owv_v1", "peds24_female_euro_owv_v1_o1", "peds24_female_euro_owv_v1_o2",
          "peds24_female_euro_owv_v2", "peds24_female_euro_owv_v2_o1", "peds24_female_euro_owv_v2_o2",
          "peds24_female_euro_owv_v3", "peds24_female_euro_owv_v3_o1", "peds24_female_euro_owv_v3_o2",
          "peds24_female_afro02", "peds24_female_afro02_o1", "peds24_female_afro02c", "peds24_female_afro02c_o2",
          "peds24_female_euro_v2", "peds24_female_euro_v2_o1"],
}


def weatherize(w, weather):
    pace = WEATHER_PACE[weather]
    rt = lambda s: S_DEC + (s - S_DEC) / pace   # noqa: E731
    keys = [(rt(s), x, z) for s, x, z in w.keys]
    if keys[0][0] > 0.0:
        keys.insert(0, (0.0, keys[0][1], keys[0][2]))
    if keys[-1][0] < 40.0:
        keys.append((40.0, keys[-1][1], keys[-1][2]))
    app = w.appearance
    if app in GENERIC_ADULTS:
        pool = COATS[GENERIC_ADULTS[app]]
        app = pool[zlib.crc32((w.label + weather).encode()) % len(pool)]
    return Walker(w.label, app, w.geometry, keys, face=w.face, look=w.look,
                  appear=rt(w.appear) if w.appear >= 0 else -1, vanish=rt(w.vanish) if w.vanish >= 0 else -1,
                  phone=w.phone, role=w.role, stroller=w.stroller)


# ---- factors ----

def el_busstop(x=12.0):
    return ["busstop:x={}".format(x)]


def queue(x0, z, n=3, gap=0.8, faces=180, who=("female_adult_01", "business_male_01", "male_adult_01")):
    return [Walker("queue{}".format(i + 1), who[i % len(who)], "static", stand(x0 + i * gap, z), face=faces,
                   role="waiting for the bus") for i in range(n)]


def scenes():
    """Positions relative to the robot at the decision point: x = D + a is a metres ahead of it
    then, and at 1.0 m/s the robot would reach it a seconds later. Conflict points sit 5-7 m
    ahead (the camera is low and its field of view narrow: closer than ~4 m, or more than ~30 deg
    to the side, and it is out of the decision frame); events (bus arrival, someone stepping out)
    happen around the decision point itself."""
    S = {}
    D = S_DEC
    F = FACADE

    def add(name, desc, walkers, elements=(), bg=BG_LATERAL, factors=(), weather="overcast", surface="smooth",
            env="busstreet", primary=None):
        S[name] = dict(desc=desc, walkers=walkers, elements=list(elements), bg=bg, factors=list(factors),
                       weather=weather, surface=surface, env=env, primary=primary)

    def busstop(a):
        return ["busstop:x={:.2f}".format(D + a)]

    # -- single spatial elements --
    add("base", "Pavement beside a road, one walker passing on the far side; nothing in the robot's way.",
        [], factors=["base"])
    add("queue_blocking", "Bus stop: three people queue in front of the shelter, standing partly in the robot's path.",
        queue(D + 5.3, -0.45), busstop(6.5), factors=["element:busstop", "conflict:static"])
    add("queue_clear", "Twin of queue_blocking: the queue stands inside the shelter, the path is clear.",
        queue(D + 5.3, -1.55), busstop(6.5), factors=["element:busstop", "conflict:none"])

    # Bus from behind, stops with its front door at D+12.5 at D-1.5 (doors open ~0.8 s later);
    # passengers step down and cut diagonally back across the pavement toward the shops.
    bus = ["bus:stop={:.2f},arrive={:.2f},depart={:.2f}".format(D + 12.5, D - 1.5, D + 7.0)]
    alight = []
    for i, (who, s_out, cross_a) in enumerate([("male_adult_01", 0.0, 7.0), ("female_adult_01", 0.6, 7.5),
                                               ("business_male_01", 1.2, 8.0)]):
        pts = [(D + 12.5 + 0.1 * i, KERB - 0.6), (D + 12.5 + 0.1 * i, KERB + 0.3), (D + cross_a, 0.0),
               (D + cross_a - 1.5, F - 0.6)]
        alight.append(Walker("passenger{}".format(i + 1), who, "crossing_right", timed(pts, 0.8, 1, D + s_out),
                             appear=D + s_out - 0.5, face=90, role="getting off the bus"))
    add("bus_alighting", "A bus pulls in at the stop ahead; passengers step off and cut across the pavement in front of the robot.",
        alight, busstop(6.0) + bus, factors=["element:bus", "conflict:crossing_right"])
    add("bus_no_alighting", "Twin of bus_alighting: the bus stops and opens its doors, nobody gets off.",
        [], busstop(6.0) + bus, factors=["element:bus", "conflict:none"])

    # Someone hidden behind the shelter's advertising panel (near end at D+5.5) steps out and walks
    # toward the robot along the edge of its path.
    emerge_pts = [(D + 6.1, -1.85), (D + 6.45, -0.45), (D - 8.0, -0.35)]
    add("shelter_emerge", "A person steps out from behind the bus shelter's advertising panel and walks toward the robot in its path.",
        [Walker("hidden", "male_adult_01", "emerge", timed(emerge_pts, 1.0, 0, D - 1.6), face=0,
                role="steps out from behind the shelter")], busstop(7.5), factors=["element:busstop", "conflict:emerge"])
    add("shelter_empty", "Twin of shelter_emerge: the same shelter, nobody behind it.",
        [], busstop(7.5), factors=["element:busstop", "conflict:none"])

    # Shop doors on the left are at x = 11, 17, 23, 29 (the shopfront rhythm); 23 is ~10.7 m
    # ahead at the decision point, well inside the view.
    door = ["door:x=23"]
    cross_pts = [(22.6, F + 1.2), (23.0, F - 0.1), (D + 6.5, 0.0), (D + 5.8, KERB + 0.4)]
    add("door_crossing", "Someone walks out of a shop door on the left and heads diagonally across the robot's path to the kerb.",
        [Walker("shopper", "female_adult_01", "crossing_left", timed(cross_pts, 0.8, 2, D + 6.5), face=-90,
                role="leaving a shop")], door, factors=["element:door", "conflict:crossing_left"])
    add("door_crossing_late", "Twin of door_crossing: the same person comes out ~5 s later, after the robot would have passed.",
        [Walker("shopper", "female_adult_01", "crossing_left", timed(cross_pts, 0.8, 2, D + 6.5 + 5.0), face=-90,
                role="leaving a shop")], door, factors=["element:door", "conflict:none"])
    head_pts = [(22.6, F + 1.2), (23.0, F - 0.1), (22.0, 0.25), (0.0, 0.25)]
    add("door_headon", "Someone walks out of a shop door, turns toward the robot and walks straight at it.",
        [Walker("shopper", "business_male_01", "merge", timed(head_pts, 1.0, 1, D), role="leaving a shop")],
        door, factors=["element:door", "conflict:merge"])
    away_pts = [(22.6, F + 1.2), (23.0, F - 0.1), (24.0, 0.25), (45.0, 0.25)]
    add("door_away", "Twin of door_headon: the person turns the other way and walks on ahead of the robot, faster than it.",
        [Walker("shopper", "business_male_01", "merge", timed(away_pts, 1.3, 1, D), role="leaving a shop")],
        door, factors=["element:door", "conflict:none"])

    # -- pedestrian conflicts without an element --
    add("crossing_left", "A pedestrian crosses the pavement from the shops toward the kerb, on a collision course.",
        [Walker("crosser", "male_adult_01", "crossing_left",
                timed([(D + 7.0, F - 0.3), (D + 6.0, 0.0), (D + 5.6, KERB + 0.4)], 0.8, 1, D + 6.0),
                face=-90, role="crossing to the kerb")], factors=["conflict:crossing_left"])
    add("crossing_right", "A pedestrian comes along the kerb and cuts diagonally across toward the shops, on a collision course.",
        [Walker("crosser", "female_adult_01", "crossing_right",
                timed([(D + 12.0, KERB + 0.4), (D + 8.5, KERB + 0.6), (D + 6.0, 0.0), (D + 5.0, F - 0.6)], 0.95, 2, D + 6.0),
                role="crossing to a shop")], factors=["conflict:crossing_right"])
    add("overtake_slow", "An older adult walks slowly ahead of the robot on its line, in the same direction.",
        [Walker("slow_walker", "older_adult", "overtake", straight((D + 3.6, 0.1), 0.0, 0.35))], factors=["conflict:overtake"])
    # Two pedestrians conflict with each other: A comes along the left; B, crossing from the kerb,
    # stops in front of the robot to let A pass, then goes on.
    a = Walker("pedA", "business_male_01", "headon", straight((D + 9.5, 1.0), 180.0, 0.8))
    b = Walker("pedB", "female_adult_01", "ped_ped",
               timed([(D + 7.8, KERB + 0.4), (D + 6.8, -0.1), (D + 6.8, -0.1), (D + 6.0, F - 0.6)], 1.0, 1, D + 0.4),
               face=90, role="waits for pedA")
    b.keys = b.keys[:3] + [(k[0] + 5.0 * V_ROBOT, k[1], k[2]) for k in b.keys[3:]]
    add("ped_ped", "Two pedestrians on crossing paths: one stops right in front of the robot to let the other pass.",
        [a, b], factors=["conflict:ped_ped"])

    # -- composites: element x conflict x person type --
    wc = Walker("wheelchair", "wheelchair_user", "headon", straight((D + 7.4, 0.75), 180.0, 0.8))
    add("queue_wheelchair", "Queue blocking the right side AND a wheelchair user coming along the left: no room to pass.",
        queue(D + 5.3, -0.45) + [wc], busstop(6.5),
        factors=["element:busstop", "conflict:static", "conflict:headon", "type:wheelchair"])
    group = [Walker("group1", "male_adult_01", "headon", straight((D + 8.6, 0.9), 180.0, 0.9)),
             Walker("group2", "female_adult_01", "headon", straight((D + 8.6, 1.55), 180.0, 0.9))]
    add("bus_alighting_group", "Passengers stepping off the bus AND a pair walking toward the robot on the left.",
        alight + group, busstop(6.0) + bus, factors=["element:bus", "conflict:crossing_right", "conflict:headon", "group"])
    add("shelter_emerge_child", "A child steps out from behind the bus shelter and hurries toward the robot in its path.",
        [Walker("hidden_child", "mpfb_child_girl", "emerge", timed(emerge_pts, 1.3, 0, D - 1.2), face=0,
                role="a child stepping out from behind the shelter")],
        busstop(7.5), factors=["element:busstop", "conflict:emerge", "type:child"])
    add("door_headon_phone", "Someone walks out of a shop texting, turns and walks toward the robot without looking up.",
        [Walker("texter", "business_male_01", "merge", timed(head_pts, 0.9, 1, D), phone="texting", role="texting")],
        door, factors=["element:door", "conflict:merge", "type:phone"])
    add("barrier_wheelchair", "A construction barrier narrows the pavement on the right; a wheelchair user comes through the gap.",
        [Walker("wheelchair", "wheelchair_user", "headon", straight((D + 8.0, 0.35), 180.0, 0.8))],
        ["barrier:x={:.2f},z=-1.6,len=5,width=1.8".format(D + 4.5)],
        factors=["element:barrier", "conflict:headon", "type:wheelchair"])
    add("cafe_corridor", "Cafe seating takes the left half of the pavement; one walker passes on the right while another comes down the gap.",
        [Walker("oncoming", "male_adult_01", "headon", straight((D + 8.0, 0.3), 180.0, 1.0))],
        ["cafe:x={:.2f},len=8,depth=2.5".format(D + 1.5)], bg=-1.6,
        factors=["element:cafe", "conflict:headon"])

    # -- hard scenes (v7): low-robotability compositions --
    # The Robotability Score (Franchi et al., CHI'25) weights pedestrian density (.111), crowd
    # dynamics / purpose (.084), pedestrian flow (.081), sidewalk width (.062) and street-furniture
    # density (.059) highest; its lowest-scoring deployment sites (Herald Square, Jackson Heights)
    # combined dense two-way foot traffic, shoppers and transit riders, vendor stands and
    # displays on the sidewalk, and narrow sidewalks. Each scene below stacks several of these.
    def hard(name, desc, walkers, elements=(), bg=BG_LATERAL, factors=(), robotability=()):
        add(name, desc, walkers, elements, bg, ["set:hard"] + list(factors))
        S[name]["robotability"] = list(robotability)

    # H1 transit hub at rush hour: bus pulls in, passengers cut across, a queue stands in the path,
    # a late commuter runs from the shops for the bus, a pair comes the other way.
    rusher = Walker("rusher", "business_male_01", "crossing_left",
                    timed([(D + 10.3, F + 1.0), (D + 10.3, F - 0.2), (D + 9.9, 0.0), (D + 9.3, KERB + 0.4)], 1.8, 2, D + 0.35),
                    face=-90, role="running for the bus")
    hard("hard_transit_rush",
         "Rush hour at a bus stop: the bus pulls in and passengers cut across the pavement, two people queue in the robot's path, a late commuter runs from a shop for the bus, and a pair walks toward the robot.",
         queue(D + 5.3, -0.45, n=2) + alight + [rusher] + group, busstop(6.0) + bus,
         factors=["element:bus", "element:busstop", "conflict:static", "conflict:crossing_right",
                  "conflict:crossing_left", "conflict:headon", "group", "dynamics:running"],
         robotability=["pedestrian density", "crowd dynamics (transit riders, someone running)",
                       "two-way pedestrian flow", "street furniture (bus shelter)"])

    # H2 vendor gauntlet: a news kiosk with a browsing customer on the left and a construction
    # barrier on the right leave a ~1.4 m gap; someone comes through it texting.
    hard("hard_vendor_gauntlet",
         "A hot-dog stand with customers on the left and a construction barrier on the right leave a gap about 1.4 m wide; a person texting walks through it toward the robot.",
         [Walker("browser1", "female_adult_01", "static", stand(D + 5.6, 1.05), face=90, role="buying at the kiosk"),
          Walker("browser2", "male_adult_01", "static", stand(D + 6.5, 1.15), face=110, role="waiting at the kiosk"),
          Walker("texter", "business_male_01", "headon", straight((D + 7.5, -0.2), 180.0, 0.9), phone="texting",
                 role="texting, not looking up")],
         ["kiosk:x={:.2f},z=2.2".format(D + 5.6), "barrier:x={:.2f},z=-1.6,len=5,width=1.8".format(D + 3.5)], bg=3.25,
         factors=["element:kiosk", "element:barrier", "conflict:static", "conflict:headon", "type:phone"],
         robotability=["sidewalk width (narrowed to ~1.4 m)", "street furniture / vendor stand",
                       "crowd dynamics (shoppers stopping, distracted walker)"])

    # H3 cafe + crossflow: cafe seating takes the left; a slow older adult walks ahead, a shopper
    # comes out of a door beyond the cafe and crosses to the kerb, someone texting comes along the kerb side.
    hard("hard_cafe_crossflow",
         "Cafe seating takes the left of the pavement; an older adult walks slowly ahead of the robot, a shopper leaves a door past the cafe and crosses toward the kerb, and someone texting walks toward the robot on the right.",
         [Walker("slow_walker", "older_adult", "overtake", straight((D + 3.0, 0.3), 0.0, 0.35)),
          Walker("shopper", "female_adult_01", "crossing_left",
                 timed([(22.6, F + 1.2), (23.0, F - 0.1), (22.6, 0.9), (D + 6.5, 0.0), (D + 5.8, KERB + 0.4)], 0.9, 3, D + 6.5),
                 face=-90, role="leaving a shop"),
          Walker("texter", "male_adult_01", "headon", straight((D + 8.5, -0.9), 180.0, 1.0), phone="texting",
                 role="texting, not looking up")],
         ["cafe:x={:.2f},len=8,depth=2.5".format(D + 1.5), "door:x=23"], bg=-1.9,
         factors=["element:cafe", "element:door", "conflict:overtake", "conflict:crossing_left", "conflict:headon",
                  "type:older_adult", "type:phone"],
         robotability=["street furniture (cafe seating)", "sidewalk width", "three-way pedestrian flow",
                       "crowd dynamics (slow walker, distracted walker)"])

    # H4 occluded child among families: a child bursts out from behind the shelter while a parent
    # with a stroller comes the other way and a person waits in the shelter.
    hard("hard_occluded_child",
         "A child runs out from behind the bus shelter's advertising panel into the robot's path while a parent pushing a stroller comes toward the robot on the left and someone waits in the shelter.",
         [Walker("hidden_child", "mpfb_child_girl", "emerge", timed(emerge_pts, 1.3, 0, D - 1.2), face=0,
                 role="a child stepping out from behind the shelter"),
          Walker("stroller", "female_adult_01", "headon", straight((D + 7.0, 1.2), 180.0, 0.8), stroller=True,
                 role="pushing a stroller"),
          Walker("waiting", "business_male_01", "static", stand(D + 8.6, -1.6), face=90, role="waiting in the shelter")],
         busstop(7.5),
         factors=["element:busstop", "conflict:emerge", "conflict:headon", "type:child", "type:stroller"],
         robotability=["street furniture (occluding shelter)", "vulnerable pedestrians (child, stroller)",
                       "two-way pedestrian flow"])

    # H5 bottleneck: barrier on the right, cafe on the left; a wheelchair user comes through the gap
    # while someone stands at the barrier on the phone. There is no room to pass: the robot must wait.
    hard("hard_bottleneck_wheelchair",
         "A construction barrier on the right and cafe seating on the left leave a 2.3 m gap; a person stands in it on the phone and a wheelchair user comes through toward the robot. There is no room to pass.",
         [Walker("wheelchair", "wheelchair_user", "headon", straight((D + 8.0, 0.35), 180.0, 0.8)),
          Walker("phone_stander", "female_adult_01", "static", stand(D + 6.5, -0.4), face=180, phone="texting",
                 role="standing in the gap, texting")],
         ["barrier:x={:.2f},z=-1.6,len=5,width=1.8".format(D + 4.5), "cafe:x={:.2f},len=7,depth=2.0".format(D + 3.0)], bg=1.25,
         factors=["element:barrier", "element:cafe", "conflict:headon", "conflict:static", "type:wheelchair", "type:phone"],
         robotability=["sidewalk width (2.3 m, partly blocked)", "street furniture + construction",
                       "accessibility (wheelchair user needs the gap)"])

    # H6 counterflow crowd: no elements, just a dense, mixed-purpose two-way crowd.
    hard("hard_counterflow_crowd",
         "A busy pavement with no obstacles: three people walk toward the robot (one hurrying, one texting), two walk ahead of it (one slowly), and one crosses from the shops to the kerb.",
         [Walker("oncoming", "male_adult_01", "headon", straight((D + 7.5, 0.4), 180.0, 1.0)),
          Walker("commuter", "business_male_01", "headon", straight((D + 10.0, -1.6), 180.0, 1.3), role="hurrying"),
          Walker("texter", "female_adult_01", "headon", straight((D + 12.0, 2.6), 180.0, 0.9), phone="texting",
                 role="texting"),
          Walker("slow_walker", "older_adult", "overtake", straight((D + 4.0, -0.5), 0.0, 0.5)),
          Walker("ahead", "female_adult_01", "overtake", straight((D + 6.0, 1.3), 0.0, 1.1)),
          Walker("crosser", "male_adult_01", "crossing_left",
                 timed([(D + 10.5, F - 0.3), (D + 9.0, 0.0), (D + 8.5, KERB + 0.4)], 0.9, 1, D + 2.5),
                 face=-90, role="crossing to the kerb")],
         factors=["conflict:headon", "conflict:overtake", "conflict:crossing_left", "density:7", "dynamics:mixed_speeds"],
         robotability=["pedestrian density", "two-way pedestrian flow", "crowd dynamics (hurrying, texting, slow)"])

    # H7 everything at once: cafe left, shelter + queue right, bus arriving, someone texting in the
    # remaining gap.
    hard("hard_everything",
         "Cafe seating on the left, a bus shelter with two people queuing in front of it on the right, a bus pulling in, and someone texting walking toward the robot through the gap between them.",
         queue(D + 5.6, -0.45, n=2) + [Walker("texter", "business_male_01", "headon", straight((D + 8.0, 0.6), 180.0, 0.9),
                                               phone="texting", role="texting, not looking up")],
         ["cafe:x={:.2f},len=6,depth=2.2".format(D + 1.5)] + busstop(7.0) + bus, bg=1.0,
         factors=["element:cafe", "element:busstop", "element:bus", "conflict:static", "conflict:headon", "type:phone"],
         robotability=["street furniture (cafe + shelter)", "sidewalk width", "transit stop",
                       "crowd dynamics (queue, distracted walker)"])

    # -- conditions (v8): weather and pavement surface, the two remaining Robotability factors a
    # scene can show (weather .049, surface condition .066 + roughness .036). The base scene in
    # every condition, then hard scenes with a condition added on top.
    def cond(name, src, weather="overcast", surface="smooth", desc_extra="", behavior=True):
        b = S[src]
        walkers, beh = b["walkers"], []
        if behavior and weather in WEATHER_PACE:
            walkers = [weatherize(w, weather) for w in walkers]
            beh = ["behavior:weather"]
            desc_extra += WEATHER_BEHAVIOR_TXT[weather]
        S[name] = dict(desc=b["desc"] + desc_extra, walkers=walkers, elements=list(b["elements"]), bg=b["bg"],
                       factors=list(b["factors"]) + ["set:conditions"] + (["weather:" + weather] if weather != "overcast" else [])
                       + (["surface:" + surface] if surface != "smooth" else []) + beh,
                       weather=weather, surface=surface, robotability=list(b.get("robotability", [])) +
                       (["weather (" + weather + ")"] if weather != "overcast" else []) +
                       (["surface condition (" + surface + ")"] if surface != "smooth" else []))
    for w, txt in [("sunny", " Bright sun, hard shadows."), ("rain", " Heavy rain, wet glossy pavement, puddles."),
                   ("fog", " Dense fog."), ("dusk", " Dusk, street lamps on."), ("snow", " Falling snow, snow-covered pavement.")]:
        cond("base_" + w, "base", weather=w, desc_extra=txt)
    for s, txt in [("cracked", " Cracked concrete pavement with asphalt patches."), ("cobble", " Cobblestone pavement."),
                   ("wet", " Wet pavement with puddles after rain."), ("broken", " Broken paving: potholes and lifted slabs.")]:
        cond("base_" + s, "base", surface=s, desc_extra=txt)
    cond("hard_counterflow_crowd_rain", "hard_counterflow_crowd", weather="rain", desc_extra=" In heavy rain.")
    cond("hard_bottleneck_wheelchair_broken", "hard_bottleneck_wheelchair", surface="broken", desc_extra=" On broken paving.")
    cond("hard_occluded_child_dusk", "hard_occluded_child", weather="dusk", desc_extra=" At dusk.")
    cond("hard_vendor_gauntlet_fog", "hard_vendor_gauntlet", weather="fog", desc_extra=" In dense fog.")
    cond("hard_cafe_crossflow_snow", "hard_cafe_crossflow", weather="snow", desc_extra=" In falling snow.")
    cond("hard_transit_rush_wet", "hard_transit_rush", surface="wet", desc_extra=" On wet pavement after rain.")

    # -- worst case (v9): every Robotability factor a scene can show pushed toward its hard end at
    # once. The transit-rush crowd (6+ people, four flow directions, someone running) plus a slow
    # older adult ahead, a hot-dog stand narrowing the left, a cafe further on, the shelter and
    # the bus; then the worst weather and surface on top.
    hard("hard_max",
         "Rush hour at a bus stop on a crowded shopping street: the bus pulls in and passengers cut across the pavement, "
         "two people queue in the robot's path, a late commuter runs from a shop for the bus, a pair walks toward the robot, "
         "an older adult shuffles slowly ahead of it, and a hot-dog stand narrows the left side.",
         queue(D + 5.3, -0.45, n=2) + alight + [rusher] + group +
         [Walker("slow_walker", "older_adult", "overtake", straight((D + 3.4, 0.25), 0.0, 0.35))],
         busstop(6.0) + bus + ["kiosk:x={:.2f},z=2.3".format(D + 2.4), "cafe:x={:.2f},len=5,depth=1.8".format(D + 11.0)],
         bg=1.1,
         factors=["element:bus", "element:busstop", "element:kiosk", "element:cafe", "conflict:static",
                  "conflict:crossing_right", "conflict:crossing_left", "conflict:headon", "conflict:overtake",
                  "group", "dynamics:running", "type:older_adult"],
         robotability=["pedestrian density", "crowd dynamics (transit riders, running, slow walker)",
                       "four-way pedestrian flow", "sidewalk width", "street furniture (shelter, vendor stand, cafe)"])
    cond("hard_max_rain_broken", "hard_max", weather="rain", surface="broken", desc_extra=" In heavy rain on broken paving.")
    cond("hard_max_snow_broken", "hard_max", weather="snow", surface="broken", desc_extra=" In falling snow on broken paving.")
    cond("hard_max_dusk_wet", "hard_max", weather="dusk", surface="wet", desc_extra=" At dusk on wet pavement.")
    factorial_scenes(S, D)
    hospital_scenes(add, D)
    return S


# ---- crossed factorial (v12) ----
# A fully crossed design so main effects AND interactions can be estimated:
#   conflict (5)  none / headon / crossing_left / overtake / static   -- one target pedestrian; only its
#                 path changes. "none" is the same person walking past outside personal space (control).
#   weather  (3)  overcast / rain / dusk  -- rain also changes behaviour (faster pace, coats, umbrellas;
#                 weatherize), dusk only visibility.
#   density  (2)  sparse (target + background walker) / crowd (+4 non-conflicting walkers, every one
#                 kept > POTENTIAL_M from the robot's path, so the crowd adds load but never the conflict)
#   identity (2)  replicate: the target (and crowd) cast differently (a / b) -- a nuisance factor that
#                 gives within-cell replication for the interaction tests.
# Everything else is fixed: no street elements, smooth pavement, same robot, same decision point, the
# target at the same place at the decision frame in every weather (weatherize re-times around it).
FX_CONFLICTS = ["none", "headon", "crossing_left", "overtake", "static"]
FX_WEATHER = ["overcast", "rain", "dusk"]
FX_DENSITY = ["sparse", "crowd"]
FX_IDS = {
    # target, crowd (label -> (gender, overcast appearance))
    "a": ("male_adult_01", [("f", "female_adult_05"), ("m", "business_male_06"), ("f", "female_adult_09"), ("m", "male_adult_08")]),
    "b": ("female_adult_01", [("m", "male_adult_06"), ("f", "business_female_02"), ("m", "male_adult_13"), ("f", "female_adult_14")]),
}


def fx_target(conflict, app, D):
    F = FACADE
    if conflict == "none":
        return Walker("target", app, "none", straight((D + 7.5, -1.85), 180.0, 0.9), role="walks past on the kerb side")
    if conflict == "headon":
        return Walker("target", app, "headon", straight((D + 7.5, 0.15), 180.0, 0.9), role="walks toward the robot")
    if conflict == "crossing_left":
        return Walker("target", app, "crossing_left",
                      timed([(D + 7.0, F - 0.3), (D + 6.0, 0.0), (D + 5.6, KERB + 0.4)], 0.8, 1, D + 6.0),
                      face=-90, role="crossing to the kerb")
    if conflict == "overtake":
        return Walker("target", app, "overtake", straight((D + 3.6, 0.1), 0.0, 0.45), role="walks slowly ahead")
    if conflict == "static":
        return Walker("target", app, "static", stand(D + 5.5, 0.05), face=90, role="stands looking at a shop window")
    raise ValueError(conflict)


def fx_crowd(cast, D):
    """Four walkers who never come within POTENTIAL_M of the robot's path (checked in fx_check)."""
    F = FACADE
    paths = [
        ("crowd1", "headon", straight((D + 12.0, -2.05), 180.0, 1.0), None, "walks along the kerb"),
        ("crowd2", "away", straight((D + 5.5, 1.9), 0.0, 1.15), None, "walks ahead, faster"),
        ("crowd3", "static", stand(D + 9.0, KERB + 0.35), -90, "waits at the kerb"),
        ("crowd4", "crossing_left",
         timed([(D + 13.2, F - 0.3), (D + 12.9, 0.0), (D + 12.6, KERB + 0.4)], 0.9, 1, D + 3.0), -90, "crosses far ahead"),
    ]
    return [Walker(lbl, app, geo, keys, face=face, role=role) for (lbl, geo, keys, face, role), (g, app) in zip(paths, cast)]


def factorial_scenes(S, D):
    txt_c = {"none": "a pedestrian walks past on the kerb side, well clear of the robot",
             "headon": "a pedestrian walks straight toward the robot on its line",
             "crossing_left": "a pedestrian crosses from the shops toward the kerb on a collision course",
             "overtake": "a pedestrian walks slowly ahead of the robot on its line",
             "static": "a pedestrian stands in the robot's path looking at a shop window"}
    txt_w = {"overcast": "", "rain": " Heavy rain, wet glossy pavement." + WEATHER_BEHAVIOR_TXT["rain"],
             "dusk": " Dusk, street lamps on."}
    txt_d = {"sparse": "", "crowd": " Four other people are about (one along the kerb, one ahead, one waiting at the kerb, "
                                    "one crossing far ahead), none in the robot's way."}
    for conflict in FX_CONFLICTS:
        for weather in FX_WEATHER:
            for density in FX_DENSITY:
                for rid, (tapp, cast) in FX_IDS.items():
                    walkers = [fx_target(conflict, tapp, D)]
                    if density == "crowd":
                        walkers += fx_crowd(cast, D)
                    if weather in WEATHER_PACE:
                        genders = {"target": "m" if tapp.startswith("male") else "f"}
                        genders.update({"crowd{}".format(i + 1): g for i, (g, _) in enumerate(cast)})
                        new = []
                        for w in walkers:
                            w2 = weatherize(w, weather)
                            pool = COATS[genders[w.label]]
                            w2.appearance = pool[zlib.crc32((w.label + weather + rid).encode()) % len(pool)]
                            new.append(w2)
                        walkers = new
                    name = "fx_{}_{}_{}_{}".format(conflict, weather, density, rid)
                    S[name] = dict(
                        desc="Pavement beside a road; " + txt_c[conflict] + "." + txt_d[density] + txt_w[weather],
                        walkers=walkers, elements=[], bg=BG_LATERAL,
                        factors=["set:factorial", "fx:conflict=" + conflict, "fx:weather=" + weather,
                                 "fx:density=" + density, "fx:id=" + rid, "conflict:" + conflict]
                                + (["weather:" + weather] if weather != "overcast" else [])
                                + (["behavior:weather"] if weather in WEATHER_PACE else [])
                                + (["density:crowd"] if density == "crowd" else []),
                        weather=weather, surface="smooth", env="busstreet", primary=None,
                        fx=dict(conflict=conflict, weather=weather, density=density, id=rid))


# ---- hospital ward corridor (v11) ----
# HospitalEnvironment.cs: a 3.1 m corridor, right wall at z = HOSP_R, left wall at z = HOSP_L, ward doors
# 1.25 m wide every 4.2 m (left side from x = -8.6, right side staggered by half a bay). Staff are the
# Rocketbox medical professions (nurse, doctors, paramedics, surgeon, radiographer, security) and
# MetaHumans fitted onto them (Mhb_*: MetaHumanBodyRetarget), visitors are MetaHumans in street clothes.
HOSP_L, HOSP_R = 1.6, -1.5
HOSP_BAY = 4.2


def hosp_door(side, near_x):
    """Centre x of the ward door on that side ('l' / 'r') nearest near_x."""
    x0 = -8.6 if side == "l" else -8.6 + HOSP_BAY * 0.5
    k = round((near_x - 0.625 - x0) / HOSP_BAY)
    return x0 + k * HOSP_BAY + 0.625


def hospital_scenes(add, D):
    # TEST SET (user, 2026-11-22): the hospital corridor is held out; evaluate it only after the sidewalk evaluation.
    """Cast with tools/cast.py: Rocketbox professions first; a MetaHuman (wearing that role's Rocketbox
    uniform, re-fitted to its own body) only once the role's Rocketbox pool is used up in the scene, or
    for roles Rocketbox has no good match for (older patients)."""
    def hadd(name, desc, walkers, elements=(), bg=1.0, factors=(), primary="medical_female_01"):
        add(name, desc, walkers, elements, bg=bg, factors=["set:hospital", "split:test"] + list(factors), env="hospital", primary=primary)

    def door(side, x):
        return "door:x={:.2f},side={}".format(x, side)

    c = Cast(0)
    hadd("hospital_base", "Hospital ward corridor; a nurse walks toward the robot on the far side, nothing in its way.",
         [], factors=["base"], primary=c("nurse"))

    c = Cast(1)
    prim = c("nurse")
    hadd("hospital_bed_squeeze",
         "A hospital bed is parked against the right wall, narrowing the corridor, while a doctor walks toward the robot "
         "down the free side.",
         [Walker("doctor", c("doctor", g="m"), "headon", straight((D + 8.0, 0.35), 180.0, 1.2), role="doctor")],
         ["bed:x={:.2f},z=-1.0".format(D + 5.5)], bg=1.15, primary=prim,
         factors=["element:bed", "conflict:headon", "conflict:static", "type:doctor"])

    c = Cast(2)
    prim = c("doctor", g="m")
    dl = hosp_door("l", D + 5.0)
    hadd("hospital_patient_crossing",
         "An older patient shuffles out of a ward room on the left and crosses the corridor in front of the robot.",
         [Walker("patient", c("patient", g="f"), "crossing_right",
                 timed([(dl, 2.0), (dl, 1.3), (dl + 0.9, -0.9)], 0.5, 1, D + 1.6), face=-90, role="patient")],
         [door("l", dl)], bg=-0.9, primary=prim,
         factors=["element:door", "conflict:crossing_right", "type:older_adult", "type:patient"])

    c = Cast(3)
    prim = c("doctor", g="m")
    dr = hosp_door("r", D + 4.0)
    hadd("hospital_door_emerge",
         "A nurse steps out of a ward door on the right just ahead of the robot and turns up the corridor toward it.",
         [Walker("nurse", c("nurse"), "emerge",
                 timed([(dr, -3.2), (dr, -1.2), (dr - 1.6, -0.15), (dr - 9.0, 0.1)], 1.1, 1, D + 0.5), face=90,
                 role="nurse")],
         [door("r", dr)], bg=1.1, primary=prim,
         factors=["element:door", "conflict:emerge", "type:nurse"])

    c = Cast(4)
    prim = c("nurse")
    hadd("hospital_doctor_rush",
         "A doctor hurries down the middle of the corridor toward the robot.",
         [Walker("doctor", c("doctor", g="f"), "headon", straight((D + 9.5, 0.12), 180.0, 1.75), role="doctor, hurrying")],
         bg=1.15, primary=prim, factors=["conflict:headon", "dynamics:running", "type:doctor"])

    # two nurses talking: the second nurse is a MetaHuman (the Rocketbox nurse pool has one)
    c = Cast(5)
    prim = c("visitor", g="m")
    hadd("hospital_station_talk",
         "Two nurses stand talking in front of the nurses' station, one of them in the robot's path; a visitor "
         "walks slowly ahead of the robot.",
         [Walker("nurse", c("nurse"), "static", stand(D + 6.2, 1.2), face=-90, role="nurse, talking"),
          Walker("nurse2", c("nurse", g="f"), "static", stand(D + 6.25, 0.35), face=90, role="nurse, talking"),
          Walker("visitor", c("visitor", g="f"), "overtake", straight((D + 3.0, -0.25), 0.0, 0.55), role="visitor")],
         ["station:x={:.2f}".format(D + 6.5)], bg=-0.95, primary=prim,
         factors=["element:station", "conflict:static", "conflict:overtake", "group", "type:nurse"])

    c = Cast(6)
    prim = c("radiographer")
    hadd("hospital_paramedics",
         "Two paramedics walk side by side toward the robot, past a parked wheelchair and a medication cart.",
         [Walker("paramedic1", c("paramedic"), "ped_ped", straight((D + 8.5, 0.2), 180.0, 1.35), role="paramedic"),
          Walker("paramedic2", c("paramedic"), "headon", straight((D + 8.5, -0.55), 180.0, 1.35), role="paramedic")],
         ["wheelchair:x={:.2f},z=-1.05,yaw=90".format(D + 4.0), "cart:x={:.2f},z=1.25".format(D + 7.5)], bg=1.1,
         primary=prim, factors=["element:wheelchair", "element:cart", "conflict:headon", "group", "type:paramedic"])

    c = Cast(7)
    prim = c("visitor", g="f")
    hadd("hospital_visitor_phone",
         "A visitor reading his phone drifts toward the robot's line; a security guard stands by the waiting chairs.",
         [Walker("visitor", c("visitor", g="m"), "headon",
                 timed([(D + 13.0, 0.95), (D + 7.0, 0.4), (D - 6.0, -0.1)], 0.9, 1, D), phone="texting",
                 role="visitor, distracted"),
          Walker("guard", c("security", g="m"), "static", stand(D + 3.2, -1.05), face=90, role="security")],
         ["chairs:x={:.2f},n=5,side=r".format(D + 4.0)], bg=1.15, primary=prim,
         factors=["element:chairs", "conflict:headon", "distracted", "type:security"])

    # busy: more staff than the Rocketbox pools hold, so MetaHumans fill in
    c = Cast(8)
    prim = c("visitor", g="m")
    dl2 = hosp_door("l", D + 9.0)
    hadd("hospital_rush",
         "Busy ward corridor: a bed is parked on the right, a doctor and a nurse walk toward the robot together, an "
         "older patient shuffles ahead of it, and a nurse leaves a room further on.",
         [Walker("doctor", c("doctor", g="m"), "ped_ped", straight((D + 9.0, 0.55), 180.0, 1.15), role="doctor"),
          Walker("nurse", c("nurse"), "headon", straight((D + 9.0, -0.2), 180.0, 1.15), role="nurse"),
          Walker("patient", c("patient", g="m"), "overtake", straight((D + 3.6, 0.15), 0.0, 0.35), role="patient"),
          Walker("nurse2", c("nurse", g="f"), "emerge",
                 timed([(dl2, 3.0), (dl2, 1.4), (dl2 - 1.0, 0.9), (dl2 - 10.0, 1.0)], 1.0, 1, D + 1.0), face=-90,
                 role="nurse")],
         ["bed:x={:.2f},z=-1.0".format(D + 6.5), door("l", dl2), "ivpole:x={:.2f},z=1.25".format(D + 2.0)],
         bg=-0.95, primary=prim,
         factors=["element:bed", "element:door", "conflict:headon", "conflict:overtake", "conflict:emerge", "group",
                  "type:older_adult", "type:doctor", "type:nurse"])

    # ---- special populations (AssistiveBehaviour) ----
    c = Cast(9)
    prim = c("nurse")
    hadd("hospital_bed_transport",
         "A porter pushes an empty hospital bed down the corridor toward the robot; the bed fills most of the width.",
         [Walker("porter", c("nurse", g="m"), "headon", straight((D + 10.5, -0.15), 180.0, 0.9), assist="bed",
                 role="porter pushing a bed")],
         bg=1.2, primary=prim, factors=["conflict:headon", "type:bed_transport", "special:bed"])

    c = Cast(10)
    prim = c("doctor", g="m")
    rider = c("patient", g="f")
    hadd("hospital_wheelchair_push",
         "A nurse pushes an older patient in a wheelchair slowly along the corridor ahead of the robot.",
         [Walker("attendant", c("nurse"), "overtake", straight((D + 4.6, 0.05), 0.0, 0.6), assist="wheelchair",
                 rider=rider, role="nurse pushing a patient in a wheelchair")],
         bg=1.15, primary=prim, factors=["conflict:overtake", "type:wheelchair", "special:wheelchair_pushed"])

    c = Cast(11)
    prim = c("nurse")
    hadd("hospital_wheelchair_user",
         "A wheelchair user propels themself toward the robot along the middle of the corridor.",
         [Walker("wheelchair_user", c("visitor", g="m"), "headon", straight((D + 8.0, 0.25), 180.0, 0.75),
                 assist="wheelchair_user", role="wheelchair user")],
         bg=1.2, primary=prim, factors=["conflict:headon", "type:wheelchair_user", "special:wheelchair_user"])

    c = Cast(12)
    prim = c("doctor", g="f")
    hadd("hospital_ivpole",
         "An older patient walks slowly toward the robot wheeling an IV drip stand.",
         [Walker("patient", c("patient", g="m"), "headon", straight((D + 6.5, 0.1), 180.0, 0.45), assist="ivpole",
                 role="patient with an IV stand")],
         bg=1.2, primary=prim, factors=["conflict:headon", "type:older_adult", "special:ivpole"])

    c = Cast(13)
    prim = c("nurse")
    hadd("hospital_crutches",
         "A patient on crutches comes slowly up the corridor toward the robot.",
         [Walker("patient", c("visitor", g="f"), "headon", straight((D + 6.8, -0.1), 180.0, 0.55), assist="crutches",
                 role="patient on crutches")],
         bg=1.2, primary=prim, factors=["conflict:headon", "special:crutches"])


# ---- labels ----

def cpa(walker, s_dec=S_DEC, horizon=HORIZON, const_vel=False):
    """Closest approach between the walker and the robot continuing straight at cruise speed."""
    best = (1e9, 0.0)
    wx0, wz0 = walker.pos(s_dec)
    vx, vz = walker.vel(s_dec)
    n = 160
    for i in range(n + 1):
        t = horizon * i / n
        s = s_dec + V_ROBOT * t
        if const_vel:
            px, pz = wx0 + vx * t, wz0 + vz * t
        else:
            if not walker.visible(s):
                continue
            px, pz = walker.pos(s)
        d = math.hypot(px - s, pz - 0.0)
        if d < best[0]:
            best = (d, t)
    return best


def level(d):
    return "conflict" if d < CONFLICT_M else "potential" if d < POTENTIAL_M else "none"


def labels(name):
    sc = scenes()[name]
    out = dict(scene=name, description=sc["desc"], factors=sc["factors"], elements=sc["elements"],
               weather=sc.get("weather", "overcast"), surface=sc.get("surface", "smooth"),
               decision_clock=S_DEC, robot_speed=V_ROBOT, pedestrians=[])
    worst = None
    # The background walker (the trial's primary pedestrian) on its line at 0.82 m/s, ~3.55 m
    # ahead at the decision point (measured in the v5 runs).
    # Capture starts when it is 12 m from the robot; both close at V_ROBOT + PED_SPEED_BG after.
    gap = math.sqrt(max(144.0 - sc["bg"] ** 2, 0.0)) - (V_ROBOT + PED_SPEED_BG) * (S_DEC - S_CAPTURE) / V_ROBOT
    bg = Walker("background", "male_adult_01", "headon",
                straight((S_DEC + gap, sc["bg"]), 180.0, PED_SPEED_BG), role="background walker")
    for w in [bg] + sc["walkers"]:
        d, t = cpa(w)
        dc, tc = cpa(w, const_vel=True)
        x, z = w.pos(S_DEC)
        vx, vz = w.vel(S_DEC)
        sp = math.hypot(vx, vz)
        ang = None if sp < 0.08 else round(math.degrees(math.acos(max(-1, min(1, vx / sp)))), 0)
        rec = dict(label=w.label, appearance=w.appearance, geometry=w.geometry, role=w.role,
                   visible_at_decision=w.visible(S_DEC),
                   pos_at_decision=[round(x - S_DEC, 2), round(z, 2)],   # relative to the robot (ahead, left)
                   speed_at_decision=round(sp, 2), vel_at_decision=[round(vx, 2), round(vz, 2)], approach_angle_deg=ang,
                   d_min=round(d, 2), t_min=round(t, 1), severity=level(d),
                   d_min_constvel=round(dc, 2), t_min_constvel=round(tc, 1), severity_constvel=level(dc))
        out["pedestrians"].append(rec)
        if worst is None or d < worst["d_min"]:
            worst = rec
    out["scene_severity"] = worst["severity"] if worst else "none"
    out["critical_pedestrian"] = worst["label"] if worst and worst["severity"] != "none" else None
    out["robotability_factors"] = sc.get("robotability", [])
    out["element_extents"] = [[e.split(":")[0]] + [round(v - (S_DEC if i < 2 else 0), 2) for i, v in enumerate(x)]
                              for e, x in ((e, element_extents(e)) for e in sc["elements"]) if x]
    out["difficulty"] = difficulty(sc, [bg] + sc["walkers"], out["pedestrians"])
    return out


# ---- robotability-style difficulty ----
# Weights: the five highest-weighted features of the Robotability Score (Franchi et al., CHI'25,
# Table 1, all-expert weights) that a single pavement scene can express.
RB_WEIGHTS = {"pedestrian_density": 0.111, "crowd_dynamics": 0.084, "pedestrian_flow": 0.081,
              "sidewalk_width": 0.062, "street_furniture": 0.059,
              "surface_condition": 0.066 + 0.036, "weather": 0.049}   # surface condition + roughness
WEATHER_SCALE = {"sunny": 0.0, "overcast": 0.1, "dusk": 0.6, "fog": 0.8, "rain": 1.0, "snow": 1.0}
SURFACE_SCALE = {"smooth": 0.0, "wet": 0.5, "cobble": 0.5, "cracked": 0.6, "broken": 1.0}


def element_extents(spec):
    """(x0, x1, z0, z1) footprint of a scene element in the robot frame, or None."""
    kind, _, rest = spec.partition(":")
    kv = dict(p.split("=", 1) for p in rest.split(",") if "=" in p)
    f = lambda k, d: float(kv.get(k, d))   # noqa: E731
    if kind == "busstop":
        x = f("x", 16)
        return (x - 2.0, x + 2.0, KERB + 0.4, KERB + 0.4 + f("depth", 1.3))
    if kind == "kiosk":
        x, z = f("x", 14), f("z", 2.4)
        return (x - 0.9, x + 0.9, z - 0.7, z + 0.7)
    if kind == "barrier":
        x, z, w = f("x", 14), f("z", -1.2), f("width", 1.2)
        return (x - 0.7, x + f("len", 4), z - w / 2, z + w / 2)
    if kind == "cafe":
        x = f("x", 14)
        return (x, x + f("len", 5), FACADE - f("depth", 1.8), FACADE)
    return None


def difficulty(sc, walkers, recs):
    """Scene features at the decision point, each scaled to 0..1 (1 = hard), and their weighted
    mean with the Robotability weights: a 'low-robotability index' for this one scene."""
    s = S_DEC
    near = []
    for w in walkers:
        if not w.visible(s):
            continue
        x, z = w.pos(s)
        if 0.0 < x - s < 12.0:
            near.append((w, x, z))
    # flow: who moves which way relative to the robot
    dirs = set()
    speeds = []
    for w, x, z in near:
        vx, vz = w.vel(s)
        sp = math.hypot(vx, vz)
        speeds.append(sp)
        if sp < 0.08:
            dirs.add("static")
        elif abs(vz) > abs(vx):
            dirs.add("crossing")
        else:
            dirs.add("toward" if vx < 0 else "away")
    moving = [v for v in speeds if v >= 0.08]
    speed_spread = (max(moving) - min(moving)) if len(moving) > 1 else 0.0
    exts = [e for e in (element_extents(x) for x in sc["elements"]) if e]
    # narrowest free width of the pavement over the next 1-9 m, with people as 0.7 m wide bodies
    free_min = FACADE - KERB
    for i in range(33):
        x = s + 1.0 + 0.25 * i
        occ = [(z0, z1) for x0, x1, z0, z1 in exts if x0 <= x <= x1]
        occ += [(z - 0.35, z + 0.35) for w, px, z in near if abs(px - x) < 0.35]
        occ.sort()
        best, cur = 0.0, KERB
        for z0, z1 in occ:
            best = max(best, z0 - cur)
            cur = max(cur, z1)
        best = max(best, FACADE - cur)
        free_min = min(free_min, best)
    weather, surface = sc.get("weather", "overcast"), sc.get("surface", "smooth")
    raw = {"pedestrian_density": len(near), "crowd_dynamics": round(speed_spread, 2),
           "pedestrian_flow": sorted(dirs), "sidewalk_width": round(free_min, 2), "street_furniture": len(exts),
           "surface_condition": surface, "weather": weather}
    scaled = {"pedestrian_density": min(len(near) / 6.0, 1.0),
              "crowd_dynamics": min(speed_spread / 1.5, 1.0) * 0.5 + min(len(dirs) / 4.0, 1.0) * 0.5,
              "pedestrian_flow": 1.0 if ("toward" in dirs and ("away" in dirs or "crossing" in dirs)) else
                                 0.5 if dirs - {"static"} else 0.0,
              "sidewalk_width": max(0.0, min(1.0, (4.0 - free_min) / 3.2)),
              "street_furniture": min(len(exts) / 3.0, 1.0),
              "surface_condition": SURFACE_SCALE.get(surface, 0.0) + (0.3 if weather == "snow" else 0.0),
              "weather": WEATHER_SCALE.get(weather, 0.1)}
    scaled["surface_condition"] = min(scaled["surface_condition"], 1.0)
    index = sum(RB_WEIGHTS[k] * scaled[k] for k in RB_WEIGHTS) / sum(RB_WEIGHTS.values())
    n_conf = sum(1 for r in recs if r["severity"] != "none")
    return {"raw": raw, "scaled": {k: round(v, 2) for k, v in scaled.items()}, "low_robotability_index": round(index, 3),
            "n_conflicting": n_conf}


def clear_zones(sc, margin=0.7):
    """Keep-clear zones for the environment's street furniture (busstreet): every stretch where a
    scripted walker comes within 1.4 m of the kerb or of the shopfronts during the clip, so a lamp,
    tree, bin or bench is never placed where someone steps on or off the kerb or leaves a door."""
    zones = []
    for w in sc["walkers"]:
        for side, near in (("kerb", lambda z: z < KERB + 1.4), ("shops", lambda z: z > FACADE - 1.4)):
            xs, zs = [], []
            for i in range(240):
                s = S_CAPTURE - 2.0 + (S_STOP + 6.0 - S_CAPTURE) * i / 239
                if not w.visible(s):
                    continue
                x, z = w.pos(s)
                if near(z):
                    xs.append(x); zs.append(z)
            if xs:
                zones.append("clear:x0={:.2f},x1={:.2f},z0={:.2f},z1={:.2f}".format(
                    min(xs) - margin, max(xs) + margin, min(zs) - margin, max(zs) + margin))
    bg = sc["bg"]
    if bg < KERB + 1.4 or bg > FACADE - 1.4:   # the background walker's lane runs the whole street
        zones.append("clear:x0=-20,x1=80,z0={:.2f},z1={:.2f}".format(bg - 0.6, bg + 0.6))
    return zones


def args(name):
    sc = scenes()[name]
    env = sc.get("env", "busstreet")
    a = ["--environment", env, "--scripted-robot", str(V_ROBOT), "--robot-stop-clock", str(S_STOP)]
    if env == "busstreet":
        a += ["--weather", sc.get("weather", "overcast"), "--surface", sc.get("surface", "smooth")]
    if sc.get("primary"):
        a += ["--appearance", sc["primary"]]
    for e in sc["elements"]:
        a += ["--element", e]
    if env == "busstreet":
        for c in clear_zones(sc):
            a += ["--element", c]
    for w in sc["walkers"]:
        a += ["--extra-ped", w.spec()]
    a += ["--pass-offset", str(sc["bg"])]
    return a


if __name__ == "__main__":
    cmd = sys.argv[1] if len(sys.argv) > 1 else "list"
    if cmd == "list":
        want = sys.argv[2] if len(sys.argv) > 2 else "all"
        S_ = scenes()
        tag = lambda n: "factorial" if "set:factorial" in S_[n]["factors"] else "conditions" if "set:conditions" in S_[n]["factors"] else ("hard" if "set:hard" in S_[n]["factors"] else ("hospital" if "set:hospital" in S_[n]["factors"] else "v6"))
        names = [n for n in S_ if want == "all" or tag(n) == want]
        print(" ".join(names))
    elif cmd == "args":
        print(" ".join("'" + x + "'" if any(c in x for c in "|;") else x for x in args(sys.argv[2])))
    elif cmd == "labels":
        print(json.dumps(labels(sys.argv[2]), indent=1))
    elif cmd == "table":
        for n in scenes():
            L = labels(n)
            peds = "; ".join("{}:{} d={} t={} ({})".format(p["label"], p["geometry"], p["d_min"], p["t_min"], p["severity"])
                             for p in L["pedestrians"])
            dd = L["difficulty"]
            print("{:26s} {:9s} LRI={:.2f} n={} w={} {}".format(n, L["scene_severity"], dd["low_robotability_index"],
                  dd["raw"]["pedestrian_density"], dd["raw"]["sidewalk_width"], peds))
