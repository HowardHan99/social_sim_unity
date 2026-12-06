#!/bin/bash
# Behavioural-reaction unit test, scripted version (ReactionDirector): one general adult meets the
# scripted robot head-on, and every reaction is a fixed timeline that starts at the same robot
# distance (REACTION_ONSET, default 8 m). The approach is identical for every reaction (the
# pedestrian is held on its line at 0.82 m/s until onset), so the onset falls on the same frame in
# every trial, and the decision point (onset + DECISION_DELAY in package_reaction_dataset.py) shows
# each reaction equally far along. The robot is the same in every trial: straight line at 0.6 m/s,
# then a seeded sidestep around a nominal stand-in starting 2.8-3.4 m ahead of it, i.e. after the
# decision point.
#
#   bash tools/wsl/run_reaction_scripted.sh [out_dir] [conditions] [reps] [reactions]
HERE="$(cd "$(dirname "${BASH_SOURCE[0]}")" && pwd)"
OUT="${1:-/mnt/d/SEAN_trial_outputs/unit_test_v5}"
CONDITIONS="${2:-sidewalk open narrow}"
REPS="${3:-1}"
REACTIONS="${4:-indifferent phone photo yield scared surprised curious blocking}"
APPEARANCE="${APPEARANCE:-male_adult_01}"
DURATION="${DURATION:-11}"
ROBOT_SPEED="${ROBOT_SPEED:-0.6}"
PASS_OFFSET="${PASS_OFFSET:-0.8}"
REACTION_ONSET="${REACTION_ONSET:-8.0}"
EXTRA_ARGS="${EXTRA_ARGS:-}"
reaction_args() {
  case "$1" in
    phone) echo "--personality indifferent --reaction-script phone --phone texting" ;;
    photo) echo "--personality indifferent --reaction-script photo --phone photo" ;;
    *) echo "--personality indifferent --reaction-script $1" ;;
  esac
}
condition_args() { case "$1" in open) echo "" ;; narrow) echo "--corridor-width 2.0 --corridor-length 20" ;; sidewalk) echo "--environment sidewalk" ;; *) echo "--environment $1" ;; esac; }

mkdir -p "$OUT"
SUMMARY="$OUT/summary.csv"
[ -f "$SUMMARY" ] || echo "trial,type,appearance,condition,rep,status,attempts,min_dist,dist0,robot_speed_at_trigger,gates" > "$SUMMARY"
pkill -f roslaunch; pkill -f rosmaster; pkill -f move_base; pkill -f server_endpoint
for condition in $CONDITIONS; do
  for rep in $REPS; do
    for reaction in $REACTIONS; do
      name="${reaction}_${condition}_r${rep}"
      dir="$OUT/$name"
      if [ -f "$dir/pov_full.mp4" ] && grep -q "^$name,.*,ok," "$SUMMARY"; then
        echo "[reaction_scripted] skip $name (done)"; continue
      fi
      status=fail; attempts=0
      for attempt in 1 2; do
        attempts=$attempt
        rm -rf "$dir"
        echo "[reaction_scripted] $name attempt $attempt"
        bash "$HERE/run_trial_wsl.sh" --appearance "$APPEARANCE" --scenario headon $(reaction_args "$reaction") \
          --reaction-onset "$REACTION_ONSET" --seed "$rep" --ped-speed 0.8 --duration "$DURATION" $(condition_args "$condition") \
          --scripted-robot "$ROBOT_SPEED" --ped-distance 16 --capture-distance 12 --pass-offset "$PASS_OFFSET" \
          --scripted-ped-speed 0.82 --robot-nominal-avoidance --robot-avoid-onset 2.8 3.4 $EXTRA_ARGS \
          --out "$dir" > "$OUT/$name.log" 2>&1
        rc=$?
        if [ $rc = 0 ] && [ -f "$dir/pov_full.mp4" ]; then status=ok; break; fi
        # A reacting pedestrian legitimately breaks the approach gate's monotonic check.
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
      echo "$name,$reaction,$APPEARANCE,$condition,$rep,$status,$attempts,$min_dist,$dist0,$trig,$gates" >> "$SUMMARY"
      echo "[reaction_scripted] $name -> $status (min_dist=$min_dist)"
    done
  done
done
echo "[reaction_scripted] done: $(grep -c ',ok,' "$SUMMARY") ok, $(grep -c ',fail,' "$SUMMARY") failed -> $SUMMARY"
