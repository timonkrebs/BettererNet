#!/usr/bin/env bash
# Temporary: runs the tests again and again until one hangs, and then shows who waits for whom.
# Usage: hang.sh <minutes> <seconds after which a run takes long> [filter]
set -uo pipefail
dotnet tool install dotnet-stack --tool-path "$RUNNER_TEMP/tools" > /dev/null
log="$RUNNER_TEMP/run.log" end=$((SECONDS + $1 * 60)) run=0
while [ $SECONDS -lt $end ]; do
  run=$((run + 1)) began=$SECONDS shown=
  dotnet test tests/BettererNet.Tests --configuration Release --no-build --blame-hang-timeout 5m --blame-hang-dump-type none \
    --filter "${3:-FullyQualifiedName~BettererNet}" > "$log" 2>&1 &
  test=$!
  while kill -0 $test 2> /dev/null; do
    sleep 2
    if [ -z "$shown" ] && [ $((SECONDS - began)) -gt "$2" ]; then
      shown=yes
      echo "=== run $run takes long, $(date -u)"
      ps -axo pid,ppid,etime,stat,command | grep -E "[d]otnet|[g]it |[b]etterer|[V]BCS" | cut -c1-240
      echo "=== pipes"
      sudo lsof -n -P 2> /dev/null | grep PIPE | grep -E "^(dotnet|git|testhost|VBCS)"
      for host in $(pgrep -f testhost.dll); do
        echo "=== threads of $host"
        "$RUNNER_TEMP/tools/dotnet-stack" report -p "$host" | head -400
      done
    fi
  done
  wait $test; code=$?
  echo "run $run: code $code, $((SECONDS - began)) s, $(grep -E 'Passed!|Failed!|aborted' "$log" | head -1)"
  [ $code = 0 ] || { cat "$log"; exit 1; }
done
