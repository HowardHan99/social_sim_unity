import hashlib
import tempfile
import unittest
from pathlib import Path
from unittest.mock import patch
import rocketbox_assets as assets


class RocketboxAssetsTests(unittest.TestCase):
    def test_rejects_path_escape(self):
        with tempfile.TemporaryDirectory() as directory:
            for path in ["../outside", "/root", "a/../../b", "C:/foo", "a\\..\\b"]:
                with self.subTest(path=path), self.assertRaises(ValueError):
                    assets.safe_path(Path(directory), path)

    def test_pilot_selects_one_motion_family_per_identity(self):
        entries = []
        for sex in ("f", "m"):
            for group in ("static", "xy", "xyz"):
                for name in assets.STATIC + ["walk_neutral_01", "walk_slow_01"]:
                    entries.append({"type": "blob", "sha": "a" * 40, "size": 10,
                                    "path": "Assets/Animations/all_animations_max_motextr_" + group + "/" + sex + "_" + name + ".max.fbx"})
        selected = assets.select_motions({"tree": entries}, "pilot")
        self.assertEqual(len(selected), 24)
        self.assertEqual(sum(x["mode"] == "gait" for x in selected), 4)
        self.assertEqual(len({x["id"] for x in selected}), 24)

    def test_incomplete_pilot_fails(self):
        with self.assertRaises(ValueError):
            assets.select_motions({"tree": []}, "pilot")

    def test_hash_is_git_blob_hash(self):
        self.assertEqual(assets.git_hash(b"hello\n"), "ce013625030ba8dba906f756967f9e9ca394464a")

    def test_download_verifies_before_write_and_is_idempotent(self):
        with tempfile.TemporaryDirectory() as directory:
            root = Path(directory)
            payload = b"FBX fixture"
            entry = {"path": "Assets/Animations/fixture.fbx", "sha": assets.git_hash(payload), "size": len(payload)}
            with patch.object(assets, "request", return_value=b"incorrect"), self.assertRaises(ValueError):
                assets.fetch_one(root, entry)
            self.assertFalse((root / assets.DEST / "Animations/fixture.fbx").exists())
            with patch.object(assets, "request", return_value=payload) as download:
                first = assets.fetch_one(root, entry)
                second = assets.fetch_one(root, entry)
                self.assertEqual(first, second)
                self.assertEqual(download.call_count, 1)
                self.assertEqual(first["sha256"], hashlib.sha256(payload).hexdigest())

    def test_changed_local_asset_is_never_overwritten(self):
        with tempfile.TemporaryDirectory() as directory:
            root = Path(directory)
            target = root / assets.DEST / "Animations/fixture.fbx"
            target.parent.mkdir(parents=True)
            target.write_bytes(b"user edit")
            entry = {"path": "Assets/Animations/fixture.fbx", "sha": "0" * 40, "size": 10}
            with patch.object(assets, "request") as download, self.assertRaises(ValueError):
                assets.fetch_one(root, entry)
            download.assert_not_called()
            self.assertEqual(target.read_bytes(), b"user edit")


if __name__ == "__main__":
    unittest.main()
