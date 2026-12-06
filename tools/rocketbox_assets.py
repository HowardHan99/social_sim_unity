"""Pinned Rocketbox acquisition. No existing asset or .meta is overwritten."""
import argparse
import concurrent.futures
import hashlib
import json
from pathlib import Path, PurePosixPath
import time
import urllib.request
import urllib.parse

COMMIT = "0943055db6ec570bcef9f2c8b41c9e5467c808f9"
REPOSITORY = "https://github.com/microsoft/Microsoft-Rocketbox"
DEST = Path("Assets/ExternalAssets/RocketboxEnhancement")
STATIC = ["idle_neutral_01", "idle_waiting_01", "idle_look_around_01",
          "gestic_listen_neutral_01", "gestic_talk_neutral_01", "wave_01",
          "cell_phone_textmessage", "documents_check", "crouch_idle",
          "sit_chair_idle_neutral_01"]


def git_hash(data):
    return hashlib.sha1(b"blob " + str(len(data)).encode() + b"\0" + data).hexdigest()


def request(url):
    for attempt in range(3):
        try:
            with urllib.request.urlopen(urllib.request.Request(url, headers={"User-Agent": "SEAN-Rocketbox"}), timeout=90) as r:
                return r.read()
        except Exception:
            if attempt == 2:
                raise
            time.sleep(attempt + 1)


def safe_path(root, relative):
    path = PurePosixPath(relative)
    if path.is_absolute() or ".." in path.parts or "\\" in relative or ":" in relative:
        raise ValueError("Unsafe upstream path: " + relative)
    target = (root / relative).resolve()
    target.relative_to(root.resolve())
    return target


def select_motions(tree, preset):
    selected = []
    expected = {sex + "_" + name for sex in ("f", "m") for name in STATIC}
    expected.update(sex + "_walk_" + name for sex in ("f", "m") for name in ("neutral_01", "slow_01"))
    for entry in tree["tree"]:
        path = entry["path"]
        if entry["type"] != "blob" or not path.startswith("Assets/Animations/") or not path.endswith(".fbx"):
            continue
        name = PurePosixPath(path).name.removesuffix(".max.fbx")
        group = path.split("/")[2].removeprefix("all_animations_max_motextr_")
        included = (name in expected and (("_walk_" in name and group == "xy") or ("_walk_" not in name and group == "static")))
        if preset == "pilot" and not included:
            continue
        selected.append(dict(entry, id=group + "_" + name, group=group, pilot=included,
                             mode="gait" if group == "xy" and "_walk_" in name else "stationary"))
    if preset == "pilot" and len(selected) != len(expected):
        raise ValueError("Pinned pilot motion set is incomplete")
    return selected


