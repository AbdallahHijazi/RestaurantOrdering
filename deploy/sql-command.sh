#!/bin/sh
set -eu
SQLCMDPASSWORD=$(cat /run/secrets/sql_sa_password)
export SQLCMDPASSWORD
exec /opt/mssql-tools18/bin/sqlcmd -S localhost -U sa -C -b "$@"
