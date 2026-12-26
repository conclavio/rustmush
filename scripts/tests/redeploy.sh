#!/usr/bin/env bash
# scripts/redeploy.sh against a stub ssh, powershell and curl in a disposable
# repository. Nothing here touches a box. What must hold: no wipe without the
# word, none before both builds are good and the backup is taken, and no good
# end while an instance offers a client of another commit.
set -euo pipefail
HERE="$(cd "$(dirname "$0")/../.." && pwd)"
T="$(mktemp -d)"
trap 'rm -rf "$T"' EXIT
mkdir -p "$T/bin" "$T/packs"
export CALLS="$T/calls" SHA_FILE="$T/sha"

cat > "$T/bin/ssh" <<'S'
#!/usr/bin/env bash
cmd="${*: -1}"
echo "box: $cmd" >> "$CALLS"
sha="$(cat "$SHA_FILE")"
case "$cmd" in
  *"grep '^"*) # the end of a detached run
    mark="${cmd#*\'^}"; mark="${mark%% \'*}"
    case "$mark ${FAIL:-}" in
      "STAGE EXIT servers" | "CUTOVER EXIT cutover") echo "$mark 1" ;;
      *) echo "$mark 0" ;;
    esac ;;
  *"BRINGUP EXIT.*"*) echo "BRINGUP EXIT 0" ;;
  *"rmbak.py backup"*) [ "${FAIL:-}" != backup ] ;;
  "cat /opt/rustmush/"*) echo "$sha" ;;
esac
S
cat > "$T/bin/powershell.exe" <<'S'
#!/usr/bin/env bash
echo "client: $*" >> "$CALLS"
case "$*" in *-DeployTarget*) exit 0 ;; esac
[ "${FAIL:-}" != client ] || exit 1
mkdir -p unity/Builds/Releases
: > "unity/Builds/Releases/RustMUSH_TacSim-windows-x64-$(cut -c1-9 "$SHA_FILE").zip"
S
cat > "$T/bin/curl" <<'S'
#!/usr/bin/env bash
s="$(cut -c1-9 "$SHA_FILE")"; c=$s; m=true
[ "${FAIL:-}" != offer ] || { c=123456789; m=false; }
echo "{\"server_commit\":\"$s\",\"clients\":[{\"filename\":\"RustMUSH_TacSim-windows-x64-$c.zip\",\"exact_match\":$m}]}"
S
chmod +x "$T/bin/"*

git init -q --bare "$T/origin.git"
git init -q "$T/repo"
cd "$T/repo"
git config user.name test
git config user.email test@localhost
git config commit.gpgsign false
mkdir scripts
cp "$HERE/scripts/redeploy.sh" scripts/
printf 'unity/\n' > .gitignore
git add -A
git commit -qm one
git remote add origin "$T/origin.git"
git push -q origin HEAD:main
git fetch -q origin
git rev-parse HEAD > "$SHA_FILE"
: > "$T/key"

run() { # <FAIL> <args...>: the output in $T/out, the status in $rc
  : > "$CALLS"
  rm -rf unity
  local fail="$1"
  shift
  rc=0
  FAIL="$fail" PATH="$T/bin:$PATH" KEY="$T/key" PACKS="$T/packs" POLL=0 \
    bash scripts/redeploy.sh "$@" > "$T/out" 2>&1 || rc=$?
}
bad() { echo "FAILED: $*" >&2; cat "$T/out" "$CALLS" >&2; exit 1; }
nothing_live() { ! grep -Eq 'wipe-cutover.sh|DeployTarget' "$CALLS" || bad "$1: something live was touched"; }
line() { grep -n -- "$1" "$CALLS" | head -1 | cut -d: -f1; }

run "" dev1
[ "$rc" != 0 ] && [ ! -s "$CALLS" ] || bad "it ran without --wipe"
run "" --wipe --dry-run dev1 dev2
[ "$rc" = 0 ] || bad "the dry run failed"
nothing_live "dry run"
! grep -q '^client:\|stage-' "$CALLS" || bad "the dry run built something"

run "" --wipe dev1 dev2
[ "$rc" = 0 ] || bad "a good run failed"
grep -q '^== .* REDEPLOYED dev1 dev2 at ' "$T/out" || bad "no last line"
for n in dev1 dev2; do
  b=$(line "rmbak.py backup $n") c=$(line "wipe-cutover.sh $n --yes") u=$(line "bash /root/redeploy-.*launch-bringup-run.sh $n") d=$(line "DeployTarget")
  [ "$b" -lt "$c" ] && [ "$c" -lt "$u" ] && [ "$u" -lt "$d" ] || bad "$n: the order is not backup, cutover, bring-up, client"
  [ "$(line "stage-build.sh $n")" -lt "$b" ] || bad "$n: the build is not first"
done

for f in client servers; do
  run $f --wipe dev1 dev2
  [ "$rc" != 0 ] || bad "$f: a failed build ended well"
  nothing_live "$f"
  ! grep -q 'rmbak' "$CALLS" || bad "$f: it went on to the backup"
done
run backup --wipe dev1 dev2
[ "$rc" != 0 ] || bad "a failed backup ended well"
nothing_live backup
run cutover --wipe dev1 dev2
[ "$rc" != 0 ] || bad "a failed cutover ended well"
! grep -q 'wipe-cutover.sh dev2\|DeployTarget' "$CALLS" || bad "it went on after a failed cutover"
run offer --wipe dev1
[ "$rc" != 0 ] || bad "a client of another commit was taken for good"

FROM=client run "" --wipe dev1
[ "$rc" = 0 ] || bad "FROM=client failed"
! grep -q 'wipe-cutover.sh\|stage-' "$CALLS" || bad "FROM=client wiped or built"

git commit -q --allow-empty -m two
run "" --wipe dev1
[ "$rc" != 0 ] || bad "it built a client of another commit"
nothing_live "another commit"
echo "redeploy: all good"
