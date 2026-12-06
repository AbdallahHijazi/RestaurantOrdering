#!/bin/sh
set -eu
umask 077
destination=${1:?Pass a new backup destination directory}
mkdir "$destination"
compose="$(dirname "$0")/compose.sh"
stamp=$(date -u +%Y%m%dT%H%M%SZ)
for database in RestaurantOrdering RestaurantOrderingPlatform; do
    backup="${database}_${stamp}.bak"
    sh "$compose" exec -T sql /bin/sh /ops/sql-command.sh -d master -Q "
      BACKUP DATABASE [$database] TO DISK=N'/var/opt/mssql/ro-backups/$backup' WITH COPY_ONLY,CHECKSUM;
      RESTORE VERIFYONLY FROM DISK=N'/var/opt/mssql/ro-backups/$backup' WITH CHECKSUM;"
    sh "$compose" cp "sql:/var/opt/mssql/ro-backups/$backup" "$destination/$database.bak"
done
sh "$compose" run --rm --no-deps -T --entrypoint tar backend -cf - -C /app wwwroot/uploads data/keys > "$destination/application-files.tar"
(cd "$destination" && sha256sum RestaurantOrdering.bak RestaurantOrderingPlatform.bak application-files.tar > SHA256SUMS)
printf 'Verified backup package: %s\n' "$destination"
