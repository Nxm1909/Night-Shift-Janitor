#!/usr/bin/env bash
# Phase B: seeds 1 and 2 for the three main configurations (seed 42 runs exist: effnet, rt_s42, rt_aug2_s42).
# Phase C: compact student (EfficientNet cut after stage 5) with / without knowledge distillation, seed 42 screening.
#          Teacher = rt_aug2_s42 (best validation mean F1 of phase A); student starts from the teacher's stages 0-5.
cd "$(dirname "$0")/.."
PY=.venv/Scripts/python.exe
run() { echo "=== $1 ==="; $PY train.py --no-tensorboard "${@:2}" --name "$1" 2>&1 | grep -v "batch/s\|it/s\]"; }
for s in 1 2; do
  run base_old_s$s --model effnet --no-rtbene-train --no-rtbene-val --aug strong --seed $s
  run rt_s$s       --model effnet --aug strong  --seed $s
  run rt_aug2_s$s  --model effnet --aug strong2 --seed $s
done
T=rt_aug2_s42
run s5_s42            --model effnet_s5 --aug strong2 --seed 42 --init-backbone $T
run s5_kd_T2_a03_s42  --model effnet_s5 --aug strong2 --seed 42 --init-backbone $T --teacher $T --kd-T 2 --kd-alpha 0.3
run s5_kd_T2_a06_s42  --model effnet_s5 --aug strong2 --seed 42 --init-backbone $T --teacher $T --kd-T 2 --kd-alpha 0.6
run s5_kd_T4_a03_s42  --model effnet_s5 --aug strong2 --seed 42 --init-backbone $T --teacher $T --kd-T 4 --kd-alpha 0.3
run s5_kd_T4_a06_s42  --model effnet_s5 --aug strong2 --seed 42 --init-backbone $T --teacher $T --kd-T 4 --kd-alpha 0.6
echo "=== done ==="
