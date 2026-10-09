#!/usr/bin/env bash
set -euo pipefail

# .NET 10's browser-refresh/Hot Reload helper can stall before it launches the
# application on macOS. Keep file watching and automatic process restarts, but
# bypass that helper; the launch profile can still open the initial browser page.
export DOTNET_WATCH_SUPPRESS_BROWSER_REFRESH=1

exec dotnet watch --no-hot-reload run "$@"
