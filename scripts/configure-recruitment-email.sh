#!/usr/bin/env bash
set -euo pipefail

project_dir="$(cd "$(dirname "${BASH_SOURCE[0]}")/.." && pwd)"
project_file="$project_dir/HRMS.Login.csproj"

if ! command -v dotnet >/dev/null 2>&1; then
    echo "The .NET SDK is not installed or is not available on PATH." >&2
    exit 1
fi

if [[ ! -f "$project_file" ]]; then
    echo "HRMS.Login.csproj was not found at $project_file." >&2
    exit 1
fi

if [[ ! -t 0 ]]; then
    echo "Run this script in an interactive VS Code terminal." >&2
    exit 1
fi

mailbox=""
while [[ ! "$mailbox" =~ ^[^[:space:]@]+@[^[:space:]@]+\.[^[:space:]@]+$ ]]; do
    read -r -p "Mailbox address (e.g. hr@i-ruma.com): " mailbox
    if [[ ! "$mailbox" =~ ^[^[:space:]@]+@[^[:space:]@]+\.[^[:space:]@]+$ ]]; then
        echo "Please enter a valid email address." >&2
    fi
done

password=""
while [[ -z "$password" ]]; do
    read -r -s -p "Mailbox password: " password
    echo
    if [[ -z "$password" ]]; then
        echo "The password cannot be empty." >&2
    fi
done

cleanup() {
    password=""
}
trap cleanup EXIT

public_url=""
while [[ ! "$public_url" =~ ^https://[^[:space:]]+$ ]] || [[ "$public_url" =~ ^https://(localhost|127\.0\.0\.1|\[::1\])([/:]|$) ]]; do
    read -r -p "Public HRMS URL candidates can open (HTTPS, e.g. https://hrms.example.com): " public_url
    public_url="${public_url%/}"
    if [[ ! "$public_url" =~ ^https://[^[:space:]]+$ ]] || [[ "$public_url" =~ ^https://(localhost|127\.0\.0\.1|\[::1\])([/:]|$) ]]; then
        echo "Enter the externally reachable HTTPS address of the deployed HRMS. Localhost links only work on this laptop." >&2
    fi
done

dotnet user-secrets set "Recruitment:Smtp:Host" "mail.i-ruma.com" --project "$project_file"
dotnet user-secrets set "Recruitment:Smtp:Port" "587" --project "$project_file"
dotnet user-secrets set "Recruitment:Smtp:Username" "$mailbox" --project "$project_file"
dotnet user-secrets set "Recruitment:Smtp:Password" "$password" --project "$project_file"
dotnet user-secrets set "Recruitment:Smtp:From" "$mailbox" --project "$project_file"
dotnet user-secrets set "Recruitment:PublicBaseUrl" "$public_url" --project "$project_file"

echo
echo "Recruitment email settings were saved in .NET user secrets."
echo "The password was hidden while you typed and was not written to this repository."
echo "Restart dotnet watch so the SMTP worker loads the new settings."
