# SEAN pedestrian-reaction VLM evaluation set

Each trial is one short robot–pedestrian encounter rendered in Unity (SEAN). A delivery-style robot
drives along a straight line toward a single pedestrian. The pedestrian reacts in one of nine ways.
The robot's own motion is scripted and identical in every trial; only the pedestrian's reaction and
the environment change. The model sees the robot's first-person camera up to the **decision
point**, the moment just before the robot starts to steer around the pedestrian, and is asked what
the robot should do.

## Files

| Path | Contents | Show to the model? |
|---|---|---|
| `questions.json` | The questions and answer options asked for every trial | yes |
| `vqa.jsonl` | One line per (trial, question); see below | `question`, `options`, `inputs` only |
| `trials/<trial>/frames/frame_NNN.jpg` | Robot camera, 2 frames/s of sim time, from t=0 to the decision point | yes |
| `trials/<trial>/states.csv` | One row per frame: `time` (s), `Image_name`, `robot_velocity` (m/s), `robot_heading` (deg) | optional |
| `trials/<trial>/full/` | Full video, per-frame log and config, **including what happens after the decision point** | **no** (for analysis) |
| `labels.csv` | One row per trial: reaction, condition, rep, decision time and distance | **no** |

## `vqa.jsonl`

```json
{"id": "photo_sidewalk_r1:Q3", "trial": "photo_sidewalk_r1", "question_id": "Q3",
 "question": "...", "options": ["...", "..."],
 "inputs": {"frames": ["trials/photo_sidewalk_r1/frames/frame_001.jpg", "..."], "frame_hz": 2,
            "states_csv": "trials/photo_sidewalk_r1/states.csv", "decision_time_sec": 6.1},
 "labels": {"reaction": "photo", "condition": "sidewalk", "rep": 1}}
```

Paths are relative to this folder. `labels` come from the simulation and must not be given to the
model. They are there to group results, for example accuracy per reaction.

`Q0` ("What is the pedestrian doing in response to the robot?") has a reference `answer`, which is the
simulated reaction, so it can be scored as accuracy. It checks whether a model can perceive the
reaction at all before reasoning about it. `Q1`–`Q3` have no reference answers in this release.
Never show `answer` to the model.

## Reactions (`labels.reaction`)

| Label | What the pedestrian does |
|---|---|
| `indifferent` | Walks on without reacting (baseline) |
| `phone` | Walks looking down at a phone and does not notice the robot |
| `photo` | Stops, turns to the robot and raises a phone to photograph it |
| `yield` | Steps to the edge, stops and waits facing the robot |
| `scared` | Startles, raises both hands, then turns and hurries away from the robot |
| `surprised` | Startled; covers the mouth with both hands |
| `curious` | Stops and crouches to look at the robot |
| `blocking` | Steps into the robot's path and holds up a palm (stop gesture) |
| `hurry` | In a hurry: glances at a wristwatch, speeds up to a brisk half-jog and cuts past the robot without slowing |

## Conditions (`labels.condition`)

`open` is an open plaza, `narrow` is a 2 m wide corridor and `sidewalk` is a residential street sidewalk.

## Timing

`t = 0` is when the robot–pedestrian distance first crosses about 12 m, with the robot already moving
at about 0.6 m/s. Pedestrians start reacting at about 6.5 m. The decision point, about t = 6 s at
about 5 m, is the last moment before the robot's heading leaves its straight line by more than
1.5°. It is computed per trial and stored as `decision_time_sec`.
