import copy
import csv
import json
from pathlib import Path
import tempfile
import unittest

from controlled_stimulus import audit_pair, export_window, load_history, sha256
from run_controlled_trial import prepare_config


def pose(x=0):
    return {"position": {"x": x, "y": 0, "z": 0},
            "rotation": {"x": 0, "y": 0, "z": 0, "w": 1},
            "scale": {"x": 1, "y": 1, "z": 1}}


def history():
    return {"schemaVersion": 1, "decisionTimeSeconds": 1, "historySeconds": 0.5,
            "sourceHistorySha256": "", "rootOnlyActorIds": [],
            "frames": [{"time": i / 10, "projection": [1 if j % 5 == 0 else 0 for j in range(16)],
                        "actors": [dict(pose(i / 10), id=actor,
                                        poses=[dict(pose(), path="0", name="body")], optimizedAnimations=[])
                                   for actor in ("robot", "camera", "person_01")]}
                       for i in range(11)]}


class ControlledStimulusTests(unittest.TestCase):
    def setUp(self):
        self.temp = tempfile.TemporaryDirectory()
        self.root = Path(self.temp.name)
        self.reference = self.root / "reference.json"
        self.reference.write_text(json.dumps(history()))
        self.replay = self.root / "replay.json"
        self.data = history()
        self.data["sourceHistorySha256"] = sha256(self.reference)

    def tearDown(self):
        self.temp.cleanup()

    def write_replay(self):
        self.replay.write_text(json.dumps(self.data))
        return audit_pair(self.reference, self.replay)

    def trial(self):
        trial = self.root / "trial"
        (trial / "controlled_raw").mkdir(parents=True)
        (trial / "controlled_history.json").write_text(json.dumps(history()))
        with (trial / "controlled_frames.csv").open("w", newline="") as stream:
            writer = csv.writer(stream)
            writer.writerow(["frame_idx", "time", "image"])
            for i in range(11):
                name = "controlled_raw/frame_{:05d}.jpg".format(i)
                (trial / name).write_bytes(b"fixture-" + str(i).encode())
                writer.writerow([i, i / 10, name])
        return trial

    def test_exact_replay_passes(self):
        self.assertTrue(self.write_replay()["passed"])

    def test_root_drift_fails(self):
        self.data["frames"][5]["actors"][0]["position"]["x"] += 0.1
        self.assertFalse(self.write_replay()["passed"])

    def test_camera_projection_change_fails(self):
        self.data["frames"][5]["projection"][0] += 0.1
        self.assertFalse(self.write_replay()["passed"])

    def test_full_pose_drift_fails(self):
        self.data["frames"][5]["actors"][2]["poses"][0]["position"]["x"] += 0.1
        self.assertFalse(self.write_replay()["passed"])

    def test_declared_root_only_intervention_allows_pose_change(self):
        self.data["rootOnlyActorIds"] = ["person_01"]
        self.data["frames"][5]["actors"][2]["poses"] = []
        self.assertTrue(self.write_replay()["passed"])

    def test_root_only_still_rejects_root_drift(self):
        self.data["rootOnlyActorIds"] = ["person_01"]
        self.data["frames"][5]["actors"][2]["position"]["x"] += 0.1
        self.assertFalse(self.write_replay()["passed"])

    def test_camera_cannot_be_root_only(self):
        self.data["rootOnlyActorIds"] = ["camera"]
        with self.assertRaises(ValueError):
            self.write_replay()

    def test_provenance_mismatch_fails(self):
        self.data["sourceHistorySha256"] = "wrong"
        self.assertFalse(self.write_replay()["passed"])

    def test_census_mismatch_fails(self):
        for frame in self.data["frames"]:
            frame["actors"] = frame["actors"][:2]
        self.assertFalse(self.write_replay()["passed"])

    def test_quaternion_sign_is_equivalent(self):
        self.data["frames"][5]["actors"][0]["rotation"]["w"] = -1
        self.assertTrue(self.write_replay()["passed"])

    def install_optimized_animation(self):
        data = history()
        for frame in data["frames"]:
            frame["actors"][2]["optimizedAnimations"] = [{"path": "0", "controller": "walk", "controllerFingerprint": "fixture-asset-fingerprint",
                "states": [123], "times": [frame["time"]], "weights": [1.0], "transitioning": False,
                "parameters": [{"name": "speed", "type": 1, "floatValue": 1.0, "intValue": 0, "boolValue": False}]}]
        self.reference.write_text(json.dumps(data))
        self.data = copy.deepcopy(data)
        self.data["sourceHistorySha256"] = sha256(self.reference)

    def test_optimized_state_and_parameters_match(self):
        self.install_optimized_animation()
        self.assertTrue(self.write_replay()["passed"])

    def test_optimized_transition_rejected(self):
        self.install_optimized_animation()
        self.data["frames"][5]["actors"][2]["optimizedAnimations"][0]["transitioning"] = True
        self.assertFalse(self.write_replay()["passed"])

    def test_optimized_asset_change_rejected(self):
        self.install_optimized_animation()
        self.data["frames"][5]["actors"][2]["optimizedAnimations"][0]["controllerFingerprint"] = "changed-asset"
        self.assertFalse(self.write_replay()["passed"])

    def test_optimized_parameter_drift_rejected(self):
        self.install_optimized_animation()
        self.data["frames"][5]["actors"][2]["optimizedAnimations"][0]["parameters"][0]["floatValue"] = 0.5
        self.assertFalse(self.write_replay()["passed"])

    def test_nonfinite_optimized_parameter_rejected(self):
        self.install_optimized_animation()
        self.data["frames"][5]["actors"][2]["optimizedAnimations"][0]["parameters"][0]["floatValue"] = float("nan")
        with self.assertRaises(ValueError):
            self.write_replay()

    def test_active_state_drift_rejected(self):
        self.data["frames"][5]["actors"][0]["active"] = False
        self.assertFalse(self.write_replay()["passed"])

    def test_future_timestamp_rejected(self):
        self.data["frames"][-1]["time"] = 1.1
        with self.assertRaises(ValueError):
            self.write_replay()

    def test_nonfinite_timestamp_rejected(self):
        self.data["frames"][2]["time"] = float("nan")
        with self.assertRaises(ValueError):
            self.write_replay()

    def test_export_contains_only_window_and_final_frame(self):
        trial = self.trial()
        output = self.root / "visible"
        export_window(trial, output, sample_hz=4)
        manifest = json.loads((output / "stimulus.json").read_text())
        times = [f["time"] for f in manifest["frames"]]
        self.assertEqual(times, [0.5, 0.7, 1.0])
        self.assertEqual((output / "final.jpg").read_bytes(), b"fixture-10")
        self.assertNotIn("sourceHistorySha256", manifest)
        self.assertFalse((output / "controlled_qa.json").exists())
        self.assertTrue((trial / "controlled_qa.json").exists())

    def test_missing_terminal_coverage_rejected(self):
        trial = self.trial()
        data = history()
        data["decisionTimeSeconds"] = 2
        (trial / "controlled_history.json").write_text(json.dumps(data))
        with self.assertRaises(ValueError):
            export_window(trial, self.root / "visible")

    def test_duplicate_time_rejected(self):
        data = history()
        data["frames"][2]["time"] = 0.1
        self.reference.write_text(json.dumps(data))
        with self.assertRaises(ValueError):
            load_history(self.reference)

    def test_output_never_overwrites_existing_package(self):
        trial = self.trial()
        output = self.root / "visible"
        output.mkdir()
        with self.assertRaises(ValueError):
            export_window(trial, output)

    def test_csv_drift_rejected(self):
        trial = self.trial()
        csv_path = trial / "controlled_frames.csv"
        csv_path.write_text(csv_path.read_text().replace("0,0.0,", "0,0.01,"))
        with self.assertRaises(ValueError):
            export_window(trial, self.root / "visible")

    def test_path_escape_rejected(self):
        trial = self.trial()
        csv_path = trial / "controlled_frames.csv"
        csv_path.write_text(csv_path.read_text().replace("controlled_raw/frame_00000.jpg", "../reference.json"))
        with self.assertRaises(ValueError):
            export_window(trial, self.root / "visible")

    def test_replay_export_requires_pair_qa(self):
        trial = self.trial()
        self.data["frames"][5]["actors"][0]["position"]["x"] += 1
        (trial / "controlled_history.json").write_text(json.dumps(self.data))
        (trial / "config.json").write_text(json.dumps({"controlledObservation": {"sourceHistoryPath": str(self.reference)}}))
        with self.assertRaisesRegex(ValueError, "Pair QA failed"):
            export_window(trial, self.root / "visible")

    def test_config_does_not_mutate_base(self):
        base = {"appearance": "business_male_01", "spawnPose": {"x": 0}, "fps": 15}
        original = copy.deepcopy(base)
        config = prepare_config(base, self.root / "new", reference=self.reference)
        self.assertEqual(base, original)
        self.assertEqual(config["controlledObservation"]["decisionTimeSeconds"], 1)

    def test_config_rejects_different_replay_window(self):
        with self.assertRaises(ValueError):
            prepare_config({"appearance": "a", "spawnPose": {}}, self.root, decision=2, reference=self.reference)

    def test_config_rejects_unlinked_root_only(self):
        with self.assertRaises(ValueError):
            prepare_config({"appearance": "a", "spawnPose": {}}, self.root, root_only=["person_01"])

    def test_config_rejects_nonfinite_window(self):
        with self.assertRaises(ValueError):
            prepare_config({"appearance": "a", "spawnPose": {}}, self.root, decision=float("nan"))


if __name__ == "__main__":
    unittest.main()
