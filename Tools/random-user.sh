#!/usr/bin/env bash
# AgOpenWeb
# Copyright (C) 2024-2026 AgOpenWeb Contributors
# SPDX-License-Identifier: Apache-2.0
#
# random-user.sh <first round> <rounds> [<at once>] [<report folder>]
# The random careless user (Tests/AgOpenWeb.VehicleToolScenarios.Tests, RandomCarelessTests): many rounds side by side.
# A round takes its time on the clock (about a minute and a half) and hardly any processor, but the app's ports are one
# to a computer: each process here gets a network of its own with only a loopback in it, so nothing reaches the
# computer's own network either. Linux, with sudo or as root. Exit code 1 when a round broke a rule.
set -euo pipefail
cd "$(dirname "$0")/.."
FIRST=$1 ROUNDS=$2 AT=${3:-12} OUT=${4:-$PWD/random-user}
[ "$ROUNDS" -ge 1 ] && [ "$AT" -ge 1 ] || { echo "at least one round, and one at once"; exit 2; }
T=Tests/AgOpenWeb.VehicleToolScenarios.Tests
mkdir -p "$OUT"
rm -f "$OUT"/rounds-*.txt "$OUT"/progress-*.txt
dotnet build "$T" -c Release -v q -nologo > "$OUT/build.txt" 2>&1 || { { grep -E "error" "$OUT/build.txt" || tail -20 "$OUT/build.txt"; } | sort -u | head -20; exit 2; }

alone() {   # a command in a network of its own, as the same user (what it needs of the environment told: not every sudo keeps it)
    local keep=() v
    for v in $(compgen -e | grep -E '^(PATH|HOME|USER|LANG|TMPDIR|DOTNET_.*|NUGET_.*|AGOPENWEB_.*)$'); do keep+=("$v=${!v}"); done
    if [ "$(id -u)" = 0 ]; then unshare -n bash -c 'ip link set lo up; exec "$@"' _ "$@"
    else sudo unshare -n bash -c 'ip link set lo up; u=$1 g=$2; shift 2; exec setpriv --reuid="$u" --regid="$g" --init-groups env "$@"' _ "$(id -u)" "$(id -g)" "${keep[@]}" "$@"; fi
}

AT=$((ROUNDS < AT ? ROUNDS : AT))
at=$FIRST
for ((i = 0; i < AT; i++)); do
    n=$((ROUNDS / AT + (i < ROUNDS % AT ? 1 : 0)))
    AGOPENWEB_RANDOM_FIRST=$at AGOPENWEB_RANDOM_ROUNDS=$n AGOPENWEB_RANDOM_REPORT=$OUT \
        alone dotnet test "$T" -c Release --no-build --filter TestCategory=RandomUser > "$OUT/log-$at.txt" 2>&1 &
    at=$((at + n))
    sleep 1
done
wait || true

ended=$(cat "$OUT"/rounds-*.txt 2>/dev/null | grep -c '^Rounds' || true)
played=$(cat "$OUT"/progress-*.txt 2>/dev/null | wc -l || true)
broken=$(cat "$OUT"/progress-*.txt 2>/dev/null | grep -vc 'no rule broken' || true)
echo "$played of $ROUNDS rounds played, from $FIRST on; $broken broke a rule"
cat "$OUT"/rounds-*.txt 2>/dev/null | grep -v '^Rounds' || true
[ "$ended" = "$AT" ] || { echo "$((AT - ended)) of $AT processes did not end"; tail -n 5 "$OUT"/log-*.txt | cut -c1-300 | tail -40; exit 2; }
[ "$broken" = 0 ] && [ "$played" = "$ROUNDS" ]
