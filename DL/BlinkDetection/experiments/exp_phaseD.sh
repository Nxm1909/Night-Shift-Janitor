#!/usr/bin/env bash
# Phase D: seeds 1 and 2 for the compact student without KD and with the KD setting picked by validation (T=2, alpha=0.6).
cd "$(dirname "$0")/.."
PY=.venv/Scripts/python.exe
run() { echo "=== $1 ==="; $PY train.py --no-tensorboard "${@:2}" --name "$1" 2>&1 | grep -v "batch/s\|it/s\]"; }
T=rt_aug2_s42
for s in 1 2; do
  run s5_s$s           --model effnet_s5 --aug strong2 --seed $s --init-backbone $T
  run s5_kd_T2_a06_s$s --model effnet_s5 --aug strong2 --seed $s --init-backbone $T --teacher $T --kd-T 2 --kd-alpha 0.6
done
echo "=== done ==="
