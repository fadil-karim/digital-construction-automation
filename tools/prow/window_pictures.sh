#!/usr/bin/env bash
# Fetch the pictures of the PRoW Bridge window that a branch build took
# (job "window" of the build workflow, tools\pictures.ps1) out of the job's
# log. For a development environment that can read a job's log through the
# GitHub API but cannot download a run's artifacts.
#
#   tools/prow/window_pictures.sh <folder> [commit]     commit: default HEAD
#
# Needs the gh CLI, signed in. Prints the state of the job; exit code 0 once
# the pictures are in the folder, 2 while the job has not finished.
set -eu
out=${1:?usage: tools/prow/window_pictures.sh <folder> [commit]}
cd "$(dirname "$0")/../.."
sha=$(git rev-parse "${2:-HEAD}")
repo=$(git remote get-url origin | sed -E 's#(\.git)?$##; s#^.*[:/]([^/]+/[^/]+)$#\1#')
run=$(gh api "repos/$repo/actions/runs?head_sha=$sha&per_page=20" \
        --jq '[.workflow_runs[] | select(.name == "build")] | sort_by(.run_attempt) | last | .id // empty')
if [ -z "$run" ]; then echo "no build run for $sha yet"; exit 2; fi
job=$(gh api "repos/$repo/actions/runs/$run/jobs?per_page=50" \
        --jq '.jobs[] | select(.name == "window") | "\(.id) \(.status) \(.conclusion // "-")"')
if [ -z "$job" ]; then echo "run $run has no window job (yet)"; exit 2; fi
set -- $job
echo "run $run, job $1: $2 $3"
[ "$2" = "completed" ] || exit 2
mkdir -p "$out"
log="$out/window-job.log"
gh api "repos/$repo/actions/jobs/$1/logs" > "$log"
python3 -I - "$log" "$out" <<'PY'
import base64, re, sys
log, out = sys.argv[1], sys.argv[2]
name, size, parts, made = None, 0, [], 0
for line in open(log, encoding="utf-8", errors="replace"):
    text = re.sub(r"^\S+Z ", "", line.rstrip("\r\n"))          # the log's own time stamp
    m = re.match(r"PICTURE-BEGIN (\S+) (\d+)$", text)
    if m:
        name, size, parts = m.group(1), int(m.group(2)), []
        continue
    if name and text == "PICTURE-END " + name:
        data = base64.b64decode("".join(parts))
        if len(data) != size:
            print("%s: %d bytes in the log, %d expected" % (name, len(data), size))
        else:
            open(out + "/" + name.replace("/", "_"), "wb").write(data)
            made += 1
            print(out + "/" + name)
        name = None
        continue
    if name and re.match(r"^[A-Za-z0-9+/=]+$", text):
        parts.append(text)
print("%d pictures" % made)
sys.exit(0 if made else 1)
PY
