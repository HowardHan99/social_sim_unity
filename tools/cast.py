"""Identity-first casting: Rocketbox avatars are the main population, MetaHumans fill the gaps.

Every avatar has an identity in tools/identity_catalog.json (gender, age group, perceived ancestry, build,
outfit, street-usable, face visible). A scene asks for a ROLE plus optional identity wishes, e.g.
    c = Cast(seed)
    c("nurse")                          # the Rocketbox nurse
    c("nurse", g="f")                   # a second nurse in the same scene -> a MetaHuman in a nurse uniform
    c("pedestrian", age="older", g="f") # Rocketbox has no older women -> a MetaHuman older woman
Rocketbox candidates for the role that match every given identity field come first (unused in the
scene); only when none is left does a MetaHuman with that identity stand in, wearing the role's
Rocketbox clothes re-fitted to its own body (Unity Editor/MetaHumanBodyRetarget.cs ->
Resources/Prefabs/Rocketbox/Mhb_<Mh>_<Body>.prefab; the needed pairs are collected in NEEDED).

    python3 tools/cast.py coverage   # identity cells: Rocketbox street adults vs MetaHuman fill
    python3 tools/cast.py jobs       # MHB_JOBS string for every MetaHuman the scenes need
"""
import json
import os
import sys
import zlib

CATALOG = json.load(open(os.path.join(os.path.dirname(os.path.abspath(__file__)), "identity_catalog.json")))
RB = CATALOG["rocketbox"]
MH = CATALOG["metahuman"]

STREET_OUTFITS = {"casual", "business", "smart_casual", "party", "sportswear", "hijab_dress", "abaya", "burqa",
                  "thobe", "thobe_keffiyeh", "workwear", "suit"}
# role -> Rocketbox outfits that play it
ROLE_OUTFITS = {
    "nurse": {"nurse"}, "doctor": {"doctor"}, "paramedic": {"paramedic"}, "surgeon": {"surgeon"},
    "radiographer": {"radiographer"}, "security": {"security"}, "police": {"police"},
    "pedestrian": STREET_OUTFITS, "visitor": STREET_OUTFITS, "patient": STREET_OUTFITS, "older": STREET_OUTFITS,
}
ROLE_DEFAULTS = {"patient": {"age": "older"}, "older": {"age": "older"}}
# clothes a MetaHuman wears for a role (Rocketbox uniforms; street clothes from Rocketbox casual bodies)
UNIFORM = {
    "nurse": {"f": ["Medical_Female_01"], "m": ["Medical_Male_04"]},
    "doctor": {"f": ["Medical_Female_02"], "m": ["Medical_Male_01", "Medical_Male_03"]},
    "paramedic": {"f": ["Medical_Female_03"], "m": ["Medical_Male_02"]},
    "surgeon": {"f": ["Medical_Male_04"], "m": ["Medical_Male_04"]},
    "radiographer": {"f": ["Medical_Male_05"], "m": ["Medical_Male_05"]},
    "security": {"f": ["Security_Female_01"], "m": ["Security_Male_01"]},
    "police": {"f": ["Police_Male_03"], "m": ["Police_Male_03", "Police_Male_06"]},
}
STREET_BODIES = {
    "f": ["Female_Adult_05", "Female_Adult_09", "Business_Female_02", "Female_Adult_14", "Female_Adult_02", "Peds24_Female_Euro_Owv_V1"],
    "m": ["Male_Adult_06", "Business_Male_06", "Male_Adult_08", "Male_Adult_13", "Business_Male_03", "Peds24_Male_Euro_W_Owv"],
}
IDENT = ("g", "age", "anc", "build")
NEEDED = set()   # (mh, body) pairs the scenes asked for


def snake(name):
    return name.lower()


class Cast:
    """Per-scene casting: nobody appears twice in one scene."""

    def __init__(self, seed=0):
        self.used = set()
        self.seed = seed

    def __call__(self, role, **want):
        want = {**ROLE_DEFAULTS.get(role, {}), **want}
        outfits = ROLE_OUTFITS[role]
        cands = [n for n, r in sorted(RB.items())
                 if r["outfit"] in outfits and r.get("street", True)
                 and (r["age"] != "child" or want.get("age") == "child")
                 and (r.get("face", True) or role in UNIFORM)
                 and all(r.get(k) == v for k, v in want.items() if k in IDENT) and snake(n) not in self.used]
        if cands:
            # deterministic but scene-dependent choice among equals
            pick = cands[zlib.crc32(("{}|{}".format(role, self.seed)).encode()) % len(cands)] if role in ("pedestrian", "visitor") else cands[0]
            self.used.add(snake(pick))
            return snake(pick)
        return self.mh(role, **want)

    def mh(self, role, **want):
        g = want.get("g") or ("f" if (len(self.used) + self.seed) % 2 == 0 else "m")
        want = {**want, "g": g}
        used_faces = {u.split("_")[1] for u in self.used if u.startswith("mhb_")}

        def score(item):
            name, r = item
            return sum(1 for k in ("age", "anc", "build") if k in want and r.get(k) == want[k])
        faces = [(n, r) for n, r in sorted(MH.items()) if r["g"] == g and n.lower() not in used_faces]
        if not faces:
            raise RuntimeError("cast: no MetaHuman left for {} {}".format(role, want))
        best = max(score(f) for f in faces)
        faces = [f for f in faces if score(f) == best]
        face = faces[(self.seed + len(self.used)) % len(faces)][0]
        bodies = UNIFORM[role][g] if role in UNIFORM else STREET_BODIES[g]
        body = bodies[(self.seed + len(self.used)) % len(bodies)]
        app = "mhb_" + (face + "_" + body.replace("Peds24_", "")).lower()
        self.used.add(app)
        NEEDED.add((face, body))
        return app


def jobs():
    return ",".join("{}:{}".format(f, b) for f, b in sorted(NEEDED))


def coverage():
    ages = ["young", "adult", "middle", "older"]
    ancs = ["white", "black", "east_asian", "south_asian", "middle_eastern", "latino", "pacific", "mixed"]
    street = {n: r for n, r in RB.items() if r.get("street") and r.get("face") and r["age"] != "child"}
    print("Rocketbox street adults with visible faces: {}   MetaHumans: {}".format(len(street), len(MH)))
    for g in ("f", "m"):
        print("\n{:14s}".format("female" if g == "f" else "male") + "".join("{:>14s}".format(a) for a in ages))
        for anc in ancs:
            row = []
            for a in ages:
                rb = sum(1 for r in street.values() if r["g"] == g and r["age"] == a and r["anc"] == anc)
                mh = sum(1 for r in MH.values() if r["g"] == g and r["age"] == a and r["anc"] == anc)
                row.append("{:>14s}".format("{}{}".format(rb if rb else ".", " +{}mh".format(mh) if mh else "")))
            print("{:14s}".format(anc) + "".join(row))
    heavy_rb = sum(1 for r in street.values() if r["build"] == "heavy")
    heavy_mh = sum(1 for r in MH.values() if r["build"] == "heavy")
    print("\nheavy build: rocketbox {}  metahuman {}".format(heavy_rb, heavy_mh))


if __name__ == "__main__":
    cmd = sys.argv[1] if len(sys.argv) > 1 else "coverage"
    if cmd == "coverage":
        coverage()
    elif cmd == "jobs":
        sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
        import cast as _c
        import conflict_scenes
        conflict_scenes.scenes()
        print(_c.jobs())
