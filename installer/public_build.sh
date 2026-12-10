#!/bin/bash
# Build an unmerged Coworker for Windows change from a Mac, on GitHub's free runners for public repositories.
#
# The public repository mmkontis/coworker-windows mirrors this folder. Its main is not pushed from here: after every
# change on the monorepo's main, scripts/ci/windows-mirror.mjs pushes this folder's history there (local-ci
# --after-merge). This script is for work that is not on main yet: it copies this folder as it is on disk (tracked and
# new files, no docs/ or store/) to a try branch of the mirror, waits for its "Coworker Windows build" run, downloads
# the installer it made, then waits for its "Coworker Windows end-to-end" run.
#
#   installer/public_build.sh try-something   # push to the branch try-something there, wait, download
#   NO_WAIT=1 installer/public_build.sh try-x # push only; prints the runs to watch
#
# Nothing private leaves this Mac: before the push, the copy goes through the mirror's scan (gitleaks, key and signing
# file names, and every URL and email address against scripts/ci/windows-mirror-allow.json); any hit stops it. The
# workflows use no secrets, and the update signature is made here afterwards (installer/sign_update_mac.sh).
set -euo pipefail
APP_DIR=$(cd "$(dirname "$0")/.." && pwd)
REPO="${COWORKER_WINDOWS_PUBLIC_REPO:-mmkontis/coworker-windows}"
BRANCH="${1:-}"
CLONE="${COWORKER_WINDOWS_PUBLIC_CLONE:-$HOME/Library/Caches/coworker-windows-public}"
OUT="${COWORKER_WINDOWS_OUT:-$APP_DIR/installer/release}"
SCAN="$APP_DIR/../../scripts/ci/windows-mirror.mjs"

if [[ -z "$BRANCH" || "$BRANCH" == main || "$BRANCH" == archive/* ]]; then
  echo "Name a try branch (installer/public_build.sh try-something). The mirror's main comes from the monorepo's main:" >&2
  echo "  node scripts/ci/windows-mirror.mjs --push --wait    (from the repository root)" >&2
  exit 2
fi
[[ -f "$SCAN" ]] || { echo "No $SCAN: run this from a HumanlikeAI checkout that has scripts/ci." >&2; exit 2; }

cd "$APP_DIR"
# Tracked files plus new ones that are not ignored, so a build can be tried before it is committed.
FILES=$(mktemp)
trap 'rm -f "$FILES"' EXIT
git ls-files -co --exclude-standard | grep -v -E '^(docs|store)/' > "$FILES"

if [[ ! -d "$CLONE/.git" ]]; then
  rm -rf "$CLONE"; mkdir -p "$(dirname "$CLONE")"
  git clone --quiet "https://github.com/$REPO.git" "$CLONE"
fi
git -C "$CLONE" fetch --quiet origin
git -C "$CLONE" reset --quiet --hard
git -C "$CLONE" clean -qfdx
if git -C "$CLONE" rev-parse --verify --quiet "origin/$BRANCH" >/dev/null; then
  git -C "$CLONE" checkout --quiet -B "$BRANCH" "origin/$BRANCH"
elif git -C "$CLONE" rev-parse --verify --quiet origin/main >/dev/null; then
  git -C "$CLONE" checkout --quiet -B "$BRANCH" origin/main
else
  git -C "$CLONE" checkout --quiet --orphan "$BRANCH" 2>/dev/null || true
fi
# The clone becomes exactly the list above.
find "$CLONE" -mindepth 1 -maxdepth 1 ! -name .git -exec rm -rf {} +
rsync -a --files-from="$FILES" "$APP_DIR/" "$CLONE/"
# The same scan as the mirror's main gets; any hit stops the push.
node "$SCAN" --scan-dir "$CLONE"

VERSION=$(sed -n 's:.*<AppVersion>\(.*\)</AppVersion>.*:\1:p' Coworker.csproj | head -1)
BUILD=$(sed -n 's:.*<AppBuild>\(.*\)</AppBuild>.*:\1:p' Coworker.csproj | head -1)
SOURCE=$(git rev-parse --short HEAD)
[[ -z "$(git status --porcelain -- .)" ]] || SOURCE="$SOURCE plus local changes"
git -C "$CLONE" add -A
if git -C "$CLONE" diff --cached --quiet; then
  echo "Nothing changed since the last push to $REPO ($BRANCH)."
else
  # The mirror's public identity (the GitHub account's noreply address), never this Mac's git email.
  git -C "$CLONE" -c user.name=mmkontis -c user.email=62627486+mmkontis@users.noreply.github.com commit --quiet \
    -m "Coworker for Windows $VERSION (build $BUILD)" -m "Source: HumanlikeAI $SOURCE" \
    -m "Co-Authored-By: Claude <noreply@anthropic.com>"
  git -C "$CLONE" push --quiet origin "$BRANCH"
fi
SHA=$(git -C "$CLONE" rev-parse HEAD)
echo "Pushed $SHA to https://github.com/$REPO/tree/$BRANCH"

# The run of one workflow for this commit (two workflows run on each push). It appears a few seconds after the push.
run_for() {
  local workflow=$1 tries=$2 id=""
  for _ in $(seq 1 "$tries"); do
    id=$(gh run list --repo "$REPO" --commit "$SHA" --workflow "$workflow" --json databaseId -q '.[0].databaseId' 2>/dev/null || true)
    [[ -n "$id" ]] && break
    sleep 4
  done
  echo "$id"
}
RUN=$(run_for build.yml 30)
[[ -n "$RUN" ]] || { echo "No build run started for $SHA. Look at https://github.com/$REPO/actions" >&2; exit 1; }
echo "Build run: https://github.com/$REPO/actions/runs/$RUN"
E2E_RUN=$(run_for e2e.yml 10)
if [[ -n "$E2E_RUN" ]]; then echo "End-to-end run: https://github.com/$REPO/actions/runs/$E2E_RUN"; fi
[[ "${NO_WAIT:-0}" == 1 ]] && exit 0

if ! gh run watch "$RUN" --repo "$REPO" --exit-status --interval 20 >/dev/null; then
  gh run view "$RUN" --repo "$REPO" --log-failed | tail -80
  echo "The build failed: https://github.com/$REPO/actions/runs/$RUN" >&2; exit 1
fi
mkdir -p "$OUT"
rm -f "$OUT"/Coworker-*-win-x64.exe "$OUT"/Coworker-*-win-x64.exe.sha256
gh run download "$RUN" --repo "$REPO" --name coworker-windows-installer --dir "$OUT"
# The runner writes the .sha256 with a Windows line ending, which shasum would read as part of the file name.
( cd "$OUT" && cat Coworker-*-win-x64.exe.sha256 | tr -d '\r' | shasum -a 256 -c - )
ls -lh "$OUT"/Coworker-*-win-x64.exe

if [[ -n "$E2E_RUN" ]]; then
  if ! gh run watch "$E2E_RUN" --repo "$REPO" --exit-status --interval 20 >/dev/null; then
    gh run view "$E2E_RUN" --repo "$REPO" --log-failed | tail -80
    echo "The end-to-end test failed: https://github.com/$REPO/actions/runs/$E2E_RUN" >&2; exit 1
  fi
  echo "End-to-end test passed: https://github.com/$REPO/actions/runs/$E2E_RUN"
fi
