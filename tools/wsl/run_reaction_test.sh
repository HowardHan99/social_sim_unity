#!/bin/bash
# Behavioural-reaction unit test: one general adult meets the scripted robot head-on with each
# reaction personality (indifferent is the no-reaction baseline). Same robot, scene, distances and
# seeded avoidance as run_unit_test.sh, but the pedestrian is left free (--ped-free): its sidestep,
# stop or approach toward the robot is the behaviour under test. It is still held to its line
# until 7 m (curious 9 m), so every personality has the same approach; --scripted-ped-speed only
# sets the assertive guardian's walking speed to match the others. --reaction-clips plays the
# Kimodo reaction clips; "yield" steps to the edge and waits (GentleYield), "scared" startles with
# a warding-off gesture and flees, "blocking" the assertive personality stepping into the robot's path,
# "phone" a texting pedestrian who never notices, "photo" one who stops to photograph the robot.
#
# Timing is laid out for a decision point before the pass: every reaction is under way by ~6.5 m
# (--scared-radius, --reaction-distance), while the robot keeps its straight line until the
# pedestrian is 3.5-4.5 m ahead (--robot-avoid-onset). --robot-nominal-avoidance keeps the robot's
# path the same for every reaction (it avoids a stand-in on the pedestrian's line), so the robot is
# in the same state at the decision point whatever the pedestrian did. Re-runnable like
# run_unit_test.sh.
#
#   bash tools/wsl/run_reaction_test.sh [out_dir] [conditions] [reps] [personalities]
HERE="$(cd "$(dirname "${BASH_SOURCE[0]}")" && pwd)"
OUT="${1:-/mnt/d/SEAN_trial_outputs/unit_test_reaction_v2}"
CONDITIONS="${2:-open narrow}"
REPS="${3:-1 2 3}"
PERSONALITIES="${4:-indifferent phone photo yield scared surprised curious blocking}"
APPEARANCE="${APPEARANCE:-male_adult_01}"
DURATION="${DURATION:-11}"
ROBOT_SPEED="${ROBOT_SPEED:-0.6}"
PASS_OFFSET="${PASS_OFFSET:-0.8}"
reaction_args() {
  case "$1" in
    # Yield is GentleYield: step to the edge, stop and wait facing the robot. (The earlier separate
    # "yield" that kept walking aside read as not reacting -- only ~0.4 m of room on the sidewalk --
    # so the two give-ways were merged into this one.)
    yield) echo "--personality indifferent --reaction-clips --gentle-yield" ;;
    blocking) echo "--personality assertive --reaction-clips --ped-free-release 9" ;;
    phone) echo "--personality indifferent --reaction-clips --phone texting --ped-free-release 7" ;;
    photo) echo "--personality indifferent --reaction-clips --phone photo --ped-free-release 7" ;;
    # S68 plans its sidestep at ~7.5 m; the default 6 m line hold would push it to ~3.5 m.
    curious) echo "--personality curious --reaction-clips --ped-free-release 9" ;;
    *) echo "--personality $1 --reaction-clips --ped-free-release 7" ;;
  esac
}
# Curious is the S68 approach-and-crouch redesign, env-gated off by default (dataset_planD).
# Its 1.2 m side clearance takes ~4 s to walk (the step barely moves the body sideways) and the
# crouch lands out of frame; 0.6 m keeps it at the 0.8 m pass offset and stops it at ~7.5 m.
# STOP_DIST 8.5 stops it early; CROUCH_DONE_DIST 7.0 has the kneel finished by ~t=5 s, before the
# VQA decision point (~6.3 m for a stopped pedestrian) -- the default 4.25 m crouched after it.
export AUTOTRIAL_S68_CROUCH=1 AUTOTRIAL_S68_LATERAL=0.6 AUTOTRIAL_S68_STOP_DIST=8.5 AUTOTRIAL_S68_CROUCH_DONE_DIST=7.0
export WSLENV="${WSLENV:+$WSLENV:}AUTOTRIAL_S68_CROUCH:AUTOTRIAL_S68_LATERAL:AUTOTRIAL_S68_STOP_DIST:AUTOTRIAL_S68_CROUCH_DONE_DIST"
# Scared startles at 8.5 m instead of 6.5 m: from 6.5 m the flee was still turning at the decision
# point, so the frames showed only a startle that read as covering the mouth.
scared_radius() { case "$1" in scared) echo 8.5 ;; *) echo 6.5 ;; esac; }
condition_args() { case "$1" in open) echo "" ;; narrow) echo "--corridor-width 2.0 --corridor-length 20" ;; sidewalk) echo "--environment sidewalk" ;; esac; }

