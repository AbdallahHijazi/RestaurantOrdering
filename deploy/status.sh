#!/bin/sh
set -eu
compose="$(dirname "$0")/compose.sh"
sh "$compose" ps
docker stats --no-stream $(sh "$compose" ps -q)
sh "$compose" exec -T backend df -h /app/wwwroot/uploads /app/data/keys
sh "$compose" exec -T sql df -h /var/opt/mssql
sh "$compose" exec -T sql sh /ops/sql-command.sh -d master -Q  "SET NOCOUNT ON; SELECT name,state_desc,recovery_model_desc FROM sys.databases WHERE name IN ('RestaurantOrdering','RestaurantOrderingPlatform');"
