#!/bin/bash
# Herald Square city scenes as scripted-robot trials (--environment herald): one sampled city scene + a focal oncoming
# pedestrian with a ReactionDirector reaction. Scene, timetables and labels: tools/city_scene.py.
#   bash tools/wsl/run_city_test.sh [out_dir] [scene] [reaction] [focal_appearance] [lateral] [focal_extra_args] [label]
#   focal_extra_args: e.g. "--stroller"; label names the trial dir (default: the appearance)
HERE="$(cd "$(dirname "${BASH_SOURCE[0]}")" && pwd)"
OUT="${1:-/mnt/d/SEAN_trial_outputs/city_v1}"
export CITY_SET="${CITY_SET:-scenes}"
SCENE="${2:-hs14}"
REACTION="${3:-yield}"
FOCAL="${4:-female_adult_03}"
LATERAL="${5:-0.8}"
FEXTRA="${6:-}"
FLABEL="${7:-$FOCAL}"
DURATION="${DURATION:-11}"
name="${SCENE}_${REACTION}_${FLABEL}"
dir="$OUT/$name"
mkdir -p "$OUT"
# another session may hold the project (batch jobs): wait until no Unity has it open
for i in $(seq 1 240); do
  n=$(powershell.exe -NoProfile -ExecutionPolicy Bypass -File "$(wslpath -w "$HERE/project_busy.ps1")" | tr -dc "0-9")
  [ "$n" = "0" ] && break; echo "[city] project busy, waiting"; sleep 30
done
pkill -f roslaunch; pkill -f rosmaster; pkill -f move_base; pkill -f server_endpoint
CARGS="$(python3 "$HERE/../city_scene.py" args "$SCENE" --reaction "$REACTION" --focal "$FOCAL" --lateral "$LATERAL")"
rm -rf "$dir"
echo "[city] $name"
eval bash "$HERE/run_trial_wsl.sh" --scenario headon --personality indifferent \
  --reaction-onset 8.0 --seed 1 --ped-speed 0.8 --duration "$DURATION" \
  --ped-distance 16 --capture-distance 12 \
  --scripted-ped-speed 0.82 --robot-nominal-avoidance --robot-avoid-onset 0.05 0.05 \
  $CARGS $FEXTRA --out "$dir" > "$OUT/$name.log" 2>&1
rc=$?
[ -d "$dir" ] && python3 "$HERE/../city_scene.py" labels "$SCENE" --reaction "$REACTION" --focal "$FOCAL" --lateral "$LATERAL" > "$dir/city_labels.json"
[ -d "$dir" ] && echo "{\"focal_label\": \"$FLABEL\", \"focal_extra\": \"$FEXTRA\"}" > "$dir/focal_identity.json"
echo "[city] $name rc=$rc pov=$( [ -f "$dir/pov_full.mp4" ] && echo yes || echo no )"
