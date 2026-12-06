#!/bin/bash
# Run tools/run_trial.py on the Windows workstation: Unity (Windows) + ROS Noetic natively in WSL
# Ubuntu-20.04 (~/sim_ws). Usage, from Windows:
#   wsl -d Ubuntu-20.04 -- bash /mnt/d/SEAN-SOCIAL-REASONING-controlled/tools/wsl/run_trial_wsl.sh --appearance cyclist ...
# The SEAN Unity Editor must be closed (the trial launches its own batchmode editor).
set -e
HERE="$(cd "$(dirname "${BASH_SOURCE[0]}")" && pwd)"
export PATH="$HERE:$PATH"   # tools/wsl/docker stands in for the `ros` container
export SEAN_TRIAL_OUT_ROOT="${SEAN_TRIAL_OUT_ROOT:-/mnt/d/SEAN_trial_outputs}"
export SEAN_TRIAL_TIMEOUT_PAD="${SEAN_TRIAL_TIMEOUT_PAD:-240}"   # Unity cold start is slow here
export SEAN_MIN_TRIGGER_SPEED="${SEAN_MIN_TRIGGER_SPEED:-0.25}"   # this sim_ws caps the robot at 0.3 m/s
mkdir -p "$SEAN_TRIAL_OUT_ROOT"
touch "$SEAN_TRIAL_OUT_ROOT/.output_root_ok"
mkdir -p "$HOME/.ros/autotrial"
exec python3 "$HERE/../run_trial.py" "$@"
