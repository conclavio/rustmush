#!/usr/bin/env bash
# redeploy.sh: WIPE instances on the game box and put a new commit on them, the
# servers and the Unity client together. Run it on the Windows machine that has
# the Unity editor and the bought model packs, from Git Bash. The steps on the
# box, and why they come in this order: deploy/README.md, "Wipe and redeploy".
#
#   scripts/redeploy.sh --wipe [--dry-run] <instance> [<instance> ...]
#
# It DESTROYS the worlds of the named instances, so it is run only on the
# owner's word, each time. In order:
#   1. check: this checkout stands at the commit, the box answers, and it says
#      what runs there and which accounts its worlds hold;
#   2. build, with nothing live touched: the servers on the box, and the client
#      here (its tests, the pack import when the importer changed, a strict
#      build). A failure of either stops the run before anything is cut over;
#   3. for each instance: a full backup, the wipe and cutover, and the start of
#      the bring-up;
#   4. the client goes up to the box, where the login page offers it;
#   5. wait for each bring-up to end, and check that each instance runs the
#      commit and offers a client of the same commit.
#
# Settings, by environment:
#   COMMIT    what to deploy (default: origin/main)
#   BOX       default root@conclav.io, and BOX_PORT, default 2222
#   KEY       the SSH key (default: hostinger in the main checkout)
#   PACKS     the folder of the bought packs (default: $TACSIM_3D_ASSETS)
#   JOBS      cargo jobs for each instance on the box (default 4)
#   SITE      %s is the instance (default https://%s.conclav.io)
#   CLIENTS   the download folder on the box (default /opt/rustmush/clients)
#   FROM      take a stopped run up again: `cutover` skips step 2, `client`
#             also skips step 3 and wipes nothing, `verify` only runs step 5.
set -euo pipefail

die() { echo "redeploy: $*" >&2; exit 1; }
say() { echo; echo "== $(date -u +%FT%TZ) $*"; }

WIPE=0 DRY=0 NAMES=()
for a in "$@"; do
  case "$a" in
    --wipe) WIPE=1 ;;
    --dry-run) DRY=1 ;;
    -*) die "unknown option $a" ;;
    *) [[ "$a" =~ ^[a-z][a-z0-9]*$ ]] || die "not an instance name: $a"; NAMES+=("$a") ;;
  esac
done
[ "${#NAMES[@]}" -ge 1 ] || die "usage: scripts/redeploy.sh --wipe [--dry-run] <instance> [<instance> ...]"
FROM=${FROM:-check}
case "$FROM" in
  check) STEP=1 ;; cutover) STEP=3 ;; client) STEP=4 ;; verify) STEP=5 ;;
  *) die "FROM is check, cutover, client or verify" ;;
esac
[ "$WIPE" = 1 ] || die "this destroys the worlds of: ${NAMES[*]}. Say --wipe if that is meant"

