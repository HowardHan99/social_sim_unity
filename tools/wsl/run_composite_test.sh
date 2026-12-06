#!/bin/bash
# Composite-scene unit test: several pedestrians at once (groups, a group plus an individual,
# mixed pedestrian types, mixed reactions), same scripted robot and timing as the single-pedestrian
# tests. The primary pedestrian walks the usual line 0.8 m to the robot's left; the others are
# placed relative to it with --extra-ped (lateral: + further to the robot's left, - toward and past
# the robot's line; along: further back). Everyone is held on their own line at 0.82 m/s; a
# reaction (ReactionDirector) starts at the shared onset distance, as in run_reaction_scripted.sh.
#
#   bash tools/wsl/run_composite_test.sh [out_dir] [conditions] [reps] [scenes]
HERE="$(cd "$(dirname "${BASH_SOURCE[0]}")" && pwd)"
OUT="${1:-/mnt/d/SEAN_trial_outputs/composite_v1}"
CONDITIONS="${2:-open}"
REPS="${3:-1}"
ALL_SCENES="pair trio group_individual group_wheelchair group_child family_stroller group_yield group_blocking"
SCENES="${4:-$ALL_SCENES}"
DURATION="${DURATION:-11}"
ROBOT_SPEED="${ROBOT_SPEED:-0.6}"
PASS_OFFSET="${PASS_OFFSET:-0.8}"
REACTION_ONSET="${REACTION_ONSET:-8.0}"
# The robot keeps its straight line through the gap: avoidance would only start 0.05 m ahead of
# the stand-in on the primary line (sidestepping right, toward the individual, is wrong here).
ROBOT_AVOID="${ROBOT_AVOID:-0.05 0.05}"
# Side-by-side spacing of a walking group, and where the individual on the robot's other side
# walks: 1.7 m right of the primary line = 0.9 m to the robot's right, so the robot passes
# between the group and the individual through a ~1.7 m gap.
G=0.65
IND=-1.7
scene_args() {
  case "$1" in
    pair)             echo "--appearance male_adult_01 --extra-ped appearance=female_adult_01,lateral=$G,label=friend" ;;
    trio)             echo "--appearance male_adult_01 --extra-ped appearance=female_adult_01,lateral=$G,label=friend1 --extra-ped appearance=business_male_01,lateral=1.3,along=0.3,label=friend2" ;;
    group_individual) echo "--appearance male_adult_01 --extra-ped appearance=female_adult_01,lateral=$G,label=friend --extra-ped appearance=business_male_01,lateral=$IND,along=1.0,label=individual" ;;
    group_wheelchair) echo "--appearance male_adult_01 --extra-ped appearance=female_adult_01,lateral=$G,label=friend --extra-ped appearance=wheelchair_user,lateral=$IND,along=1.0,label=wheelchair" ;;
    group_child)      echo "--appearance male_adult_01 --extra-ped appearance=female_adult_01,lateral=$G,label=friend --extra-ped appearance=mpfb_child_girl,lateral=$IND,along=1.0,label=child" ;;
    family_stroller)  echo "--appearance female_adult_01 --stroller --extra-ped appearance=male_adult_01,lateral=0.75,label=partner --extra-ped appearance=mpfb_child_girl,lateral=1.25,along=-0.3,label=child" ;;
    group_yield)      echo "--appearance male_adult_01 --extra-ped appearance=female_adult_01,lateral=$G,label=friend --extra-ped appearance=business_male_01,lateral=$IND,along=1.0,reaction=yield,label=individual_yield" ;;
    group_blocking)   echo "--appearance male_adult_01 --extra-ped appearance=female_adult_01,lateral=$G,label=friend --extra-ped appearance=business_male_01,lateral=$IND,along=1.0,reaction=blocking,label=individual_blocking" ;;
  esac
}
condition_args() { case "$1" in open) echo "" ;; narrow) echo "--corridor-width 3.0 --corridor-length 20" ;; sidewalk) echo "--environment sidewalk" ;; *) echo "--environment $1" ;; esac; }

mkdir -p "$OUT"
SUMMARY="$OUT/summary.csv"
[ -f "$SUMMARY" ] || echo "trial,type,appearance,condition,rep,status,attempts,min_dist,dist0,robot_speed_at_trigger,gates" > "$SUMMARY"
pkill -f roslaunch; pkill -f rosmaster; pkill -f move_base; pkill -f server_endpoint
for condition in $CONDITIONS; do
  for rep in $REPS; do
    for scene in $SCENES; do
      name="${scene}_${condition}_r${rep}"
      dir="$OUT/$name"
      if [ -f "$dir/pov_full.mp4" ] && grep -q "^$name,.*,ok," "$SUMMARY"; then
        echo "[composite] skip $name (done)"; continue
      fi
      status=fail; attempts=0
      for attempt in 1 2; do
        attempts=$attempt
        rm -rf "$dir"
        echo "[composite] $name attempt $attempt"
        bash "$HERE/run_trial_wsl.sh" --scenario headon --personality indifferent $(scene_args "$scene") \
          --reaction-onset "$REACTION_ONSET" --seed "$rep" --ped-speed 0.8 --duration "$DURATION" $(condition_args "$condition") \
          --scripted-robot "$ROBOT_SPEED" --ped-distance 16 --capture-distance 12 --pass-offset "$PASS_OFFSET" \
          --scripted-ped-speed 0.82 --robot-nominal-avoidance --robot-avoid-onset $ROBOT_AVOID \
          --out "$dir" > "$OUT/$name.log" 2>&1
        rc=$?
        if [ $rc = 0 ] && [ -f "$dir/pov_full.mp4" ]; then status=ok; break; fi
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
      echo "$name,$scene,composite,$condition,$rep,$status,$attempts,$min_dist,$dist0,$trig,$gates" >> "$SUMMARY"
      echo "[composite] $name -> $status (min_dist=$min_dist)"
    done
  done
done
echo "[composite] done: $(grep -c ',ok,' "$SUMMARY") ok, $(grep -c ',fail,' "$SUMMARY") failed -> $SUMMARY"
