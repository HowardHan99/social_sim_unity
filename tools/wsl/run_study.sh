#!/bin/bash
# Study scenes (tools/study_scenes.py): render each scene to the stimulus specification.
#   bash tools/wsl/run_study.sh OUT_DIR "SCENES..."      (FORCE=1 re-renders finished scenes)
HERE="$(cd "$(dirname "${BASH_SOURCE[0]}")" && pwd)"
OUT="$1"; SCENES="$2"
mkdir -p "$OUT"
SUMMARY="$OUT/summary.csv"
[ -f "$SUMMARY" ] || echo "scene,status,attempts" > "$SUMMARY"
pkill -f roslaunch; pkill -f rosmaster; pkill -f move_base; pkill -f server_endpoint
for scene in $SCENES; do
  dir="$OUT/$scene"
  if [ -z "$FORCE" ] && [ -f "$dir/pov_full.mp4" ] && grep -q "^$scene,ok," "$SUMMARY"; then echo "[study] skip $scene"; continue; fi
  SARGS="$(python3 "$HERE/../study_scenes.py" args "$scene")" || { echo "[study] args failed $scene"; continue; }
  status=fail; attempts=0
  for attempt in 1 2; do
    attempts=$attempt; rm -rf "$dir"
    echo "[study] $scene attempt $attempt"
    eval bash "$HERE/run_trial_wsl.sh" --scenario headon --appearance male_adult_01 --personality indifferent \
      --reaction-script indifferent --reaction-onset 0.5 --seed 1 --ped-speed 0.8 --ped-distance 16 --capture-distance 12 \
      --scripted-ped-speed 0.82 --robot-nominal-avoidance --robot-avoid-onset 0.05 0.05 \
      $SARGS --out "$dir" > "$OUT/$scene.log" 2>&1
    if [ -f "$dir/pov_full.mp4" ]; then status=ok; break; fi
  done
  [ -d "$dir" ] && python3 "$HERE/../study_scenes.py" json "$scene" > "$dir/study_design.json"
  sed -i "/^$scene,/d" "$SUMMARY"; echo "$scene,$status,$attempts" >> "$SUMMARY"
  echo "[study] $scene -> $status"
done
echo "[study] done: $(grep -c ',ok,' "$SUMMARY") ok, $(grep -c ',fail,' "$SUMMARY") failed"
