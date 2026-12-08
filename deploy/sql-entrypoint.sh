#!/bin/sh
set -eu
umask 077
mkdir -p /var/opt/mssql/ro-backups
MSSQL_SA_PASSWORD=$(cat /run/secrets/sql_sa_password)
export MSSQL_SA_PASSWORD
exec /opt/mssql/bin/sqlservr
