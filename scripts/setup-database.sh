#!/usr/bin/env bash
set -euo pipefail

project_dir="$(cd "$(dirname "${BASH_SOURCE[0]}")/.." && pwd)"
cd "$project_dir"

if [[ -f .env ]]; then
    set -a
    # shellcheck disable=SC1091
    source .env
    set +a
fi

: "${MSSQL_SA_PASSWORD:?Set MSSQL_SA_PASSWORD or create .env from .env.example.}"

sql_container="${HRMS_SQL_CONTAINER:-hqhrms-sqlserver}"
database_name="${HRMS_DATABASE:-HRMS}"

if [[ ! "$database_name" =~ ^[A-Za-z0-9_]+$ ]]; then
    echo "HRMS_DATABASE may contain only letters, numbers, and underscores." >&2
    exit 1
fi

if ! docker inspect "$sql_container" >/dev/null 2>&1; then
    docker compose up -d sqlserver
elif [[ "$(docker inspect -f '{{.State.Running}}' "$sql_container")" != "true" ]]; then
    docker start "$sql_container" >/dev/null
fi

sqlcmd=(docker exec -i "$sql_container" /opt/mssql-tools18/bin/sqlcmd
    -S localhost -U sa -P "$MSSQL_SA_PASSWORD" -C -b)

echo "Waiting for SQL Server container '$sql_container'..."
for attempt in {1..60}; do
    if docker exec "$sql_container" /opt/mssql-tools18/bin/sqlcmd \
        -S localhost -U sa -P "$MSSQL_SA_PASSWORD" -C -b -Q "SELECT 1" \
        >/dev/null 2>&1; then
        break
    fi
    if [[ "$attempt" == 60 ]]; then
        echo "SQL Server did not become ready in time." >&2
        exit 1
    fi
    sleep 2
done

"${sqlcmd[@]}" -Q "IF DB_ID(N'$database_name') IS NULL CREATE DATABASE [$database_name];"

run_sql_file() {
    local file="$1"
    echo "Applying $file"
    "${sqlcmd[@]}" -d "$database_name" < "$file"
}

# First convert any legacy installation, then fill missing schema, rerun the
# repeatable converter for sequence/counter reconciliation, and seed only when empty.
run_sql_file Database/001_ConvertStringIdsToBigInt.sql
run_sql_file Database/002_BaselineSchema.sql
run_sql_file Database/BranchSiteSupport.sql
run_sql_file Database/DepartmentSupport.sql
run_sql_file Database/PositionSupport.sql
run_sql_file Database/JobGradeSupport.sql
run_sql_file Database/ReferenceDataSupport.sql
run_sql_file Database/001_ConvertStringIdsToBigInt.sql
run_sql_file Database/003_DevelopmentSeed.sql
run_sql_file Database/BranchSiteSupport.sql
run_sql_file Database/DepartmentSupport.sql
run_sql_file Database/PositionSupport.sql
run_sql_file Database/JobGradeSupport.sql
run_sql_file Database/ReferenceDataSupport.sql
run_sql_file Database/005_ModuleSetup.sql
run_sql_file Database/006_NavigationPermissions.sql
run_sql_file Database/004_VerifyDatabase.sql
run_sql_file Database/007_VerifyItSetup.sql

port="${MSSQL_PORT:-1434}"
echo
echo "HQ HRMS database setup is complete."
echo "For this terminal, configure the app with:"
echo "export ConnectionStrings__HRMS='Server=localhost,$port;Database=$database_name;User Id=sa;Password=<the password from .env>;Encrypt=True;TrustServerCertificate=True'"
