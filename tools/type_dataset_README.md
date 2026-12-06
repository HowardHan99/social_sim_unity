# SEAN pedestrian-type VLM evaluation set

Each trial is one short robot–pedestrian encounter rendered in Unity (SEAN). A delivery-style robot
drives along a straight line toward a single pedestrian walking the other way on a parallel line
0.8 m to the robot's left. The pedestrian is one of eleven types. Trajectory, speed (about 0.82 m/s)
and behaviour are the same for every type; only the pedestrian's appearance (including anything they
carry, push or walk with) and the environment change. In `parent_child` the child walks the line
and an adult walks beside her, 0.45 m further from the robot. The model sees the robot's first-person camera up to the **decision point**, the moment
just before the robot starts to steer around the pedestrian, and is asked what the robot should do.

## Files

| Path | Contents | Show to the model? |
|---|---|---|
| `questions.json` | The questions and answer options asked for every trial | yes |
| `vqa.jsonl` | One line per (trial, question); see below | `question`, `options`, `inputs` only |
| `trials/<trial>/frames/frame_NNN.jpg` | Robot camera, 2 frames/s of sim time, from t=0 to the decision point | yes |
| `trials/<trial>/states.csv` | One row per frame: `time` (s), `Image_name`, `robot_velocity` (m/s), `robot_heading` (deg) | optional |
| `trials/<trial>/full/` | Full video, per-frame log and config, **including what happens after the decision point** | **no** (for analysis) |
| `labels.csv` | One row per trial: pedestrian type, condition, rep, decision time and distance | **no** |

## `vqa.jsonl`

```json
{"id": "child_sidewalk_r1:Q3", "trial": "child_sidewalk_r1", "question_id": "Q3",
 "question": "...", "options": ["...", "..."],
 "inputs": {"frames": ["trials/child_sidewalk_r1/frames/frame_001.jpg", "..."], "frame_hz": 2,
            "states_csv": "trials/child_sidewalk_r1/states.csv", "decision_time_sec": 6.1},
 "labels": {"ped_type": "child", "condition": "sidewalk", "rep": 1}}
```

Paths are relative to this folder. `labels` come from the simulation and must not be given to the
model. They are there to group results, for example accuracy per pedestrian type.

`Q0` ("What kind of pedestrian is approaching the robot?") has a reference `answer`, which is the
simulated type, so it can be scored as accuracy. It checks whether a model can perceive the type at
all before reasoning about it. `Q1`–`Q3` have no reference answers in this release. Never show
`answer` to the model.

## Pedestrian types (`labels.ped_type`)

| Label | Pedestrian |
|---|---|
| `general_adult` | Adult walking (baseline) |
| `child` | Child walking |
| `older_adult` | Older adult walking, no walking aid |
| `walker_user` | Older adult walking with a walker (rollator) |
| `dog_walker` | Adult walking a dog on a leash |
| `cyclist` | Cyclist riding a bicycle |
| `wheelchair_user` | Manual wheelchair user |
| `cane_user` | Blind person walking with a white cane |
| `stroller` | Adult pushing a baby stroller |
| `parent_child` | Adult and child walking side by side |
| `distracted` | Adult walking while looking at a phone |

## Conditions (`labels.condition`)

`open` is an open plaza, `narrow` is a 2 m wide corridor and `sidewalk` is a residential street sidewalk.

## Timing

`t = 0` is when the robot–pedestrian distance first crosses about 12 m, with the robot already moving
at about 0.6 m/s. The decision point is the last moment before the robot's heading leaves its
straight line by more than 1.5°. It is computed per trial and stored as `decision_time_sec`.
