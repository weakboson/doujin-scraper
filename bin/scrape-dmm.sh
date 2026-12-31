#!/usr/bin/env bash
set -eu
source bin/base.sh

find "${BASEDIR}" -maxdepth 1 -name 'd_*.zip' -exec basename -s .zip {} \; \
  | node dest/index.js \
  >| data/dmm-map.txt
