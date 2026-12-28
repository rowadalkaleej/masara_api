#!/usr/bin/env bash
# Deletes the backups that are too old, and makes a new one of the database and of the uploaded files.
#
#   backup.sh <folder of the uploaded files> <folder for the backups>
#
# The database is the one that the variables of the PostgreSQL tools name: PGHOST, PGPORT, PGUSER, PGDATABASE. The password belongs in the file
# that PGPASSFILE names. See masara_docs/api/backups.md.
set -euo pipefail
umask 077
source "$(dirname "${BASH_SOURCE[0]}")/common.sh"

(($# == 2)) || fail "Usage: backup.sh <folder of the uploaded files> <folder for the backups>"
: "${PGDATABASE:?Name the database in PGDATABASE.}"
[[ -d "$1" ]] || fail "There is no folder $1."
[[ -d "$2" ]] || fail "There is no folder $2."
files="$(realpath -- "$1")"
backups="$(realpath -- "$2")"

# So that what looks unfinished below is from a run that has ended. The lock goes with this process, however it ends.
exec {folder}<"$backups"
flock --nonblock "$folder" || fail "Another backup into $backups is going on."

# First, and whatever becomes of the new one: the day on which the last backup of an erased student expires was promised.
mapfile -d '' -t there < <(find "$backups" -mindepth 1 -maxdepth 1 -type d -regextype posix-extended -regex ".*/$BACKUP_NAME(\.partial)?" -print0)
wait "$!" || fail "The backups in $backups cannot be read."
undeleted=0
for old in "${there[@]}"; do
  too_old=0
  [[ "$old" == *.partial ]] || is_too_old "$(basename -- "$old")" || too_old=$?
  if ((too_old == 0)); then
    if rm -rf -- "$old"; then
      echo "Deleted $old."
    else
      undeleted=1
    fi
  elif ((too_old == 2)); then
    echo "The name of $old holds no moment, so it was left." >&2
    undeleted=1
  fi
done

[[ "$backups/" != "$files/"* ]] || fail "The backups cannot be inside the uploaded files."
ledger="$(find "$files" -name erasure-ledger -print -quit)"
[[ -z "$ledger" ]] || fail "$files holds the erasure ledger, which is never part of a backup. Name the folder of the uploaded files only."

name="masara-$(date -u -d "@$NOW" +%Y%m%dT%H%M%SZ)"
partial="$backups/$name.partial"
mkdir -- "$partial"
trap 'rm -rf -- "$partial"' EXIT

touch -- "$partial/started"
pg_dump --format=custom --no-owner --file="$partial/database.dump"
# Without what was stored since the dump began: no row in it leads to such a file, so nobody could find it again to erase it.
find "$files" -type f ! -newer "$partial/started" -printf '%P\0' |
  tar --create --file="$partial/files.tar" --directory="$files" --null --verbatim-files-from --files-from=-
rm -- "$partial/started"
mv --no-target-directory -- "$partial" "$backups/$name"
trap - EXIT
echo "Made $backups/$name."

((undeleted == 0)) || fail "Not every backup that is too old was deleted."
