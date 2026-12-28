#!/usr/bin/env bash
# Puts a backup into an empty database and an empty folder. It overwrites nothing, and does not touch the erasure ledger.
#
#   restore.sh <backup> <folder for the uploaded files>
#
# The database is named as for backup.sh. Stop the API first. When it starts, it erases those students again who were erased since the backup was made. See masara_docs/api/backups.md.
set -euo pipefail
umask 077
source "$(dirname "${BASH_SOURCE[0]}")/common.sh"

(($# == 2)) || fail "Usage: restore.sh <backup> <folder for the uploaded files>"
: "${PGDATABASE:?Name the database in PGDATABASE.}"
backup="$(realpath -- "$1")"
files="$2"
name="$(basename -- "$backup")"

[[ "$name" =~ ^$BACKUP_NAME$ ]] || fail "$name is not the name of a finished backup."
[[ -f "$backup/database.dump" && -f "$backup/files.tar" ]] || fail "$backup is not complete."
too_old=0
is_too_old "$name" || too_old=$?
((too_old != 2)) || fail "The name of $backup holds no moment."
# The erasure ledger forgets a student after $BACKUP_DAYS days, and then nothing would erase them again.
((too_old == 1)) || fail "$name is $((BACKUP_DAYS - 1)) days old or older. It should have been deleted, and cannot be restored."

tables="$(psql --no-psqlrc --no-align --tuples-only --set=ON_ERROR_STOP=1 --command="
  select count(*) from pg_class c join pg_namespace n on n.oid = c.relnamespace
  where c.relkind in ('r', 'p') and n.nspname <> 'information_schema' and n.nspname not like 'pg\_%'")"
[[ "$tables" == 0 ]] || fail "The database $PGDATABASE is not empty."
mkdir -p -- "$files"
there="$(find "$files" -mindepth 1 -print -quit)"
[[ -z "$there" ]] || fail "The folder $files is not empty."

# The files first: an API that starts on the database without them could not delete those of the students it erases again.
trap 'find "$files" -mindepth 1 -delete' EXIT
tar --extract --file="$backup/files.tar" --directory="$files" --no-same-owner
pg_restore --no-owner --exit-on-error --single-transaction --dbname="$PGDATABASE" "$backup/database.dump"
trap - EXIT
echo "Restored $name. Start the API: it stays closed until the students who were erased since then are erased again."