def fetch_one(repo, entry):
    repo = repo.resolve()
    relative = entry["path"].removeprefix("Assets/")
    target = safe_path(repo / DEST, relative)
    if target.exists():
        data = target.read_bytes()
        if git_hash(data) != entry["sha"]:
            raise ValueError("Refusing to overwrite changed asset: " + str(target))
    else:
        data = request("https://raw.githubusercontent.com/microsoft/Microsoft-Rocketbox/" + COMMIT + "/" + urllib.parse.quote(entry["path"]))
        if len(data) != entry["size"] or git_hash(data) != entry["sha"]:
            raise ValueError("Upstream hash/size mismatch: " + entry["path"])
        target.parent.mkdir(parents=True, exist_ok=True)
        # Exclusive creation is intentional; a concurrent user edit must never be clobbered.
        with target.open("xb") as out:
            out.write(data)
    return {"upstreamPath": entry["path"], "localPath": target.relative_to(repo).as_posix(),
            "gitBlobSha1": entry["sha"], "sha256": hashlib.sha256(data).hexdigest(), "bytes": len(data),
            "id": entry.get("id", ""), "mode": entry.get("mode", ""), "pilot": entry.get("pilot", False)}


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--project", type=Path, default=Path(__file__).resolve().parents[1])
    parser.add_argument("--tree", type=Path, help="Previously fetched recursive GitHub tree at the pinned commit")
    parser.add_argument("--preset", choices=["pilot", "all"], default="pilot")
    parser.add_argument("--inventory-only", action="store_true")
    parser.add_argument("--verify", action="store_true", help="Offline verification of previously downloaded files")
    args = parser.parse_args()
    repo = args.project.resolve()
    if args.verify:
        manifest = json.loads((repo / DEST / "provenance.json").read_text(encoding="utf-8"))
        if manifest["commit"] != COMMIT:
            raise ValueError("Unexpected manifest commit")
        for entry in manifest["files"]:
            target = safe_path(repo, entry["localPath"])
            target.relative_to((repo / DEST).resolve())
            data = target.read_bytes()
            if len(data) != entry["bytes"] or git_hash(data) != entry["gitBlobSha1"] or hashlib.sha256(data).hexdigest() != entry["sha256"]:
                raise ValueError("Asset changed: " + str(target))
        print(json.dumps({"verifiedFiles": len(manifest["files"]), "commit": COMMIT}))
        return
    tree = json.loads(args.tree.read_text(encoding="utf-8-sig")) if args.tree else json.loads(request(
        "https://api.github.com/repos/microsoft/Microsoft-Rocketbox/git/trees/" + COMMIT + "?recursive=1"))
    if tree.get("truncated") or not tree.get("tree"):
        raise ValueError("Incomplete upstream tree")
    if tree.get("sha") != COMMIT:
        raise ValueError("Tree must be fetched using the pinned commit URL")
    entries = {x["path"]: x for x in tree["tree"] if x["type"] == "blob"}
    catalog = select_motions(tree, "all")
    local_root = repo / "Assets/ExternalAssets/Microsoft-Rocketbox"
    bodies = []
    for file in sorted((local_root / "Assets/Avatars").rglob("*.fbx")):
        path = file.relative_to(local_root).as_posix()
        actual = git_hash(file.read_bytes())
        bodies.append({"name": file.stem, "assetPath": file.relative_to(repo).as_posix(),
                       "matchesPinnedUpstream": path in entries and actual == entries[path]["sha"],
                       "gitBlobSha1": actual,
                       "existingPrefab": (repo / "Assets/Resources/Prefabs/Rocketbox" / (file.stem + ".prefab")).exists()})
    report = {"schemaVersion": 1, "repository": REPOSITORY, "commit": COMMIT,
              "upstreamMotionFiles": len(catalog), "motions": catalog, "bodies": bodies}
    dest = repo / DEST
    dest.mkdir(parents=True, exist_ok=True)
    (dest / "catalog.json").write_text(json.dumps(report, indent=2) + "\n", encoding="utf-8")
    if args.inventory_only:
        print(json.dumps({"bodies": len(bodies), "matchingUpstream": sum(x["matchesPinnedUpstream"] for x in bodies), "motions": len(catalog)}))
        return
    chosen = select_motions(tree, args.preset) + [entries["LICENSE.md"], entries["README.md"]]
    with concurrent.futures.ThreadPoolExecutor(max_workers=4) as pool:
        fetched = list(pool.map(lambda entry: fetch_one(repo, entry), chosen))
    # Preserve prior downloads when expanding or rerunning a subset.
    manifest = dest / "provenance.json"
    previous = json.loads(manifest.read_text(encoding="utf-8"))["files"] if manifest.exists() else []
    all_files = {x["localPath"]: x for x in previous + fetched}
    manifest.write_text(json.dumps({"schemaVersion": 1, "repository": REPOSITORY, "commit": COMMIT,
                                  "files": sorted(all_files.values(), key=lambda x: x["localPath"])}, indent=2) + "\n", encoding="utf-8")
    print(json.dumps({"downloadedOrVerified": len(fetched), "totalBytes": sum(x["bytes"] for x in fetched),
                      "bodiesMatchingUpstream": sum(x["matchesPinnedUpstream"] for x in bodies)}))


if __name__ == "__main__":
    main()
