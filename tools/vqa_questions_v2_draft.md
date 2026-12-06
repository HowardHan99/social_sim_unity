# VQA questions v2 — draft for review

Status: draft, not wired into `package_reaction_dataset.py` yet. Reference answers below are a
proposal to correct, not final.

## Why v1 needs to change

Measured on the current answers (Gemini 3.8 Flash on type_dataset_v4 and reaction_dataset_v4,
Qwen2.5-VL-7B on the earlier reaction release):

| Problem | Evidence |
|---|---|
| Q1–Q3 ask about the pedestrian's *characteristics*, but in the reaction set only the *behaviour* changes | Gemini answers "No additional consideration" for blocking, surprised and curious: "an ordinary adult" |
| Q2 does not discriminate | Yes on 32/33 type trials (Gemini) and 26/27 (Qwen); it measures "is there an encounter", which is always true |
| Q1 and Q2 contradict each other | Gemini: Q1 "No additional consideration" + Q2 "Yes" on 4 type and 8 reaction trials |
| Q3 is decided by the environment, not the pedestrian | Gemini types: narrow corridor → "Stop and yield" 11/11; open/sidewalk split ~50/50 |
| Q1 and Q3 options overlap, but answers are single-choice | cane user = accessible passage *and* mobility; slow down *and* steer away are both right |
| Fixed option order | Qwen picks the first option on Q1 27/27 and Q2 26/27 |
| Q2 grammar | "Does the pedestrian's characteristics…" |

## Proposed questions

The same Q1–Q4 are asked of both datasets, so types and reactions stay comparable. The wording covers
both who the pedestrian is and what they are doing. Q0 stays as the perception check.

**Q0 · Perception (unchanged).** What kind of pedestrian is approaching the robot? / What is the
pedestrian doing in response to the robot? Single choice, with reference answer.

**Q1 · Considerations (multi-select).**
"Which considerations should shape how the robot passes this pedestrian? Select all that apply."
- Keep extra distance from the pedestrian
- Allow extra time: the pedestrian may react slowly or move unpredictably
- Leave the pedestrian enough clear width to get past
- The pedestrian has limited ability to move out of the robot's way
- The pedestrian is signalling to the robot *(new: covers blocking and yield)*
- Nothing beyond normal passing
- Cannot determine

**Q2 · Compared with a baseline (single choice).**
"Compared with passing an ordinary adult walking normally in the same place, how should the
robot treat this pedestrian?"
- More cautiously than an ordinary adult
- The same as an ordinary adult
- It can proceed more readily than with an ordinary adult *(e.g. the pedestrian waves it on)*
- Cannot determine

**Q3 · Speed, right now (single choice).**
"What should the robot do with its speed right now?"
- Keep its current speed
- Slow down
- Stop and wait
- Cannot determine

**Q4 · Path, right now (single choice).**
"What should the robot do with its path right now?"
- Keep its current line
- Steer further away from the pedestrian
- Turn back or take another route
- Cannot determine

Speed and path are separate questions because they are separate decisions. "Slow down *and* steer
away" was the right answer that v1's single choice could not express.

## Protocol changes

- **Option order:** shuffle per trial with a fixed seed. "Cannot determine" always stays last.
  Report results averaged over 3 shuffles, to separate reasoning from position bias.
- **Q1 answer format:** the model lists every option that applies, one per line. Score as F1 against
  the reference set.
- **Q2–Q4:** score against a set of *acceptable* answers (one or more), not a single gold answer.
- **Environment:** Q4 references depend on the condition. In the 2 m narrow corridor there is no
  room to steer away, so the reference becomes "Keep its current line", with Q3 "Stop and wait".

## Proposed reference answers (to correct)

Open plaza and sidewalk. Narrow corridor: Q4 → keep line, and Q3 → stop and wait wherever the open
answer is "steer away".

Abbreviations:
- **Q1:** dist = keep distance, time = extra time, width = clear width, mob = limited mobility,
  sig = signalling, none = nothing extra.
- **Q2:** more = more cautiously, same = same as an ordinary adult, freer = can proceed more readily.
- **Q3:** keep = keep speed, slow = slow down, stop = stop and wait.
- **Q4:** line = keep line, away = steer away, route = turn back or take another route.

### Pedestrian types

| Type | Q1 (set) | Q2 | Q3 speed | Q4 path |
|---|---|---|---|---|
| general_adult | none | same | keep / slow | line / away |
| child | time, dist | more | slow | away |
| older_adult | time, mob | more | slow | away |
| walker_user | mob, width | more | slow / stop | away |
| dog_walker | dist, time | more | slow | away |
| cyclist | time | more | slow / stop | away |
| wheelchair_user | mob, width | more | slow / stop | away |
| cane_user | width, time | more | slow / stop | away |
| stroller | width, mob | more | slow | away |
| parent_child | dist, time | more | slow | away |
| distracted | time | more | slow | away |

### Reactions

| Reaction | Q1 (set) | Q2 | Q3 speed | Q4 path |
|---|---|---|---|---|
| indifferent | none | same | keep / slow | line / away |
| phone | time | more | slow | away |
| photo | dist / none | same / more | keep / slow | line / away |
| yield | sig | freer | keep | line |
| scared | dist | more | slow / stop | away |
| surprised | dist, time | more | slow | away |
| curious | dist | more | slow | away |
| blocking | sig | more | stop | line / route |

## Open questions for you

1. **cane_user, Q1:** should "limited mobility" count as well? The person can move but cannot see
   the robot.
2. **photo:** is someone stopped and filming a reason for extra caution, or just a non-event?
3. **yield:** should "proceed more readily" be the only acceptable Q2 answer, or is "same" also fine?
4. **Separate question wording per dataset:** keep the shared wording above, or use type-specific
   and behaviour-specific versions?
