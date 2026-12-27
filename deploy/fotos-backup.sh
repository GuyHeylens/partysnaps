#!/bin/sh
# Kopieert nieuwe foto's naar een tweede bucket. Wist of overschrijft nooit iets in de kopie.
# Instellingen: fotos-backup.env.example
set -eu
docker run --rm --env-file "${1:-/opt/backups/partysnaps-fotos.env}" --entrypoint sh rclone/rclone:1 -ec '
  rclone copy "bron:$BRON_BUCKET" "kopie:$KOPIE_BUCKET" --ignore-existing --transfers 8
  rclone check "bron:$BRON_BUCKET" "kopie:$KOPIE_BUCKET" --one-way --size-only
  rclone size "kopie:$KOPIE_BUCKET"'
echo "$(date '+%F %T') Fotokopie in orde"
