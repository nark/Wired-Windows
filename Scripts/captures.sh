#!/bin/bash
# Makes the pictures of the windows on GitHub and fetches them: captures.sh <new folder> [branch, main by default]
# Needs gh, signed in with the right to start a workflow of nark/Wired-Windows.
set -eu
folder=${1:?usage: captures.sh <new folder> [branch]}; branch=${2:-main}; repository=nark/Wired-Windows
[ ! -e "$folder" ] || { echo "$folder exists already"; exit 1; }
latest() { gh run list -R "$repository" -w captures.yml -e workflow_dispatch -L 1 --json databaseId -q '.[0].databaseId // 0'; }
before=$(latest)
gh workflow run captures.yml -R "$repository" --ref "$branch"
for _ in $(seq 30); do sleep 3; run=$(latest); [ "$run" != "$before" ] && break; done
[ "$run" != "$before" ] || { echo "the run did not start"; exit 1; }
gh run watch "$run" -R "$repository" --interval 15 --exit-status > /dev/null || { echo "run $run failed: gh run view $run -R $repository --log-failed"; failed=1; }
gh run download "$run" -R "$repository" -n captures -D "$folder"
echo "run $run: $(find "$folder" -name '*.png' | wc -l | tr -d ' ') pictures in $folder"
exit "${failed:-0}"