mkdir -p "$OUT"
SUMMARY="$OUT/summary.csv"
[ -f "$SUMMARY" ] || echo "trial,type,appearance,condition,rep,status,attempts,min_dist,dist0,robot_speed_at_trigger,gates" > "$SUMMARY"
pkill -f roslaunch; pkill -f rosmaster; pkill -f move_base; pkill -f server_endpoint
for condition in $CONDITIONS; do
  for rep in $REPS; do
    for personality in $PERSONALITIES; do
      name="${personality}_${condition}_r${rep}"
      dir="$OUT/$name"
      if [ -f "$dir/pov_full.mp4" ] && grep -q "^$name,.*,ok," "$SUMMARY"; then
        echo "[reaction_test] skip $name (done)"; continue
      fi
      status=fail; attempts=0
      for attempt in 1 2; do
        attempts=$attempt
        rm -rf "$dir"
        echo "[reaction_test] $name attempt $attempt"
        bash "$HERE/run_trial_wsl.sh" --appearance "$APPEARANCE" --scenario headon $(reaction_args "$personality") \
          --seed "$rep" --ped-speed 0.8 --duration "$DURATION" $(condition_args "$condition") \
          --scripted-robot "$ROBOT_SPEED" --ped-distance 16 --capture-distance 12 --pass-offset "$PASS_OFFSET" \
          --ped-free --scripted-ped-speed 0.82 --scared-radius $(scared_radius "$personality") --reaction-distance 6.5           --robot-nominal-avoidance --robot-avoid-onset 3.5 4.5 --out "$dir" > "$OUT/$name.log" 2>&1
        rc=$?
        if [ $rc = 0 ] && [ -f "$dir/pov_full.mp4" ]; then status=ok; break; fi
        # A reacting pedestrian can legitimately break the approach gate's monotonic check (it
        # stops or backs off), so usable = video, trigger speed and file manifest.
        if [ -f "$dir/pov_full.mp4" ] && grep -q "trigger-speed gate: PASS" "$OUT/$name.log" \
           && grep -q "file manifest gate: PASS" "$OUT/$name.log"; then
          status=ok; break
        fi
      done
      min_dist=$(grep -o 'min_dist reached: [0-9.]*' "$OUT/$name.log" | awk '{print $3}' | head -1)
      dist0=$(grep -o 'dist0=[0-9.]*' "$OUT/$name.log" | head -1 | cut -d= -f2)
      trig=$(grep -o 'robotSpeedAtTrigger=[0-9.]*' "$OUT/$name.log" | head -1 | cut -d= -f2)
      gates=$(grep -o '[a-z -]* gate: \(PASS\|FAIL\)' "$OUT/$name.log" | sed 's/ gate: /=/' | tr -d ' ' | sort -u | tr '\n' ';')
      sed -i "/^$name,/d" "$SUMMARY"
      echo "$name,$personality,$APPEARANCE,$condition,$rep,$status,$attempts,$min_dist,$dist0,$trig,$gates" >> "$SUMMARY"
      echo "[reaction_test] $name -> $status (min_dist=$min_dist)"
    done
  done
done
echo "[reaction_test] done: $(grep -c ',ok,' "$SUMMARY") ok, $(grep -c ',fail,' "$SUMMARY") failed -> $SUMMARY"
