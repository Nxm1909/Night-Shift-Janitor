#!/usr/bin/env bash
# Phase A screening (seed 42): effect of RT-BENE data, strong2 augmentation and CLAHE on EfficientNet-B0.
cd "$(dirname "$0")/.."
PY=.venv/Scripts/python.exe
run() { echo "=== $1 ==="; $PY train.py --no-tensorboard "${@:2}" --name "$1" 2>&1 | grep -v "batch/s\|it/s\]"; }
run base_s42      --model effnet --no-rtbene-train --aug strong  --seed 42
run rt_s42        --model effnet                   --aug strong  --seed 42
run rt_aug2_s42   --model effnet                   --aug strong2 --seed 42
run rt_aug2_clahe_s42 --model effnet               --aug strong2 --seed 42 --clahe-p 0.5
echo "=== done ==="
