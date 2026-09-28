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

required_pages=(
    ModuleSetup UserGroupSetup AccessRightSetup UserAccessGroupSetup SystemParameterSetup
    Company BranchSite Department Position JobGrade HrReferenceData
)

for page in "${required_pages[@]}"; do
    [[ -f "Pages/Dashboard/${page}.cshtml" ]] || { echo "Missing Razor page: $page" >&2; exit 1; }
    [[ -f "Pages/Dashboard/${page}.cshtml.cs" ]] || { echo "Missing page handler: $page" >&2; exit 1; }
done

require_handler() {
    local page="$1"
    local handler="$2"
    if ! grep -q "${handler}" "Pages/Dashboard/${page}.cshtml.cs"; then
        echo "${page} is missing its required ${handler} database handler." >&2
        exit 1
    fi
}

# IT Setup writes and workflows.
for handler in OnPostSaveAsync OnPostMoveAsync OnPostMoveToParentAsync OnPostToggleActiveAsync OnPostDeleteAsync; do
    require_handler ModuleSetup "$handler"
done
for handler in OnPostSaveAsync OnPostToggleActiveAsync OnPostAddMembersAsync OnPostRemoveMemberAsync OnPostDeleteAsync; do
    require_handler UserGroupSetup "$handler"
done
for handler in OnPostSaveAsync OnPostCopyFromAsync; do
    require_handler AccessRightSetup "$handler"
done
require_handler UserAccessGroupSetup OnPostSaveAsync
for handler in OnPostSaveAsync OnPostToggleStatusAsync; do
    require_handler SystemParameterSetup "$handler"
done

# Every HR Setup master must persist edits and support activation state.
for page in Company BranchSite Department Position JobGrade HrReferenceData; do
    require_handler "$page" OnPostSaveAsync
    require_handler "$page" OnPostToggleStatusAsync
done

echo "Building the HRMS application..."
dotnet build --no-restore

echo
echo "Verifying the configured HRMS database and all System Setup contracts..."
dotnet run \
    --project Tools/DatabaseSetup/Hrms.DatabaseSetup.csproj \
    -- \
    --project-dir "$project_dir" \
    --verify-only

echo
echo "System Setup verification passed: 5 IT Setup pages and 6 HR Setup pages are backed by compiled handlers and a valid database schema."
