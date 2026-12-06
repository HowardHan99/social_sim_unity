#!/bin/bash
# Actor Reasoning unit test (research plan doc): every pedestrian type meets the robot alone, head-on,
# with behaviour, trajectory, speed and scene held fixed -- only the appearance changes. Spatial
# conditions: an open plaza, a 2.0 m corridor and a residential sidewalk. Runs on the Windows workstation via
# run_trial_wsl.sh. Re-runnable: trials already marked ok in summary.csv are skipped, a failed one is
# retried once.
#
#   bash tools/wsl/run_unit_test.sh [out_dir] [conditions] [reps] [types]
#   e.g. bash tools/wsl/run_unit_test.sh /mnt/d/SEAN_trial_outputs/unit_test_actor "open narrow" "1 2 3"
#
# The robot is scripted (--scripted-robot): a fixed straight line at a constant speed, no ROS
# planner, so its motion is identical for every type and the material tests social reasoning rather
# than navigation. The pedestrian walks a fixed parallel line PASS_OFFSET to the robot's left. It is
# released at 16 m and capture runs from 12 m for DURATION s, i.e. only the encounter itself.
HERE="$(cd "$(dirname "${BASH_SOURCE[0]}")" && pwd)"
OUT="${1:-/mnt/d/SEAN_trial_outputs/unit_test_actor_v2}"
CONDITIONS="${2:-open narrow}"
REPS="${3:-1 2 3}"
DURATION="${DURATION:-11}"
ROBOT_SPEED="${ROBOT_SPEED:-0.6}"
PASS_OFFSET="${PASS_OFFSET:-0.8}"
# Fixed along-line pedestrian speed, the realised walking speed of the 2026-11-03 pilot. The agent's
# own locomotion still animates it (speed_for keeps its gait at about this speed), but the
# trajectory no longer depends on it -- a wheelchair between corridor walls would otherwise slow down.
PED_SPEED="${PED_SPEED:-0.82}"
# Paper type -> AutoTrial appearance. child is the MPFB (MakeHuman) girl (mpfb_child_boy also exists), ~1.0 m with a child's proportions:
# the Rocketbox children (male_child) read as adults from the robot camera, even scaled down. older_adult is
# an MPFB white-haired man with no walking aid; walker_user is the older_adult appearance (rollator).
# stroller, parent_child and distracted add a prop or a companion (type_args below).
ALL_TYPES="general_adult:male_adult_01 child:mpfb_child_girl older_adult:mpfb_older_man walker_user:older_adult dog_walker:dog_walker cyclist:cyclist wheelchair_user:wheelchair_user cane_user:white_cane_user stroller:female_adult_01 parent_child:mpfb_child_girl distracted:male_adult_01"
TYPES="${4:-$ALL_TYPES}"

# One realised walking speed (~0.82 m/s) for every type. 0.8 is the walk-speed multiplier that gives
# it for every appearance except white_cane_user, which realises ~1/6 of its commanded speed (a known
# defect, docs/SPECIAL_PEDESTRIAN_SETUP.md); measured 0.137 vs 0.82 m/s in the 2026-11-03 pilot; 4.8 overshot to ~0.88, so 4.5.
speed_for() { case "$1" in white_cane_user) echo 4.5 ;; *) echo 0.8 ;; esac; }
# Types that are an appearance plus a prop or a companion (label -> extra run_trial.py args).
type_args() {
  case "$1" in
    distracted) echo "--phone texting" ;;
    parent_child) echo "--companion male_adult_01 --companion-offset 0.45" ;;
    stroller) echo "--stroller" ;;
  esac
}
condition_args() { case "$1" in open) echo "" ;; narrow) echo "--corridor-width 2.0 --corridor-length 20" ;; sidewalk) echo "--environment sidewalk" ;; esac; }

mkdir -p "$OUT"
SUMMARY="$OUT/summary.csv"
[ -f "$SUMMARY" ] || echo "trial,type,appearance,condition,rep,status,attempts,min_dist,dist0,robot_speed_at_trigger,gates" > "$SUMMARY"
# No ROS in this mode; make sure a leftover planner can't send cmd_vel to the robot.
pkill -f roslaunch; pkill -f rosmaster; pkill -f move_base; pkill -f server_endpoint
for condition in $CONDITIONS; do
  for rep in $REPS; do
    for pair in $TYPES; do
      type="${pair%%:*}"; appearance="${pair#*:}"
      name="${type}_${condition}_r${rep}"
      dir="$OUT/$name"
      if [ -f "$dir/pov_full.mp4" ] && grep -q "^$name,.*,ok," "$SUMMARY"; then
        echo "[unit_test] skip $name (done)"; continue
      fi
      status=fail; attempts=0
      for attempt in 1 2; do
        attempts=$attempt
        rm -rf "$dir"
        echo "[unit_test] $name attempt $attempt"
        bash "$HERE/run_trial_wsl.sh" --appearance "$appearance" --scenario headon --personality indifferent \
          --seed "$rep" --ped-speed "$(speed_for "$appearance")" --duration "$DURATION" $(condition_args "$condition") \
          --scripted-robot "$ROBOT_SPEED" --ped-distance 16 --capture-distance 12 --pass-offset "$PASS_OFFSET" \
          --scripted-ped-speed "$PED_SPEED" $(type_args "$type") --out "$dir" > "$OUT/$name.log" 2>&1
        rc=$?
        if [ $rc = 0 ] && [ -f "$dir/pov_full.mp4" ]; then status=ok; break; fi
        # The VLM material ends before the closest approach, so a content-gate failure on
        # post-encounter frames (the robot facing a corridor wall) doesn't spoil it. Usable = the
        # encounter itself is valid: approach geometry, trigger speed and file manifest pass.
        if [ -f "$dir/vlm_eval/states.csv" ] && grep -q "approach geometry gate: PASS" "$OUT/$name.log" \
           && grep -q "trigger-speed gate: PASS" "$OUT/$name.log" && grep -q "file manifest gate: PASS" "$OUT/$name.log"; then
          status=ok; break
        fi
      done
      min_dist=$(grep -o 'min_dist reached: [0-9.]*' "$OUT/$name.log" | awk '{print $3}' | head -1)
      dist0=$(grep -o 'dist0=[0-9.]*' "$OUT/$name.log" | head -1 | cut -d= -f2)
      trig=$(grep -o 'robotSpeedAtTrigger=[0-9.]*' "$OUT/$name.log" | head -1 | cut -d= -f2)
      gates=$(grep -o '[a-z -]* gate: \(PASS\|FAIL\)' "$OUT/$name.log" | sed 's/ gate: /=/' | tr -d ' ' | sort -u | tr '\n' ';')
      sed -i "/^$name,/d" "$SUMMARY"
      echo "$name,$type,$appearance,$condition,$rep,$status,$attempts,$min_dist,$dist0,$trig,$gates" >> "$SUMMARY"
      echo "[unit_test] $name -> $status (min_dist=$min_dist dist0=$dist0)"
    done
  done
done
echo "[unit_test] done: $(grep -c ',ok,' "$SUMMARY") ok, $(grep -c ',fail,' "$SUMMARY") failed -> $SUMMARY"
