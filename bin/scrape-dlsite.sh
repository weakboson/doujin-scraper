#!/usr/bin/env bash
set -eu
source bin/base.sh

find "${BASEDIR}" -maxdepth 1 -name 'RJ*.zip' -exec basename -s .zip {} \; \
  | node dest/dlsite.js \
  >| data/dlsite-map.txt
