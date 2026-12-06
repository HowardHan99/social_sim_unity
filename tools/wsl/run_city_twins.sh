#!/bin/bash
# Twins of one city scene: same crowd, vehicles and robot; only the focal pedestrian's reaction x identity changes.
#   CITY_SET=scenes_v1sf bash tools/wsl/run_city_twins.sh [out_dir] [scene]
HERE="$(cd "$(dirname "${BASH_SOURCE[0]}")" && pwd)"
OUT="${1:-/mnt/d/SEAN_trial_outputs/city_twins_v1}"
SCENE="${2:-hs14}"
for focal in male_adult_08 mpfb_older_man; do
  for reaction in yield scared indifferent; do
    if [ -f "$OUT/${SCENE}_${reaction}_${focal}/pov_full.mp4" ]; then echo "skip $reaction $focal"; continue; fi
    bash "$HERE/run_city_test.sh" "$OUT" "$SCENE" "$reaction" "$focal" 0.8
  done
done
ls "$OUT"
