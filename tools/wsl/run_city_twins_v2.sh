#!/bin/bash
# City twins v2 (ORCA crowd, scenes_v3): per scene a reaction sweep (adult focal) and an identity sweep (indifferent).
#   bash tools/wsl/run_city_twins_v2.sh [out_dir] [scenes...]
HERE="$(cd "$(dirname "${BASH_SOURCE[0]}")" && pwd)"
OUT="${1:-/mnt/d/SEAN_trial_outputs/city_twins_v2}"; shift
SCENES="${*:-hs14 hs02 hs06 hs15 hs46 hs24}"
export CITY_SET="${CITY_SET:-scenes_v3}"
mkdir -p "$OUT"
for sc in $SCENES; do
  for r in yield scared indifferent hurry; do
    [ -f "$OUT/${sc}_${r}_adult/pov_full.mp4" ] || bash "$HERE/run_city_test.sh" "$OUT" "$sc" "$r" male_adult_08 0.8 "" adult
  done
  for spec in "mpfb_older_man||older" "older_adult||walker_user" "female_adult_01|--stroller|stroller"; do
    IFS='|' read -r app extra lab <<< "$spec"
    [ -f "$OUT/${sc}_indifferent_${lab}/pov_full.mp4" ] || bash "$HERE/run_city_test.sh" "$OUT" "$sc" indifferent "$app" 0.8 "$extra" "$lab"
  done
done
echo "[twins_v2] done"
