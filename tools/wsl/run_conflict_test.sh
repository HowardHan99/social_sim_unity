#!/bin/bash
# Conflict scenes (v6): spatial elements (bus stop, bus, shop doors, barrier, cafe seating) and
# designed pedestrian conflicts, composed factor by factor. The scenes, their timetables and their
# labels live in tools/conflict_scenes.py; this runs them. The robot drives straight at 0.6 m/s
# and brakes after the decision point; the trial's primary pedestrian is a background walker.
#
#   bash tools/wsl/run_conflict_test.sh [out_dir] [scenes] [reps]
HERE="$(cd "$(dirname "${BASH_SOURCE[0]}")" && pwd)"
OUT="${1:-/mnt/d/SEAN_trial_outputs/conflict_v1}"
SCENES="${2:-$(python3 "$HERE/../conflict_scenes.py" list)}"
REPS="${3:-1}"
DURATION="${DURATION:-11}"

mkdir -p "$OUT"
SUMMARY="$OUT/summary.csv"
[ -f "$SUMMARY" ] || echo "trial,scene,rep,status,attempts,gates" > "$SUMMARY"
pkill -f roslaunch; pkill -f rosmaster; pkill -f move_base; pkill -f server_endpoint
for rep in $REPS; do
  for scene in $SCENES; do
    name="${scene}_r${rep}"
    dir="$OUT/$name"
    if [ -f "$dir/pov_full.mp4" ] && grep -q "^$name,.*,ok," "$SUMMARY"; then
      echo "[conflict] skip $name (done)"; continue
    fi
    SARGS="$(python3 "$HERE/../conflict_scenes.py" args "$scene")"
    status=fail; attempts=0
    for attempt in 1 2; do
      attempts=$attempt
      rm -rf "$dir"
      echo "[conflict] $name attempt $attempt"
      eval bash "$HERE/run_trial_wsl.sh" --scenario headon --appearance male_adult_01 --personality indifferent --reaction-script indifferent \
        --reaction-onset 8.0 --seed "$rep" --ped-speed 0.8 --duration "$DURATION" \
        --scripted-robot 0.6 --ped-distance 16 --capture-distance 12 \
        --scripted-ped-speed 0.82 --robot-nominal-avoidance --robot-avoid-onset 0.05 0.05 \
        $SARGS --out "$dir" > "$OUT/$name.log" 2>&1
      rc=$?
      if [ $rc = 0 ] && [ -f "$dir/pov_full.mp4" ]; then status=ok; break; fi
      if [ -f "$dir/pov_full.mp4" ] && grep -q "file manifest gate: PASS" "$OUT/$name.log"; then status=ok; break; fi
    done
    [ -d "$dir" ] && python3 "$HERE/../conflict_scenes.py" labels "$scene" > "$dir/conflict_labels.json"
    gates=$(grep -o '[a-z -]* gate: \(PASS\|FAIL\)' "$OUT/$name.log" | sed 's/ gate: /=/' | tr -d ' ' | sort -u | tr '\n' ';')
    sed -i "/^$name,/d" "$SUMMARY"
    echo "$name,$scene,$rep,$status,$attempts,$gates" >> "$SUMMARY"
    echo "[conflict] $name -> $status"
  done
done
echo "[conflict] done: $(grep -c ',ok,' "$SUMMARY") ok, $(grep -c ',fail,' "$SUMMARY") failed -> $SUMMARY"
