#!/usr/bin/env bash
# Posts the decision on the candidate (tools/ApiGate/README.md, "Reporting").
#   report.sh <success|failure> <description> <candidate> <details url>
# With the gate's GitHub App configured (APP_ID and APP_PRIVATE_KEY, secrets of the main-only "api-gate" environment),
# as the App: a check run named "API gate", the only result the ruleset accepts. Without it (bootstrap), as the
# workflow's token: a commit status named "API gate (bootstrap)", which no ruleset should require.
set -euo pipefail
state="$1"; description="$2"; candidate="$3"; url="$4"
[[ "$state" == success || "$state" == failure ]] || { echo "::error::Unknown state $state"; exit 1; }
api="${GITHUB_API_URL:-https://api.github.com}"

if [[ -z "${APP_ID:-}" || -z "${APP_PRIVATE_KEY:-}" ]]; then
  echo "::warning::The gate's GitHub App is not configured; posting the bootstrap status, which nothing should require."
  gh api "repos/$REPOSITORY/statuses/$candidate" -f state="$state" -f context="API gate (bootstrap)" \
    -f description="$description" -f target_url="$url" > /dev/null
  exit 0
fi

b64url() { openssl base64 -A | tr '+/' '-_' | tr -d '='; }
key=$(mktemp); trap 'rm -f "$key"' EXIT; chmod 600 "$key"
printf '%s\n' "$APP_PRIVATE_KEY" > "$key"
now=$(date +%s)
header=$(printf '{"alg":"RS256","typ":"JWT"}' | b64url)
payload=$(printf '{"iat":%d,"exp":%d,"iss":"%s"}' $((now - 60)) $((now + 540)) "$APP_ID" | b64url)
signature=$(printf '%s.%s' "$header" "$payload" | openssl dgst -sha256 -sign "$key" -binary | b64url)
jwt="$header.$payload.$signature"
call() { curl -fsS -H "Accept: application/vnd.github+json" -H "X-GitHub-Api-Version: 2022-11-28" "$@"; }
installation=$(call -H "Authorization: Bearer $jwt" "$api/repos/$REPOSITORY/installation" | jq -er .id)
token=$(call -X POST -H "Authorization: Bearer $jwt" "$api/app/installations/$installation/access_tokens" \
  -d "$(jq -nc --arg r "${REPOSITORY#*/}" '{repositories: [$r], permissions: {checks: "write"}}')" | jq -er .token)
echo "::add-mask::$token"
conclusion=$([[ "$state" == success ]] && echo success || echo failure)
call -X POST -H "Authorization: Bearer $token" "$api/repos/$REPOSITORY/check-runs" \
  -d "$(jq -nc --arg sha "$candidate" --arg c "$conclusion" --arg d "$description" --arg u "$url" \
        '{name: "API gate", head_sha: $sha, status: "completed", conclusion: $c, details_url: $u, output: {title: $d, summary: ("See " + $u)}}')" > /dev/null
echo "Posted the API gate check ($conclusion) on $candidate as the gate's App."