cd "$(dirname "$0")/.."
BOX=${BOX:-root@conclav.io}
BOX_PORT=${BOX_PORT:-2222}
KEY=${KEY:-$(dirname "$(git rev-parse --path-format=absolute --git-common-dir)")/hostinger}
PACKS=${PACKS:-${TACSIM_3D_ASSETS:-}}
JOBS=${JOBS:-4}
SITE=${SITE:-https://%s.conclav.io}
CLIENTS=${CLIENTS:-/opt/rustmush/clients}
POLL=${POLL:-20}
[ -f "$KEY" ] || die "no SSH key at $KEY (set KEY)"

box() { ssh -p "$BOX_PORT" -i "$KEY" -o BatchMode=yes -o ConnectTimeout=20 -o ServerAliveInterval=30 "$BOX" "$@" < /dev/null; }
site() { # shellcheck disable=SC2059
  printf "$SITE" "$1"; }
winpath() { if command -v cygpath > /dev/null; then cygpath -w "$1"; else echo "$1"; fi; }
client() {
  powershell.exe -NoProfile -ExecutionPolicy Bypass -File "$(winpath scripts/release-unity-client.ps1)" "$@" < /dev/null
}

# Start a command on the box that outlives this connection. Its log ends with
# the line `<mark> <status>`.
start_on_box() { # <log> <mark> <command>
  box "rm -f $1; setsid nohup bash -c '$3; echo \"$2 \$?\"' > $1 2>&1 < /dev/null &"
}
# Wait for that line. A lost connection is asked again, not taken for an end.
wait_on_box() { # <log> <mark> <tries>
  local i line
  for ((i = 0; i < $3; i++)); do
    line="$(box "grep '^$2 ' $1 | tail -1" 2> /dev/null || true)"
    if [ -n "$line" ]; then
      [ "$line" = "$2 0" ] && return 0
      echo "redeploy: $1 on the box ends with '$line':" >&2
      box "tail -30 $1" >&2 || true
      return 1
    fi
    sleep "$POLL"
  done
  echo "redeploy: no end of $1 on the box after $(($3 * POLL)) s" >&2
  return 1
}

say "check"
git fetch -q origin
SHA="$(git rev-parse --verify --quiet "${COMMIT:-origin/main}^{commit}")" || die "no commit ${COMMIT:-origin/main}"
S8=${SHA:0:8}
[ -n "$(git branch -r --contains "$SHA")" ] || die "$S8 is not on GitHub, and the box builds from there"
[ "$(git rev-parse HEAD)" = "$SHA" ] || die "the client is built from this checkout, and it is not at $S8: git switch --detach $S8"
# The pack import rewrites a few tracked files of the Unity project (its
# animations, settings and scene list). Any other change would go into the
# client and into no commit.
odd="$(git status --porcelain --untracked-files=no | grep -vE ' unity/(Assets/_TacSim/(Generated|Settings)|ProjectSettings)/' || true)"
[ -z "$odd" ] || die "this checkout has changes of its own:"$'\n'"$odd"
[ "$STEP" -gt 2 ] || [ -d "$PACKS" ] || die "no folder of model packs at '${PACKS}' (set PACKS)"
echo "commit: $(git log -1 --format='%h %s' "$SHA")"
for n in "${NAMES[@]}"; do
  echo "$n runs $(box "cut -c1-9 /opt/rustmush/$n/build/.source-commit"); accounts: $(box "redis-cli -s /run/redis-${n}mush/redis.sock --scan --pattern 'account:*' | cut -d: -f2 | sort | tr '\n' ' '")"
done
box "df -h /opt | tail -1"
if [ "$DRY" = 1 ]; then echo "dry run: nothing was built and nothing was changed"; exit 0; fi

mkdir -p unity/Logs
CLIENT_LOG=unity/Logs/redeploy-client-$S8.log
R=/root/redeploy-$S8

if [ "$STEP" -le 2 ]; then
  say "build: the servers on the box, the client here (log $CLIENT_LOG)"
  client -PackFolder "$(winpath "$PACKS")" > "$CLIENT_LOG" 2>&1 &
  CLIENT_PID=$!
  servers() {
    start_on_box "/root/source-$S8.log" "SOURCE EXIT" "COMMIT=$SHA JOBS=$JOBS bash /opt/rustmush/${NAMES[0]}/build/deploy/redeploy/stage-source.sh ${NAMES[*]}" || return 1
    wait_on_box "/root/source-$S8.log" "SOURCE EXIT" 180 || return 1
    box "mkdir -p $R && tar -xf /root/${NAMES[0]}-tree-$S8.tar -C $R --strip-components=2 deploy/redeploy" || return 1
    local n bad=0
    for n in "${NAMES[@]}"; do
      start_on_box "/root/$n-stage-$S8.log" "STAGE EXIT" "COMMIT=$S8 JOBS=$JOBS bash $R/stage-build.sh $n" || return 1
    done
    for n in "${NAMES[@]}"; do wait_on_box "/root/$n-stage-$S8.log" "STAGE EXIT" 540 || bad=1; done
    return $bad
  }
  bad=0
  if servers; then echo "the servers are built"; else bad=1; echo "redeploy: the servers did NOT build" >&2; fi
  if wait "$CLIENT_PID"; then echo "the client is built"; else bad=1; tail -40 "$CLIENT_LOG" >&2; echo "redeploy: the client did NOT build" >&2; fi
  [ "$bad" = 0 ] || die "stopped before the cutover: nothing live has changed"
fi

if [ "$STEP" -le 3 ]; then
  [ -f "unity/Builds/Releases/RustMUSH_TacSim-windows-x64-${SHA:0:9}.zip" ] || die "no built client of $S8 here: nothing live has changed"
  for n in "${NAMES[@]}"; do
    say "$n: backup, wipe and cutover"
    box "python3 /opt/rustmush/$n/build/deploy/backup/rmbak.py backup $n" || die "$n: the backup failed; $n is as it was"
    start_on_box "/root/$n-cutover-$S8.log" "CUTOVER EXIT" "COMMIT=$S8 bash $R/wipe-cutover.sh $n --yes"
    wait_on_box "/root/$n-cutover-$S8.log" "CUTOVER EXIT" 60 || die "$n: the cutover failed; read /root/$n-cutover-$S8.log on the box"
    box "tail -25 /root/$n-cutover-$S8.log"
    box "setsid nohup bash $R/launch-bringup-run.sh $n > /root/$n-bringup-$S8.log 2>&1 < /dev/null &"
  done
fi

if [ "$STEP" -le 4 ]; then
  say "the client goes up to $CLIENTS"
  client -SkipTests -SkipBuild -DeployTarget "$BOX:$CLIENTS" -SshPort "$BOX_PORT" -IdentityFile "$(winpath "$KEY")"
fi

say "wait for the bring-ups, then check what each instance runs and offers"
bad=0
for n in "${NAMES[@]}"; do
  ok=0
  for ((i = 0; i < 540; i++)); do
    end="$(box "grep -o 'BRINGUP EXIT.*' /root/$n-bringup-$S8.log | tail -1" 2> /dev/null || true)"
    [ -z "$end" ] || break
    sleep "$POLL"
  done
  [ "$end" = "BRINGUP EXIT 0" ] || { bad=1; echo "$n: the bring-up says '${end:-nothing yet}'; read /root/$n-bringup-$S8.log on the box" >&2; }
  runs="$(box "cat /opt/rustmush/$n/build/.source-commit")"
  offer="$(curl -fsS --max-time 20 "$(site "$n")/api/client-downloads" | tr -d ' \n' || true)"
  case "$offer" in *"\"server_commit\":\"${SHA:0:9}\""*"-${SHA:0:9}.zip\""*'"exact_match":true'*) ok=1 ;; esac
  if [ "$runs" = "$SHA" ] && [ "$ok" = 1 ]; then
    echo "$n: runs $S8 and offers the client of $S8"
  else
    bad=1; echo "$n: runs ${runs:0:8}, wanted $S8; it offers: ${offer:-no answer}" >&2
  fi
done
[ "$bad" = 0 ] || die "NOT everything is as it should be (above)"
say "REDEPLOYED ${NAMES[*]} at $S8, with the client"
