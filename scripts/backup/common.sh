# What backup.sh and restore.sh share. It is sourced, not run.

# The same number as KeptUntil.BackupDays: the day that people are told comes from there.
readonly BACKUP_DAYS=90

readonly BACKUP_NAME='masara-[0-9]{8}T[0-9]{6}Z'

# When this run began. Everything is counted from here, however long it takes.
NOW="$(date -u +%s)"
readonly NOW

# Whether the backup with this name is too old: one day before the last one, by the hour. So a run each day leaves none that reaches the last day, in whatever
# time zone somebody counts it. 2 when the name holds no moment.
is_too_old() {
  local at="${1#masara-}" made
  made="$(date -u -d "${at:0:8} ${at:9:2}:${at:11:2}:${at:13:2}" +%s)" || return 2
  ((NOW - made >= (BACKUP_DAYS - 1) * 86400))
}

fail() {
  echo "$1" >&2
  exit 1
}
