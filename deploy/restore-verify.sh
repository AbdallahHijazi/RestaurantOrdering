#!/bin/sh
set -eu
backup=${1:?Pass a verified backup directory}
compose="$(dirname "$0")/compose.sh"
stamp=$(date -u +%Y%m%d%H%M%S)
(cd "$backup" && sha256sum -c SHA256SUMS)
for source in RestaurantOrdering RestaurantOrderingPlatform; do
    target="RestoreCheck_${source}_${stamp}"
    name="$target.bak"
    sh "$compose" exec -T sql sh -c "umask 077; cat > /var/opt/mssql/ro-backups/$name" < "$backup/$source.bak"
    query="RESTORE FILELISTONLY FROM DISK=N'/var/opt/mssql/ro-backups/$name';"
    logical=$(sh "$compose" exec -T sql sh /ops/sql-command.sh -d master -h -1 -W -s "|" -Q "SET NOCOUNT ON; $query")
    moves=$(printf '%s\n' "$logical" | awk -F'|' -v target="$target" '
      $3 ~ /^[DL]$/ {
        if ($1 !~ /^[a-zA-Z0-9_]+$/) exit 1;
        extension=($3=="L" ? "ldf" : "mdf");
        printf ", MOVE N\047%s\047 TO N\047/var/opt/mssql/data/%s_%d.%s\047", $1,target,++count,extension;
      }
      END { if (count < 2) exit 1; }')
    sh "$compose" exec -T sql sh /ops/sql-command.sh -d master -Q "
      IF DB_ID(N'$target') IS NOT NULL THROW 50000, 'Restore target already exists', 1;
      RESTORE DATABASE [$target] FROM DISK=N'/var/opt/mssql/ro-backups/$name' WITH CHECKSUM $moves;
      DBCC CHECKDB (N'$target') WITH NO_INFOMSGS;"
    printf 'Restored and checked %s\n' "$target"
done
(cd "$backup" && tar -tf application-files.tar >/dev/null)
