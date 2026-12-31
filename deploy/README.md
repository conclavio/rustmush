# Deploying rustmush

Instances are named and isolated so several can run on one box (dev1, dev2, …).
Each instance `<name>` gets:

- systemd services `<name>mush.service` + `redis-<name>mush.service`
- working tree `/opt/rustmush/<name>` (build under `.../build`)
- its own Redis, on a **Unix socket only** (`port 0`; dev1 =
  `/run/redis-dev1mush/redis.sock`, so `redis-cli -s /run/redis-dev1mush/redis.sock`;
  the TCP port 6788 dev1 had before 2026-11-22 is gone)
- its own SSH port (dev1 = **6789**), bound to the box's **external IPv4 only**
  (not `0.0.0.0`, not the tailscale address)
- its own web port (dev1 = **6790**), bound to **loopback** behind Caddy, which
  terminates TLS for `dev1.conclav.io` on 443 (see *Behind Caddy* below); an
  instance without a proxy binds it on the external IPv4 with native TLS instead

The reference instance is **dev1** ([`dev1/`](dev1/)) — ports **6789/6790**, Redis
on `/run/redis-dev1mush/redis.sock`.
The unused dev2 deployment lane has been removed. A second testing instance can
be provisioned from the shared template with its own data directory, Redis,
ports, unit and IPC socket; no live instance is changed by this repository edit.

## A new instance: render the template
A new instance renders [`instance/mushd.toml.tmpl`](instance/mushd.toml.tmpl)
instead. It carries every section with a real value, and it is parameterised by
an `instance.env` of plain `KEY=value` lines — copy
[`instance/instance.env.example`](instance/instance.env.example), edit it, and
render:

```bash
cp deploy/instance/instance.env.example instance.env && $EDITOR instance.env
bash deploy/instance/render.sh instance.env deploy/instance/mushd.toml.tmpl mushd.toml \
  target/release/mushd            # or mush-gateway + mush-server, for the split
```

[`instance/render.sh`](instance/render.sh) is the ONE render, and both deploy
scripts and CI's provisioning job call it. It is a `sed` and nothing more:

```bash
while IFS='=' read -r k v; do
  case "$k" in ''|'#'*) continue;; esac
  printf 's|__%s__|%s|g\n' "$k" "$v"
done < instance.env > render.sed
sed -f render.sed deploy/instance/mushd.toml.tmpl > mushd.toml
grep -n '^[^#]*__' mushd.toml && { echo 'INCOMPLETE instance.env'; exit 1; }
```

The loop READS `instance.env`; it does not `source` it. Values are sed
replacements rather than shell words, so `INSTANCE_TITLE=rustmush dev3 (oWoD)`
is a good line here and a syntax error to `.` — do not be tempted by
`set -a; . ./instance.env`, which aborts on that line, leaves every key after
it unset, and renders a config with empty ports and an empty start room. The
completeness `grep` skips comment lines (`^[^#]*`) because the template's own
header spells the mechanism out with `__KEY__` tokens; that is exactly the rule
the test applies, so the shell and the test cannot disagree about what a
complete render is.

Three `instance.env` keys are not `__TOKEN__`s, because each decides whether a
commented line of the template is rendered live, and a token can only fill a
line that is already there. `render.sh` reads them itself (the first two since
doc 44 cut MW.1):

- `MINDS_LAUNCH` is `on` or `off` (empty is off; anything else refuses the
  render). On, **and with the box's launch document at `<DATA_DIR>/launch.json`**,
  the `[tacsim.minds]` header and `launch_path = "<DATA_DIR>/launch.json"` are
  rendered live. On with no document, or off, the line stays the template's
  comment, so a deploy onto a fresh or wiped store boots without the launch
  whatever the switch says. No state renders an empty path.
- `REGISTRY_PULSE_MS`, when it is not empty, renders the header and
  `registry_pulse_ms = <value>` live. dev1 and dev2 set 50, so a Registry
  rating takes minutes; empty is the server's 1,000 (about three hours).
- `SURFACE_TRIAL_SITE`, when it is not empty, renders
  `trial_site = "<value>"` live under `[tacsim.surface]`: the lode test
  (`docs/ops.md`, "The trial at Ahuna Flank"). dev1 sets `ahuna_port`.
  Anything but a port entry (`a-z`, `0-9`, `_`) refuses the render.

With `MINDS_LAUNCH` off and the other two empty or absent the render is the plain
substitution above, byte for byte (`scripts/tests/render-launch.sh` holds it
against the shipped template, and `shipped_configs.rs` applies the same rule).
See *Named launch and the player market* below for what turns the launch on.

Every argument after the output path names a binary whose own `--check-config`
is run over the render — `mushd` for the all-in-one, `mush-gateway` **and**
`mush-server` for the split. Nothing is installed until all of them pass: the
render lands on `<out>.new` and is moved into place only when it is complete
and preflighted, so a redeploy with a broken `instance.env` leaves the live
config alone and starts nothing. A binary that is named but not built fails the
render the same way (every deploy script builds first); to render with no
preflight, name no binary.

Ship **both** files to the box and keep them together —
`/opt/rustmush/<name>/mushd.toml` beside `/opt/rustmush/<name>/instance.env`.
`git archive HEAD` carries the template, never your edited `instance.env`, so
the edited one is `scp`'d up alongside the config it produced; it is the input
a re-render reads, and the file `scripts/reset-instance.sh` below is pointed at.
(dev1 is the exception that proves the rule: its `instance.env` **is**
committed, because it holds no secret and its one box-specific value —
`EXTERNAL_IP=auto` — is resolved by its deploy script when it writes the
installed copy.)

`START_ROOM` / `START_ROOM_UNAPPROVED` name object ids that must EXIST in the
world you boot. A fresh store seeds only Limbo `#0` and God `#1`, so `#2`/`#3`
are the ids the instance's own seed — the rooms you dig before opening — will
take, not rooms you get for free. Check them after first boot (`look #2`,
`examine #3` as God) before letting anyone connect; WS25-S5 is where the seed
grows those rooms itself. A box that wants **no** gate at all renders `0` for
both instead, with `CHARGEN_REQUIRED=false`: that is
`mush_core::OnboardingConfig`'s documented all-default no-op, and it is the
right answer on a box with no approval staff whose starter area hangs straight
off Limbo (`#0` has the `ooc` exit into the OOC Area, and the Welcome Hall has
the door into the Simulator Lobby). dev1 is that box.

`crates/mush-config/tests/shipped_configs.rs` renders every shipped
`instance.env` on every build and asserts the sections are all there,
`[ipc].listen` cannot be the store's port, each box's `[log].format` is the one
it chose, each box's onboarding is the shape it chose, the rendered `[ssh]` and
`[web]` listeners parse as addresses, and `mushd.toml.example` declares the same
section set — so the shipped example and the shipped deployments cannot drift
apart.

Be precise about which gate holds dev1's `EXTERNAL_IP=auto`, because it is not
that test. The test renders the way the DEPLOY does, marker already resolved to
a documentation address, and then asserts no *other* value is the literal
marker; what keeps the real box honest is the deploy script's
`grep -q "^EXTERNAL_IP=$EXT_IP$"` over the file it just wrote (a committed env
with no `EXTERNAL_IP=` line is a FATAL there, not a silent pass-through) and
`render.sh`'s own refusal of a live `auto` in anything it rendered — which is
the one that catches a hand re-render from the committed file, where no deploy
script and no test is in the loop.

Pick fresh ports per instance, and rename the units (`<name>mush.service`,
`redis-<name>mush.service`) from `dev1/`'s.

Each instance can run one of **two ways**:

- **all-in-one `mushd`** (the default; what `dev1/`'s own
  `deploy.sh` still installs if you choose it) — one process serving SSH + the
  web client; a deploy = `systemctl restart`, which drops connections briefly.
- **split, hot-restartable** ([`dev1-split/`](dev1-split/), M16c/M16d — and what
  dev1 actually runs) — a
  `mush-gateway` owns the SSH **and web** connections and dials a
  `mush-server` that is its own systemd unit (doc 33 GG.1); a deploy =
  `systemctl restart <inst>mush-server`, which restarts only the server while
  the gateway **holds every SSH AND web connection** (players resume
  mid-scene). As of M16d the gateway serves the web client (HTTPS) itself,
  and WS connections survive the hot restart just like SSH — so the split is now
  a full drop-in for the all-in-one, web included. Build the gateway with
  `--features tls` for HTTPS. See [`dev1-split/README.md`](dev1-split/README.md)
  and `docs/ops.md` → "Hot-restart (split) deployment".

Each new external port must be opened in **BOTH** ufw (`ufw allow <port>/tcp`, done by
this deploy) **and** the Hostinger network ACL (done in the Hostinger panel — ufw alone
is not enough for external reachability). Since the boxes went behind Caddy the
web port is **not** an external port: it is bound on loopback and only Caddy's
443 is public (*Behind Caddy*, below).

## First deploy of dev1 (from the dev box, over SSH)

The dev box is Windows with no git remote; ship the committed tree + the
locally-built web bundle, build the release binary on the VPS, then configure.

**dev1 runs the SPLIT shape**, so the walkthrough that matches the box as it
stands is [`dev1-split/README.md`](dev1-split/README.md) — two binaries, one
`dev1mush-gateway` unit, and a redeploy that holds connections. The all-in-one
recipe below is the same instance run the other way; both render the same
`mushd.toml` from the same `dev1/instance.env`, and you run one or the other,
never both.

```bash
VPS=root@conclav.io ; KEY=./hostinger
# Admin sshd listens on 2222 since 2026-10-31 (port 22 is sshdoorway's): every
# ssh below is `ssh -p 2222`, every scp `scp -P 2222`.
# 1. Toolchain (Rust; git+openssl already present, Node NOT needed — we ship dist)
ssh -i $KEY $VPS 'command -v cargo || (curl --proto =https --tlsv1.2 -sSf https://sh.rustup.rs | sh -s -- -y && . ~/.cargo/env)'
# 2. Ship the committed source (tracked files only — no target/, no .env)
ssh -i $KEY $VPS 'mkdir -p /opt/rustmush/dev1/build'
git archive HEAD | ssh -i $KEY $VPS 'tar -x -C /opt/rustmush/dev1/build'
# 3. Ship the locally-built SPA (web/dist is gitignored; the release build embeds it)
npm --prefix web run build
tar -c -C web dist | ssh -i $KEY $VPS 'tar -x -C /opt/rustmush/dev1/build/web'
# 4. Build the release binary WITH native TLS
ssh -i $KEY $VPS 'cd /opt/rustmush/dev1/build && ~/.cargo/bin/cargo build --release -p mushd --features tls'
# 5. Ship the LLM keys as the systemd EnvironmentFile (root:root 600)
scp -i $KEY .env $VPS:/opt/rustmush/dev1/dev1.env
# 6. Configure + start (creates user/dirs/redis/cert, resolves external IP, wires systemd)
ssh -i $KEY $VPS 'bash /opt/rustmush/dev1/build/deploy/dev1/deploy.sh'
```

## Redeploy (new commit)

**dev1 runs the split**, so this is the split's redeploy — two binaries, and
`deploy/dev1-split/deploy.sh` rather than a bare `systemctl`:

```bash
git archive HEAD | ssh -i $KEY $VPS 'tar -x -C /opt/rustmush/dev1/build'
npm --prefix web run build && tar -c -C web dist | ssh -i $KEY $VPS 'tar -x -C /opt/rustmush/dev1/build/web'
ssh -i $KEY $VPS 'cd /opt/rustmush/dev1/build && ~/.cargo/bin/cargo build --release -p mush-gateway --features tls && ~/.cargo/bin/cargo build --release -p mush-server'
ssh -i $KEY $VPS 'bash /opt/rustmush/dev1/build/deploy/dev1-split/deploy.sh'
```

The SPA line is **not** optional: `web/dist` is git-ignored, so the archive
never carries it, and `crates/mush-net-web/build.rs` embeds whatever is on disk
and errors only when `index.html` is missing entirely. Since 16b cut Q.5
`deploy.sh` refuses to start or reload anything when the shipped bundle is
missing or its `web/dist/.commit` differs from the source commit, and names the npm command — the bundle can be
built on the box (`cd …/build/web && npm ci && npm run build`, Node 22) or
shipped as above.

Since doc 21 cut G.3b `npm run build` first builds the cockpit picture's
WebAssembly module (`web/scripts/build-wasm.mjs`, `crates/mush-pixel-wasm`),
which needs the Rust toolchain's `wasm32-unknown-unknown` target wherever the
bundle is built: `rustup target add wasm32-unknown-unknown` once (no
wasm-bindgen, nothing else). Shipping the bundle as above keeps the box free of
both Node and that target; building it on the box needs both.

A commit that moved the **gateway half** — `web/`, `mush-gateway`,
`mush-net-*`, `mush-session`, `mush-ansi`, `mush-proto`, `mush-ipc` — needs a
gateway restart, because the deploy restarts only the server unit and the
gateway process would keep running the old binary. Set `GATEWAY_RESTART=1` on
the deploy line (`ssh … 'GATEWAY_RESTART=1 bash …/deploy/dev1-split/deploy.sh'`)
and connections drop once. Everything else stays a server restart
([`dev1-split/README.md`](dev1-split/README.md) has the table). 16b cut AC.1 —
the split's world task holding the LLM service, so a squad's commander asks its
provider on the split as it did on the all-in-one (16c `B-82`) — is a
`mush-server` change and one of the `reload` cases; the one file it adds under
`crates/mush-gateway` is a test the gateway binary never compiles, so the table's
`crates/mush-gateway` row does not apply to it. It turns on every LLM-backed
effect the split used to drop or refuse, not only deliberation: the OOC area's
NPCs (Sharon in the Welcome Hall, where `ooc` lands everyone, and Aaron on the
bus) answer and summarise through the provider, and staff `@gen` and
`@weather/generate` call it too. From that deploy all of them spend inside the
template's one shared `[llm.budgets] global` cap, and only `worldgen_room` and
`npc_dialogue_major` have a per-feature cap of their own.

**What a full restart does to a web player.** Every SSH and web connection
drops once, and every in-progress *session* — the attach, the scrollback ring,
the resume point — is gone with the gateway's memory. Signing in is a different
thing and survives: web tokens are store rows (`token:{hash}`, 7-day sliding
TTL) in this instance's Redis, so an open tab reconnects on its own backoff and
lands back in the game without a password. Players are asked to sign in again
only when the **store** loses the token — `scripts/reset-instance.sh` (it
`FLUSHDB`s), `@newpassword`, an explicit logout, or the TTL running out. Redis
being *briefly unreachable* is not one of those: the gateway answers "cannot
check right now" (HTTP 503 on the upgrade), which a tab waits out with its
token intact, rather than "your session has ended", which would have made every
open tab throw away a valid credential over a few seconds of store trouble.

That combination is a trap worth knowing about on a box running a gateway
older than 2026-09-20: a tab reconnecting with a token the store no longer
holds was refused with an HTTP 401 that a browser cannot distinguish from a
dropped network, so it retried, and five refusals inside the backoff's first
fifteen seconds tempbanned the address — **out of SSH as well**, for fifteen
minutes, with `ssh -p 6789 play@…` answering a password prompt that could
never succeed. Since that date a refused token is answered with a WebSocket
close the client understands (it drops the token and shows the login form),
refused tokens are counted apart from passwords and can no longer ban
anything, and a blocked address is told in words how long is left. If you meet
the old behaviour on an un-updated box: wait fifteen minutes, or restart the
gateway (the tempban is gateway memory and does not survive it).

The deploy script is the redeploy because the config is rendered: it re-resolves
the external IP, rewrites `instance.env`, **re-renders `mushd.toml`** from the
shipped template and preflights it with both halves before it touches the unit,
then restarts the server unit under the running gateway — the hot restart that
holds every SSH and web connection. `systemctl restart dev1mush-server` on its
own is the faster form when nothing in the config or the template moved
([`dev1-split/README.md`](dev1-split/README.md)). The IC clock is the instance
env's too (`IC_RATIO` and `IC_EPOCH` render `[game].ic_ratio` and `ic_epoch`,
16b cut AC.2), so a hand edit of the rendered `mushd.toml` does not survive a
deploy — change the env. On dev1 that is the committed
[`dev1/instance.env`](dev1/instance.env), not the installed
`/opt/rustmush/dev1/instance.env`: the deploy rewrites the installed copy from
the committed one every time, so an edit made on the box is reverted the same
way. The world timeline is seeded from those two only on an empty store, and
`scripts/reset-instance.sh` restarts on the rendered `mushd.toml` it finds
without re-rendering, so to change the clock of a world you are about to wipe:
edit the env, run the deploy (which re-renders), THEN wipe.

Do **not** reach for `systemctl restart dev1mush` here. That is the ALL-IN-ONE
unit, which the split deploy disabled but left installed: starting it puts a
second process on 6789/6790 that the gateway already holds, so it fails to bind
and `Restart=on-failure` loops it every five seconds — and, because no deploy
script ran, the config it would have run on was never re-rendered. On a box
running the all-in-one instead (the single-process shape), the equivalent line is
`cargo build --release -p mushd --features tls && bash …/deploy/dev1/deploy.sh`,
which likewise re-renders before it restarts.

## Behind Caddy: the web client on loopback

Since 2026-10-31 the box runs **Caddy** on 80/443 ([`caddy/Caddyfile`](caddy/Caddyfile)
is the source of truth for `/etc/caddy/Caddyfile`): `dev1.conclav.io` and
`dev2.conclav.io` terminate TLS there and are proxied as **plain HTTP** to each
gateway's web listener on **loopback**. The instance envs carry that shape as
three keys, and the template renders them into the `[web]` table:

| `instance.env` | renders | dev1 / dev2 | a box that terminates TLS itself |
|---|---|---|---|
| `WEB_BIND` | `[web].listen = "<WEB_BIND>:<WEB_PORT>"` | `127.0.0.1` | the external IPv4 (= `EXTERNAL_IP`) |
| `WEB_TLS` | the whole `tls = { cert = …, key = … }` line, **or a `# comment`** that leaves the key out | `# no native tls: …` | `tls = { cert = "/opt/rustmush/<n>/tls/cert.pem", key = "…/key.pem" }` |
| `WEB_TRUSTED_PROXIES` | `[web].trusted_proxies = <array>` | `["127.0.0.1"]` | `[]` |

`WEB_TRUSTED_PROXIES` is what makes the proxy safe to sit behind: with it empty
every web client is `127.0.0.1` to the IP guard, so **one address carries every
ban and every `/api/auth/*` rate-limit bucket** — five wrong passwords from
anyone tempban the whole web client for everyone. With Caddy listed, the
gateway reads the client from `X-Forwarded-For`, and only when the direct peer
IS Caddy (`crates/mush-net-web/src/ip.rs`; the rate limiter keys the same way).
Never list an address that is not the proxy's own, and never trust a header on
a listener that is reachable from outside: a listed peer is believed about who
the client is. `mush-gateway --check-config` and `mushd --check-config` refuse a
`[web]` table that does not deserialize (a malformed `trusted_proxies`, say), so
a typo in the env stops `render.sh` before anything is installed;
`crates/mush-config/tests/shipped_configs.rs` holds each box to the shape it
chose (loopback ⇔ no `tls` key ⇔ a loopback-only trusted list).

`render.sh` is unchanged: the three keys are ordinary `__KEY__` tokens, and a
`WEB_TLS` value is dropped in as a whole line (a value may contain `=`; it may
not contain `|`, `&` or `\`, which are sed's). An env that lacks any of the
three fails the completeness grep by name — nothing defaults.

### The switch, on the box (with the owner; nothing here is run by `deploy.sh`)

Order matters: Caddy first (an upstream nothing listens on yet is a 502 on the
name, not an outage), the gateway second (the new generation binds loopback
while the draining one keeps the public port for the sessions it still holds),
the firewall last (once the draining generation has exited).

```bash
VPS=root@conclav.io ; KEY=./hostinger
# 1. Caddy: install the committed Caddyfile over the live one, validate, reload.
#    Diff first — the only intended change against the 2026-10-31 file is the
#    `(game)` snippet's upstream (`http://127.0.0.1:{args[0]}`, no `transport
#    http` block, no `tls_insecure_skip_verify`) and, since 2026-12-22, its
#    `encode` line; keep any global block the box has.
scp -i $KEY deploy/caddy/Caddyfile $VPS:/etc/caddy/Caddyfile.new
ssh -i $KEY $VPS 'diff -u /etc/caddy/Caddyfile /etc/caddy/Caddyfile.new; caddy validate --config /etc/caddy/Caddyfile.new --adapter caddyfile && mv /etc/caddy/Caddyfile.new /etc/caddy/Caddyfile && systemctl reload caddy && systemctl --no-pager status caddy | head -5'
# 2. The gateway: ship the tree, build, deploy WITH A SWAP. The `[web]` block is
#    read by the gateway at boot, and deploy.sh swaps only when the gateway BINARY
#    changed — the config did, so say so. The server half is untouched.
git archive HEAD | ssh -i $KEY $VPS 'tar -x -C /opt/rustmush/dev1/build'
npm --prefix web run build && tar -c -C web dist | ssh -i $KEY $VPS 'tar -x -C /opt/rustmush/dev1/build/web'
ssh -i $KEY $VPS 'cd /opt/rustmush/dev1/build && ~/.cargo/bin/cargo build --release -p mush-gateway --features tls && ~/.cargo/bin/cargo build --release -p mush-server'
ssh -i $KEY $VPS 'GATEWAY_SWAP=1 bash /opt/rustmush/dev1/build/deploy/dev1-split/deploy.sh'
# 3. Verify, from the box. The serving generation listens on loopback, Caddy
#    answers the name, and a web client's address in the journal is the
#    CLIENT's, not 127.0.0.1 (the "web connection attached" line carries `ip=`).
ssh -i $KEY $VPS 'grep -A3 "^\[web\]" /opt/rustmush/dev1/mushd.toml; ss -ltnp | grep -E ":(6790|6793) "'
ssh -i $KEY $VPS 'curl -sk --resolve dev1.conclav.io:443:127.0.0.1 https://dev1.conclav.io/healthz; echo'
#    …then sign in once from a browser at https://dev1.conclav.io and:
ssh -i $KEY $VPS 'journalctl -u "dev1mush-gateway@*" --since -10min | grep "web connection attached"'
# 4. The same for dev2 (ports 6793/6792, /opt/rustmush/dev2, deploy/dev2-split).
# 5. Firewall + Hostinger ACL, once BOTH boxes' old generations have drained
#    (`systemctl status dev1mush-gateway@a dev1mush-gateway@b` shows one serving,
#    none draining): drop the two public game HTTPS ports. `ufw delete allow` on
#    a `<port>/tcp` rule removes its v4 AND v6 rules; check `ufw status` after.
ssh -i $KEY $VPS 'ufw status numbered'
ssh -i $KEY $VPS 'ufw delete allow 6790/tcp && ufw delete allow 6793/tcp && ufw status'
#    Then remove 6790 and 6793 from the Hostinger network ACL in the panel.
#    80 and 443 must be allowed in BOTH places for Caddy (443 for players, 80 for
#    Let's Encrypt validation once `tls internal` goes). The MUSH SSH ports 6789
#    and 6792 are untouched by all of this.
```

What a player sees: a tab open on `https://31.220.52.183:6790` keeps its
session on the draining generation until that generation exits (24 h at most,
with the doorway's warnings), and its reconnects go to a port that no longer
answers once step 5 is done — they sign in again at `https://dev1.conclav.io`
(the token is a store row and survives, but the origin moved). Until port 80 is
open and `tls internal` is deleted from the Caddyfile, the browser warning is
Caddy's CA instead of the old self-signed cert's.

The deploy's `openssl` step still generates a self-signed pair under
`/opt/rustmush/<n>/tls` when none exists. Nothing reads it on these two boxes
any more; it is left for an env that renders the native-TLS shape.

## Operate

```bash
systemctl status dev1mush-server 'dev1mush-gateway@*' redis-dev1mush
journalctl -u dev1mush-server -f         # the world; -u 'dev1mush-gateway@*' for the front door
redis-cli -s /run/redis-dev1mush/redis.sock info keyspace   # prod data (NOT the dev 6379)
```

Prod data lives in each instance's own Redis, reached only through its Unix
socket (`/run/redis-dev1mush/redis.sock`, dev2's `/run/redis-dev2mush/redis.sock`;
the socket's directory is `redis:mush` 0750, so root or the `mush` user); the
box's **6379** Redis is the port-forwarded development instance whose
namespaces the gated test suite wipes — never point a live server at 6379. See
[`../docs/ops.md`](../docs/ops.md).

## Reset an instance (flush and rebuild)

rustmush is pre-launch: there are no running games and no players, the store is
disposable, and the deployment target is a fresh box. So flush-and-rebuild is
the STANDARD remedy for a wedged store, a bad migration or a world someone
tested into a corner — and a standard remedy that lives in somebody's shell
history gets half-performed at 2am (the unit left running while Redis is
flushed; the data dir kept, so the quarantine spool and the key rings outlive
the world they belonged to). It is scripted instead:

```bash
sudo scripts/reset-instance.sh /opt/rustmush/dev1/instance.env --yes
```

It stops the instance's unit (either shape), flushes that instance's Redis, and
removes world-bound data: the archive, quarantine spool, offer/resolution/decision
keys and logs. It **preserves `DATA_DIR/ssh_host_ed25519` in place**, so existing
SSH host-key pins remain valid, and keeps the rendered configuration, with one
line excepted: a live `[tacsim.minds].launch_path` is commented in place. The
launch document it names lived in the data directory and named ids of the world
just flushed; left live, the line refuses `--bootstrap-staff` and then every
boot. `deploy/instance/launch-bringup.py` brings the launch up again on the new
world (*Named launch and the player market*, below). Startup
reapplies the configured boot packs; on dev1 both starting rooms are Limbo `#0`.
The script reads the installed `instance.env`; it never sources it.

Add `--no-start` to leave the unit stopped after the wipe (and the bootstrap).
It is the first step of a bring-up that keeps players off until the named
launch is Active: the bring-up script starts the unit itself. It also **holds**
the world down: before it stops the unit it writes `server.hold` beside the
`instance.env`, which the split's server unit refuses every start under
(*Wipe and redeploy*, below, says how). A reset without `--no-start` starts the
unit, so it lifts a hold it finds first.

Add `--staff keeper` to create the first staff account before the service starts.
The script prompts without echo on a terminal, or reads one password line from
stdin. It validates the binary and config before stopping anything; a bootstrap
failure after the wipe leaves the service stopped so the operator can retry the
CLI below. The account is linked to God `#1`; passwords and hashes never appear
in command arguments or output. The reset requires the current release binaries,
`BUILD_DIR` in `instance.env`, and `mushd.toml` beside that installed file.
**The first time**, the two steps are ordered: `deploy.sh` is what puts
`instance.env` on the box, so it runs first, and the reset runs after it —

```bash
ssh -i $KEY $VPS 'bash /opt/rustmush/dev1/build/deploy/dev1-split/deploy.sh'
ssh -i $KEY $VPS 'bash /opt/rustmush/dev1/build/scripts/reset-instance.sh \
                    /opt/rustmush/dev1/instance.env --yes'
```

— which is the right order anyway on a box whose world predates the current
build: the deploy comes up on the old store, the reset flushes it and restarts
onto a fresh seed, and that fresh boot is the one that applies the starter area
and the simulator's two packs together (see *A fresh store is the supported
path* below).

CI's `Instance provisioning acceptance` job renders every shipped instance with
`deploy/instance/render.sh` — the script the deploy itself calls — runs all
three binaries' `--check-config` over what it produced, boots the reference one
against a throwaway store, and proves a typo'd `receipt_policy` is refused — so
the templates cannot drift past the binaries that read them
(`crates/mush-server/tests/split_boundary/provisioning_smoke.rs`).

## Wipe and redeploy

A new commit on a **fresh store**, with the named launch brought up on it: the
whole procedure, in the order it was run on dev1 and dev2 on 2026-11-22 (main
`ebe5840f`, the first wipe since the named launch). A routine redeploy keeps
the store (*Redeploy*, above); this one flushes it, for a delta the old store
cannot take or a world that is to start again. Every player is disconnected and
the world is gone, so it is run only on the owner's word, each time.

**The one command.** [`scripts/redeploy.sh`](../scripts/redeploy.sh) runs all of it, the
**Unity client** included, from the Windows machine that has the Unity editor and
the bought model packs:

```bash
git fetch origin && git switch --detach origin/main     # a checkout with nothing else in it
PACKS=<the folder of the packs> scripts/redeploy.sh --wipe --dry-run dev1 dev2   # what runs, whose accounts
PACKS=<the folder of the packs> scripts/redeploy.sh --wipe dev1 dev2
```

It builds the servers on the box and the client on the machine at the same time.
Nothing live changes until both are good. Then it backs up, wipes and cuts over
each instance, uploads the client to `/opt/rustmush/clients`, waits for the
bring-ups, and checks that each instance runs the commit and offers a client of
the same commit. The client goes with every redeploy because one built apart from
it, from a fresh checkout, went out on 2026-12-25 without its lettering and
shaders. The recipe imports the packs again when the importer has changed, and the
build stops when a shader or the lettering is missing. A stopped run is taken up again with
`FROM=cutover`, `FROM=client` or `FROM=verify`; the head of the script says what
each skips. The upload keeps the five newest clients of a platform.

A redeploy that **keeps** the store (*Redeploy*, above) sends the client with
`scripts/release-unity-client.ps1 -PackFolder <packs> -DeployTarget
root@conclav.io:/opt/rustmush/clients -SshPort 2222 -IdentityFile <key>`, from a
checkout at the deployed commit.

The rest of this section is what the command does, step by step.

The three on-box steps are scripts in [`redeploy/`](redeploy/), run as root and
named by the instance (`dev1`, `dev2`, ...: `/opt/rustmush/<n>`,
`deploy/<n>-split/`): [`stage-build.sh`](redeploy/stage-build.sh),
[`wipe-cutover.sh`](redeploy/wipe-cutover.sh) and
[`launch-bringup-run.sh`](redeploy/launch-bringup-run.sh). Each says at its head
what it does; the order, and why, is here.

**1. The web bundle and two tars, at the commit, made on the box.** `web/dist`
is git-ignored and the release build embeds it, so it is built at the same
commit (its `.commit` stamp must equal the tree's `.source-commit`; the deploy
refuses otherwise) beside `git archive`'s tree. Since 2026-11-23 the box makes
both itself, from its own clone of the repository, on a box that
[`vps-runner/build-tools-install.sh`](vps-runner/build-tools-install.sh) has
given Node (`docs/ops.md`, "A box builds its own deploy"):

```bash
COMMIT=main JOBS=4 bash /opt/rustmush/dev1/build/deploy/redeploy/stage-source.sh dev1 dev2   # prints STAGED <sha8>
S8=<the sha8 it printed>
```

It leaves `/root/dev1-tree-$S8.tar`, `/root/dev1-dist-$S8.tar` and the same pair
for dev2, and changes nothing live. A box whose live tree predates
`stage-source.sh` runs a copy of it.

The way it was done until then, from the dev box, still works and needs Node 22
and the wasm32 target there:

```bash
git fetch origin ; VPS=root@conclav.io ; KEY=./hostinger ; SHA=$(git rev-parse origin/main) ; S8=${SHA:0:8}
git worktree add --detach "../wipe-$S8" "$SHA"
(cd "../wipe-$S8/web" && npm ci && CARGO_BUILD_JOBS=4 npm run build)   # ~1 min; Node 22 + the wasm32 target
git archive --format=tar "$SHA" | ssh -p 2222 -i $KEY $VPS "cat > /root/dev1-tree-$S8.tar"
tar -cf "/tmp/dist-$S8.tar" -C "../wipe-$S8/web" dist                  # a LOCAL file, then scp (below)
scp -P 2222 -i $KEY "/tmp/dist-$S8.tar" $VPS:/root/dev1-dist-$S8.tar
ssh -p 2222 -i $KEY $VPS "cp /root/dev1-tree-$S8.tar /root/dev2-tree-$S8.tar && cp /root/dev1-dist-$S8.tar /root/dev2-dist-$S8.tar"
```

From Git Bash on the Windows box: give `tar` a path with no drive colon
(`/tmp/...` or `/c/...`; it reads `C:/...` as a remote host), and write the
dist tar to a file and `scp` it, since `tar -cf - dist | ssh` shipped 0 bytes
there. The `git archive` pipe works.

**2. On the box: the scripts, out of the tree tar** (the recipe is always the
commit's own):

```bash
mkdir -p /root/redeploy-$S8 && tar -xf /root/dev1-tree-$S8.tar -C /root/redeploy-$S8 --strip-components=2 deploy/redeploy
```

**3. Stage and build both halves beside the live tree.** Nothing live changes,
so both instances run at once while they serve. On 2026-11-22: about 6 minutes
of staging (two `cp -a` of a ~10 GB target dir side by side), then
`mush-server` in 1,407 s and `mush-gateway` in 388 s each, in parallel at -j 4,
no warnings. Watch the log for its `BUILT` line; never `pgrep -f` (the pattern
matches the ssh command line that carries it).

```bash
(COMMIT=$S8 JOBS=4 setsid nohup bash /root/redeploy-$S8/stage-build.sh dev1 > /root/dev1-stage-$S8.log 2>&1 < /dev/null &)
(COMMIT=$S8 JOBS=4 setsid nohup bash /root/redeploy-$S8/stage-build.sh dev2 > /root/dev2-stage-$S8.log 2>&1 < /dev/null &)
```

**4. Cut each instance over: stop, snapshot, swap, wipe, deploy held.** About
25 s each (a gateway generation's stop is its 30 s finish).

```bash
COMMIT=$S8 bash /root/redeploy-$S8/wipe-cutover.sh dev1 --yes
```

In order: preflight the staged tree; make the staff password file
`/root/<n>-keeper.pw` (random, root 0600, never printed; `STAFF=<name>` names
another account) unless it exists; **stop both halves** (the server, and both
gateway generations, disabled); **snapshot** the store, the data dir,
`mushd.toml` and `instance.env` to `/root/backups/<n>-<UTC>-pre-<sha8>`, through
the Redis the live `instance.env` names; **swap the trees** (the old one stays as
`build.old-<UTC>`); **`reset-instance.sh --yes --no-start`**, which wipes and
holds; **`SERVER_HOLD=1 deploy.sh`**. It prints the units, the hold and the
store after.

That snapshot is a plain copy of directories. Where the backup tool is on the
box, take an archive first, while the instance still runs: `python3
deploy/backup/rmbak.py backup <n>` writes one file that carries the store, the
data dir, the config, the units and both binaries, proves what it took, and is
what `rmbak.py restore` reads if the wiped world is wanted back
([`docs/ops.md`, "Whole-instance backup and restore"](../docs/ops.md#whole-instance-backup-and-restore-doc-52)).

**5. The bring-up**, after a look at what step 4 printed:

```bash
(setsid nohup bash /root/redeploy-$S8/launch-bringup-run.sh dev1 > /root/dev1-bringup-$S8.log 2>&1 < /dev/null &)
```

That is `launch-bringup.py /opt/rustmush/dev1/instance.env --staff keeper
--password-file /root/dev1-keeper.pw` (*Named launch and the player market*,
below), with its options passed through. On 2026-11-22: three private boots,
the unit's start and the LLM check in about 2.5 minutes, then the seed line's
rating and a House's purchase (half an hour or more). Wait for `BRINGUP EXIT`.

**Why this order.** Each step is there because a run went wrong, or nearly did,
without it:

- **The wipe comes BEFORE `deploy.sh`.** A new server refuses an old store
  whose delta it cannot take; on 2026-11-06 `deploy.sh` died at the hot restart
  with the unit restart-looping, and the gateway never swapped. Wiped first, the
  deploy only ever starts a server on a fresh store.
- **The trees are swapped before the reset**, so the reset is the new tree's:
  the old one's `reset-instance.sh` may have no `--no-start` (2026-11-22's did
  not), and only the new one sets the hold.
- **Both halves are stopped first.** A wipe ends every session anyway, and a
  deploy that changes the instance's Redis config or unit restarts Redis, which
  restarts every unit that `Requires=` it. `deploy.sh` refuses that under a
  running instance unless `REDIS_RESTART=1` (*The two deploy knobs*, below);
  with nothing running it needs no knob.
- **The world is held from the reset to the bring-up's start.** Without the
  hold, starting a gateway generation starts the world (next paragraph).

**The hold.** `/opt/rustmush/<n>/server.hold`. While it exists, the server unit's
`AssertPathExists=!/opt/rustmush/<n>/server.hold` refuses every start of
`<n>mush-server`: the deploy's, the one a gateway generation's `Wants=` pulls in
when the generation starts or restarts (and a Redis restart restarts it), boot's,
and a hand `systemctl start`, which fails with `Assertion failed on job for
<n>mush-server.service` (`systemctl status` shows the line that was not met). A
refused start changes no unit state and costs no start-limit token; a `restart`
of a running unit while held stops it and leaves it down, which is why the
deploy will not restart a running server it finds held. `reset-instance.sh
--no-start` sets it before it stops the unit, `SERVER_HOLD=1 deploy.sh` sets it
when the server is not running, and `launch-bringup.py` sets it before it stops
the unit and lifts it once the Active boot has passed, just before it starts the
world. A bring-up that stops leaves it, and so does every deploy, with or
without the knob. The file is root's (`/opt/rustmush/<n>` is root:root 0755), so
the service user can neither set nor lift it. To start the world without the
launch, lift it by hand: `rm /opt/rustmush/<n>/server.hold && systemctl start
<n>mush-server`. Before the hold, `SERVER_HOLD=1` only kept `deploy.sh` from
calling `systemctl start` on the server, and the gateway generation's start a
few lines later started it anyway: on both boxes on 2026-11-22 the deploy said
"NOT started" and the unit was `active (running)` two seconds later. It was
harmless only because the store had been wiped first and the bring-up stops a
running unit. The gateway still only `Wants=` the server (doc 33 section 4.2: a
server stop must leave the gateway holding its connections); the hold is the
server unit's own.

**The two deploy knobs.** `SERVER_HOLD=1` is the hold above. `REDIS_RESTART=1`
is the acceptance of a Redis restart under a running instance: a deploy whose
`redis-<n>mush.conf` or `.service` changed restarts Redis, and systemd stops and
starts the server and every gateway generation with it (they `Requires=` it),
the serving generation's restart dropping every connection once and a draining
generation's ending its sessions. `systemctl restart` returns before those
starts are done, which on 2026-11-22 would have let the deploy read the serving
generation as stopped and start the other beside it, both enabled. So the deploy
refuses that restart while anything of the instance runs, before it installs a
file, unless the knob is set; it waits for every job systemd still has for the
instance's units before it reads which generation serves; a first start leaves
only the generation it starts enabled; and it ends with an error if both are
enabled. `scripts/tests/deploy-units.sh` drives those helpers
([`drain/units.sh`](drain/units.sh)) against a stub `systemctl` that restarts
the way systemd does.

**Redis is a Unix socket only** on both instances since 2026-11-22 (this
wipe moved it off TCP): `redis-cli -s /run/redis-dev1mush/redis.sock` (dev2:
`/run/redis-dev2mush/redis.sock`). There is no `-p 6788` or `-p 6791` any more.

**What it leaves**, for pruning with the owner: `/opt/rustmush/<n>/build.old-<UTC>`
for each run, the two tars per instance in `/root`, and the snapshot under
`/root/backups` (24 MB and 48 MB on 2026-11-22).

## The simulator centre

One key turns the simulator on: **`[tacsim].enabled`**. A rendered instance
takes it from `TACSIM_ENABLED` in `instance.env`, which both
[`instance/instance.env.example`](instance/instance.env.example) and
[`dev1/instance.env`](dev1/instance.env) set to `true`;
`mushd.toml.example` ships it `false`, which is the documented default.

What the key decides is the *arena*, not the rooms. The centre's lobby, its two
team rooms and its twelve pods come with the starter area (`[game].starter_area`)
and are in the world either way. The proving ground, its domain and the twelve
stock tanks are the game's own boot packs and ride on this flag alone — so with
it off the pods have nothing behind them, `SIM` refuses out loud, and no match
can start. Turning it on drags in nothing else: no seed pack (`[tacsim].seeds`
is its own key), no corridor, no ephemeris change and no economy change; those
are read whether the layer is on or off (`crates/mush-server/src/boot.rs` hands
the flag to exactly one call, `content_module_with`'s `game_content`, in
`crates/tacsim/src/composition/mod.rs`).

The boot log says which it got, every time, and then whether the centre is ready:

```
tacsim enabled: the simulator's arena and its stock tanks apply at boot
simulator centre ready: the arena is applied and its tanks are standing roster_tanks=12 of 12 pods=12 of 12
```

A `tacsim disabled (...)` line, or a `simulator centre NOT ready` warning, is the
thing to grep for before anyone connects. A `simulator centre partly ready`
warning is a world that has not taken the six-a-side packs yet (below): it plays
four a side until it does. Note that `[tacsim]` is
`deny_unknown_fields` but a mistyped section **header** is not a key: `[tac_sim]`
parses clean and boots the layer off, and that negative log line is the only
symptom.

### A fresh store is the supported path

rustmush is pre-launch, so the supported way to get a working centre is a fresh
world: `scripts/reset-instance.sh` (above), then boot with the layer on. First
boot applies the starter packs and the game's two packs together and the centre
is whole.

This matters beyond the simulator: cut P deleted the legacy pose arm, so a store
written before 2026-09-16 carries placements the current build cannot read and
holds them to the recovery room.

### An existing world takes a newer OOC pack by hand

A shipped **boot** pack is applied only when the world holds no latch for it. A
world latched at an older version is not upgraded at boot; it logs one line
(`content: a newer version of a shipped pack is available; '@atlas/pack plan'
shows the diff`) and carries on. So a world seeded before the current
`neighborhood.ooc_area` needs staff to take the upgrade, **in this order**:

```
@atlas/pack plan neighborhood.ooc_area
@atlas/pack apply <fingerprint>
@atlas/pack plan neighborhood.staff_lobby
@atlas/pack apply <fingerprint>
```

`plan` prints the fingerprint `apply` takes. The order is not optional:
`neighborhood.staff_lobby` declares `requires neighborhood.ooc_area@<version>`
and is refused while the OOC pack is behind. Entries the live world does not
have are created; entries whose text moved are updated in place, and a room, an
item or a character keeps its object id and where it is standing. (An *exit*
entry is remade rather than edited — its live state is nothing — so its object
id changes.)

Do **not** reach for `@atlas/pack retire` to "start again": a retired latch is
marked retired and the boot pass then skips that pack for ever.

**`ooc_area` 5 → 6 and `staff_lobby` 3 → 4 (16b cut D.5).** This pair changes
text and exit names only: the alias `l` comes off five exits (the three
`Lounge <L>` exits and the two `Lobby <L>` ones), so `l` is `look` again in the
Tutorial: Building, the Welcome Hall, the Bus Stop, the staff Forecourt and the
Breakroom, and the Simulator Selector's console text stops claiming `SIM START`
needs a pilot on both sides. No entry is created or retired. The five exits are
**remade**, as every exit entry is, so their object ids change — nothing else
moves, and nobody is displaced. A world that skips the upgrade keeps the old `l`
exits and loses nothing else. The Welcome Hall's sign and every other
pack-authored room detail become readable with `look <keyword>` on an
un-upgraded world too, because that half is code and not content.

### The arena pack is on the shelf

`tacsim.pack.proving_ground` and `tacsim.proving_ground` are boot packs **and**,
since 16b cut Z.3, on the `@atlas/pack` shelf beside the starter packs. The boot
pass is unchanged: a first boot applies them, and the latch is what makes a
second boot make no thirteenth tank. The shelf is how a standing world takes a
newer version by hand, and Z.3 is the first to ship one.

When the arena entry is applied, each standing tank is adopted by the arena's
**roster** (the slot it was made for), not by its name, so a tank staff renamed
is still the one its pod flies and no second one is made; the name is only
consulted for a slot the roster has never held. Every tank is re-placed on the
cell the pack authors, which is why the apply **refuses while a match is
running** — `tacsim.arena.proving_ground: a match is running; apply with the
centre idle` — and writes nothing until the centre is idle. And since 16b cut
F.1 the boot pass resets every roster tank to its spec and to its authored cell
on **every** boot, reading the slot out of the compiled definition rather than
out of the latch — so a shipped change to the muster (16b cut F.4 moved it onto
the ford road) reaches an existing world at its next restart with no pack
upgrade at all.

**Six a side: `ooc_area` 6 → 7, `staff_lobby` 4 → 5 and the arena 2 → 3 (16b cut
Z.3).** The server half takes the new binary as any server-half deploy does; no
gateway restart is needed for this cut. Until the packs are taken the centre is
**four a side exactly as before**: the lobby's cap follows the pods and tanks
that exist on both sides, so `SIM TEAM` hands out no fifth slot, `SIM AI 5` is
refused, and the boot log reads

```
simulator centre partly ready: 8 of 12 pods, 8 of 12 tanks; the lobby fields the smaller count a side; take the packs by hand (deploy/README.md)
```

Then, **with the centre idle** (`@arena/status` reads it; the applier refuses
while a match runs, because it re-places every tank), staff take **two** packs
by hand, in this order:

```
@atlas/pack plan neighborhood.ooc_area
@atlas/pack apply <fingerprint>
@atlas/pack plan tacsim.pack.proving_ground
@atlas/pack apply <fingerprint>
```

The first creates four pods in the team rooms and updates the two rooms' text in
place; nobody is moved and no exit is remade. The second adopts the eight
standing tanks by the roster, re-places them on their authored cells, creates
Red Tank 5, Red Tank 6, Blue Tank 5 and Blue Tank 6 at theirs, and rewrites the
roster document. After it the lobby seats six a side — a side lead's `SIM AI 6`
is accepted where it was refused (`AI fill is 1 to 4 a side.`) — and the next
boot logs `simulator centre ready: ... roster_tanks=12 of 12 pods=12 of 12`.
`@atlas/pack plan neighborhood.staff_lobby` reads
` No entry changes.` on a live world (its only change is the version a fresh boot's
`requires` needs), and its apply only moves the latch. Until then every boot logs
one info line saying a newer version is available. A world that skips
both keeps four pods a side and loses nothing else. `@atlas/pack retire` is
still not the way to start again.

The shelf takes a **newer** version and nothing else: on a world whose arena is
already at the shipped version, `@atlas/pack plan tacsim.pack.proving_ground`
reads ` Nothing to do.` and `@atlas/pack apply` refuses `is applied at this
version`. So it does not re-make a stock tank that was destroyed or
`@unit/remove`d on such a world, and the `partly ready` warning and the
`SIM START` refusal (`The simulator has no unit for ...`) that follow such a loss
point at a route that has nothing to take. The lobby then seats the slots before
the missing one a side; a reset instance is the repair until a later version
ships.

**The Hold mode: the arena 3 → 4 (16b cut O.1).** Version 4 only declares the
modes the ground supports (Hold at The Crossroads, six cells, 120 s); no tank,
cell or roster changes. The arena catalog is compiled in and rebuilt at every
boot, so `SIM MODE hold` works the moment the new server half is up, whatever
the latch says; taking the pack only moves the latch. With the centre idle, run
`@atlas/pack plan tacsim.pack.proving_ground` **first**: on a version 3 latch it
reads `0 create, 1 update, 0 retire`, and `@atlas/pack apply <fingerprint>`
moves the latch to 4, adopts the twelve standing tanks by roster and remakes
none. On a version 2 latch (a store never reset since Z.3) the six-a-side
paragraph above applies first — `neighborhood.ooc_area` before the arena — and
the arena step then lands at 4 in one apply. A world that skips it loses nothing
but the boot's info line saying a newer version is available. This cut also
moves the gateway half (the replay's outcome words and its head's `[hold]` tag
on the TUI and the web), so its deploy is `GATEWAY_RESTART=1` with `web/dist`
rebuilt after the commit.

**The Bluff: the atlas 1 → 2 and the arena 4 → 5 (16b cut AE.1).** The arena
catalog is compiled in, so the server-half restart brings the fifth key spot,
**F The Bluff**, at once, whatever the latch says — **and every replay recorded
before the restart loses its map at the restart** (`The ground of match N is
not the ground loaded on this server.`: the arena definition's digest folds the
key spots). But the ground under `F` is the atlas pack, so the atlas apply must
follow the restart at once, or `F` names flat grass. With the centre idle (read
`@arena/status` first: the **atlas** apply is not guarded by a running match,
only the arena apply is), take two packs by hand, in this order:

```
@atlas/pack plan tacsim.proving_ground
@atlas/pack apply <fingerprint>
@atlas/pack plan tacsim.pack.proving_ground
@atlas/pack apply <fingerprint>
```

The atlas plan reads `Plan for tacsim.proving_ground@2: 0 create, 1 update, 0
retire, 5 unchanged` and names ` update   field.q1_0 (heightfield)` — one
update, the quadrant the bluff stands in, and nothing else — and its apply
replaces that heightfield in place. The arena plan reads `0 create, 1 update, 0 retire`, and
its apply moves the latch to 5 and adopts the twelve standing tanks by roster,
remaking none. Run no `SIM START` between the two applies. The next `SIM START`
fights on the bluff, since the arena definition is rebuilt from the records at
every start. The three new chassis (`scout_mk1`, `heavy_mk1`, `biped_mk2`) and
the per-row ground prices are compiled in: they need the restart and no apply.

**The showcase relief: the atlas 2 → 3 (doc 21 cut G.7b).** The atlas pack
`tacsim.proving_ground` is version 3: the same classes, The Bluff and the
fought-over ground (the road's corridor, rows 86 to 108, and the north-south
road) at version 2's heights to the centimetre, and a landscape everywhere
else — the northern highlands and Signal Hill, The Bowl, the river's valley,
The Spine and The Shelf. The arena pack is unchanged (still 5). A world that
holds version 2 logs the newer-pack notice at boot and fights on the old ground
until staff take it, with the centre idle (the atlas apply is not guarded by a
running match):

```
@atlas/pack plan tacsim.proving_ground
@atlas/pack apply <fingerprint>
```

The plan reads `Plan for tacsim.proving_ground@3: 0 create, 4 update, 0
retire, 2 unchanged` — the four heightfield quadrants — and the next `SIM
START` fights on the new ground, since the arena definition is rebuilt from the
records at every start. **Replays recorded on version 2 lose their map once the
new ground is taken** (`The ground of match N is not the ground loaded on this
server.`), as at AE.1. A fresh store (the reset) boots version 3 directly. The
picture draws the relief only from a gateway at doc 21 cut G.7b or later: the
map feed carries the heights from then (`elev`), so deploy with
`GATEWAY_RESTART=1`.

**Replays (16b cut I.1).** Every match that ends writes one more document in its
result's own batch, `tacsim:replay:<match>` — both sides' positions every 5 s,
the shots and the wrecks, at most 256 KiB — and the result says `"replay": true`.
It is kept for as long as the centre remembers the match (its last twenty) and
deleted with the row, so the store holds at most twenty of them; a boot reads
them back with the result documents. No pack and no config key. Every result
row written before this commit answers `SIM REPLAY` with `recorded before
replays existed`, and a match voided at a reload is recorded `restart`, which
writes no replay. Web clients see the `arena.replay` feed in their hello
only after a gateway restart, and draw it only after 16b cut I.2. From 16b cut
I.2's commit screen 0 carries the replay on the TUI and the web, a
gateway-half change: the fresh `web/dist` and `GATEWAY_RESTART=1`. From 16b cut
I.4's commit a staffer's `@arena/watch` draws a running match live on that same
screen over the new `arena.observer` feed, again a gateway-half change (the
fresh `web/dist` and `GATEWAY_RESTART=1`, which is what puts the feed in the web
hello), with no pack and no config key.

**Snapshots (16b cut AF.2).** A running match now writes two documents to the
store every `[tacsim.arena].snapshot_ms` of arena time (default 5,000):
`tacsim:snapshot:<match>` and `tacsim:live:<match>`, about 215 KB together as
stored for a twelve-tank match a minute into a fight (a 169 KB snapshot and a
45 KB live record, measured). The live record grows with the debriefs and the
replay: twenty-four full debriefs and a full replay put it at an estimated
1.4 MB, reached only late in a long, large match. Both are overwritten in place
and deleted with the result; `snapshot_ms` is the lever (a longer cadence
writes less, `0` writes none).

**Resume (16b cut AF.3).** From the first reload whose running half is 16b cut
AF.2 or later, a server-half reload resumes a running match from its last
snapshot (every five arena seconds; the match rewinds to it, every tank flies
on its sealed mind until its pilot boards again and reads what they missed), and a
full gateway restart resumes it too once the players reconnect. Four things
void it instead, recorded `aborted(restart)` with the reason in the log: a
deploy that changes the snapshot format (a key added under `[tacsim.arena]`,
`[tacsim.match]` or `[tacsim.sensors]` is one), the state hash's folds, the
proving ground's digest or the locomotion table (most arena cuts do one of
these — read the cut's note); `snapshot_ms = 0` under `[tacsim.arena]`, which
turns snapshots off; a server that dies again before the resumed match's next
snapshot, which is not resumed a third time; and a store that lost the tail of
the tape or half of the two documents.

After the first deploy of AF.3, start a match, reload once and read
`@arena/status`'s `resumed:` line — the one check the in-memory rigs cannot
make.

**Unit minds M6 compatibility.** M6 uses snapshot format 13, live-match record
format 2, cockpit frame 6 and gateway IPC 7. Rebuild `web/dist` and deploy the
matching server and gateway together (`GATEWAY_RESTART=1`). Finish existing
sorties before upgrading: older live records and snapshots are refused, with no
in-place migration. Mind API 4 changes Standard's source identity even though its
executable body remains stock behavior version 2. The immutable source and Roll
records must remain available with retained seals and replay tapes. Recovery
refuses oversized or damaged source/tape documents; unresolved tape references
block revision pruning until a repaired boot can reconstruct their roots.

The default input tape budget is 64 MiB per match and the retained tape cache is
128 MiB. These are encoded-data bounds; the historical measurements above are
not predictions for authored minds or large matches. See
[the M6 plan](../docs/design/17d-unit-minds-through-m6-plan.md) for the configured
limits and final acceptance evidence.

### The first staff login

Stop the instance, then run the current `mush-server` (or all-in-one `mushd`)
as its service user with `--bootstrap-staff <account>`. It boots the configured
world without opening listeners, creates one durable account linked to God `#1`,
and exits. It refuses an in-memory backend, invalid credentials, a live world's
lifetime lock, or **any existing account**, including an imported legacy account.
The empty-store check and account insertion are one atomic store operation, so
concurrent attempts cannot create two first staff accounts.

Only the account name goes on argv. The password is one redirected stdin line,
4–128 bytes; direct terminal stdin is refused to avoid an echoed secret. In Bash:

```bash
sudo systemctl stop dev1mush-gateway
sudo -v
set +x
IFS= read -rs -p 'Staff password: ' staff_password; printf '\n'
printf '%s\n' "$staff_password" | sudo -u mush \
  /opt/rustmush/dev1/build/target/release/mush-server \
  --config /opt/rustmush/dev1/mushd.toml --bootstrap-staff keeper
unset staff_password
sudo systemctl start dev1mush-gateway
```

Check that bootstrap succeeded before starting the service. A password manager
can supply stdin directly. The existing argon2id helper hashes the password; no
manual PHC-string generation or `accounts.json` edit is needed. At the welcome
screen, `connect keeper <password>` attaches God. Normal players register with
`create <name> <password>` afterward. The legacy import remains supported, but
bootstrap never replaces an existing account or password.

## Named launch and the player market (17g C1)

**Until `[tacsim.minds].launch_path` is live for an instance, that world
composes no mind commerce at all**: no House chain (17g C0's 365-day owner
term included) and no player market. The template ships the key commented
(`instance/mushd.toml.tmpl`), because a live path on a fresh store refuses the
boot: the document names organizations, accounts, rooms and characters that only
a booted world can create, and a named identity that does not exist is a boot
refusal.

**The switch (doc 44 cut MW.1).** `MINDS_LAUNCH=on` in an instance's
`instance.env` says the instance takes the launch; dev1 and dev2 both do.
`render.sh` renders `launch_path` live only once the box's launch document
exists at `<DATA_DIR>/launch.json` (*A new instance: render the template*,
above), so the switch can be on from the first deploy:

- a deploy onto a fresh or wiped store renders the line commented and the world
  boots without the launch;
- `deploy/instance/launch-bringup.py` makes the launch's identities, writes the
  document, and renders again, which makes the line live;
- every later deploy finds the document and renders the line live;
- `scripts/reset-instance.sh` comments the line when it wipes the data
  directory, so a reset never leaves a config that names a missing file.

The path is never empty and never edited by hand: an empty path is the boot
refusal `launch deployment path is empty`, and a hand edit of the rendered file
does not survive the next deploy.

### The bring-up script

`deploy/instance/launch-bringup.py` walks the whole sequence below on a fresh
store, as root, on the box:

```bash
sudo python3 /opt/rustmush/dev1/build/deploy/instance/launch-bringup.py /opt/rustmush/dev1/instance.env
```

It asks for the staff account's password (one line on stdin, `--password-file`,
or a prompt; the account is `keeper` unless `--staff` names another, and on a
store with no account the script bootstraps it). Then, in order:

1. **The plain boot.** As #1: steps 2 to 6 below, the Tether back room (the
   ungoverning shop the dev launch names), and each House's procurement agent
   with what the procurement section below asks for. The fitting shop's till
   (Basin's factory-scope account) is funded, and the document names the shop's
   buy-back (*The fitting shop*, below). It writes
   `<DATA_DIR>/launch.json` in mode `initialize` and renders the config again.
2. **The Initialize boot.** All seven Registry grants to every operator, then
   the four initialize actions. It sets the document's mode to `active`.
3. **The Active boot.** `@mind/launch` must name every operator `ready`; an
   operator that `lacks` a grant is given the seven again and asked again, and
   a second `lacks` stops the script. **The counter is given its door** (doc 44
   unit MW.19): the counter is a room step 4 below digs, a dug room has no
   exit, and the market's verbs (`@mind/publish`, `+minds`, `+minds/buy`) are
   refused anywhere else, so until this no player could list a mind or buy
   one. The script opens `Mind Counter <MC>` (also `mc`, `minds`) from the
   Registry & Co-op Desk at Ceres Freeport into the counter, and `Registry <R>`
   (also `out`) back, where the rooms do not already show them. It is the Active
   boot's last step, after the NPCs and the hulls' return, so a world with no
   such desk stops there with nothing else left undone. A second run on a box
   that is already live hangs the door on its running world (written for boxes
   brought up before the door existed; not yet run on one). `--llm-check`
   opens nothing. The desk is a provisional place for the door. **The fitting
   shop is stood at its berth** just before the door, and the counter is read
   there (*The fitting shop*, below). The 18 major NPCs of the cast packs
   are enabled with `@agent/enable` (Q-44-47; the shipped packs are not edited);
   `WAKE_MAJORS=true` in `instance.env` (`[npc].wake_majors`, which dev1 and dev2
   set) has a wiped world's packs create them enabled in the first place, and
   keeps each one as staff last left it across a later pack upgrade.
4. **The unit is started**, and players are let in. On it the script reads
   `@mind/launch` again and runs the LLM check (below).
5. **The seed line and a House's purchase**, on the running world: one line
   rated by the Registry, filed by #1 and listed on the player market, and one
   House's purchase of it by its own agent, read from the House's procurement
   ledger in the store. **This step is half an hour or more** (below);
   `--no-seed` leaves it out and `--seed-only` runs it alone.

The first four steps take a few minutes. A second run on a box that is already
live (the document `active`, the unit running) stops nothing: it checks the
world where it runs and goes on to step 5.

**How its in-game steps are typed as #1.** The script runs the world itself for
the three boots: `mush-server` on a private IPC socket under
`<DATA_DIR>/bringup/`, and beside it a private `mush-gateway` whose SSH listener
is `127.0.0.1:<SSH_PORT + 20000>` (one `mushd` bound the same way where the
split is not built). It opens SSH sessions to that port and types
`connect <staff account> <password>` at the welcome screen, as a person would.
Every line typed and every reply is kept in `<DATA_DIR>/bringup/transcript.log`;
a line that carries a password is recorded without it.

**How players are kept off until the Active boot.** The instance's world unit
is stopped before the first boot and started only after the Active boot has
passed its checks. While it is stopped nothing answers on the instance's own
IPC socket, so the public gateway generations, which stay up, have no world to
log anybody in to or register anybody on; the private gateway listens on
loopback only. (A private `--ipc` socket alone would lock the operator out too;
that is why the script brings its own gateway.) The world is **held** meanwhile:
before the stop the script writes `server.hold` beside the `instance.env`, so a
gateway generation that starts or restarts cannot pull the world in through its
`Wants=` (*Wipe and redeploy*, above, says how the hold works), and it lifts the
hold only once the Active boot has passed. If the script stops on a refusal it
leaves the unit stopped and held. For a box that must never be reachable
without its market, start from a held unit:

```bash
sudo scripts/reset-instance.sh /opt/rustmush/dev1/instance.env --yes --staff keeper --no-start
```

```bash
sudo SERVER_HOLD=1 bash /opt/rustmush/dev1/build/deploy/dev1-split/deploy.sh
```

```bash
sudo python3 /opt/rustmush/dev1/build/deploy/instance/launch-bringup.py /opt/rustmush/dev1/instance.env
```

The reset's `--no-start` holds the world; `SERVER_HOLD=1` has the deploy install
and enable the server unit and hold it (the reset's hold is kept with or without
the knob); the gateway generation starts and holds the front door, and the start
its `Wants=` pulls in is refused. Without those two knobs the world is
reachable, with no market, between the deploy's start of the unit and the
bring-up's stop of it. The whole wipe, in order, is *Wipe and redeploy*, above.

**Safe to interrupt and run again.** Where the bring-up stands is read from the
world and from the document, never assumed: every identity is looked up by name
before it is made, a grant is made only when `@org/show` does not list it, an
account is minted only up to its figure, and the phase is the document's own
(absent, `initialize`, `active`). The one thing the script keeps is
`<DATA_DIR>/bringup/state.json`: the hulls an older run lent a House, so a run
that stops in between hands back what it took (since doc 47 cut CO.9 nothing
new is lent: the Houses are seeded hulls of their own, below). It is in the data
directory, so a reset removes it with the world.

**The service logins.** Where the hand sequence below hangs the clerk and the
operator off `LaunchAgent`'s login with `@newchar`, the script gives each
service character a login of its own, named after it and made with `create` at
the welcome screen: `LaunchAgent`, `MarketClerk`, `RegistryOperator`, and
`MeridianiAgent`, `CopratesAgent`, `TychoAgent`. One step makes the login and
its character, so there is no half-made login to come back to, and no password
to keep: each gets a random one that is thrown away. Nobody plays these
logins. On the day somebody must (the Registry operator, to recall a
revision), #1 types `@newpassword RegistryOperator=<password>`.

**The seed line is long, at any pulse.** A Registry rating is a run of trial
matches, and a match is paced by its own simulation, not by the Registry's
pulse: the server sits at a few per cent of one core while it rates. Measured
on a 32-core box, release build: a copy of Standard Doctrine took 32 minutes at
`registry_pulse_ms = 50` (28 at 10), and the Meridiani source 79 minutes (doc
44's cut notes have the figures). The acceptance stories' "about 1,070 leases" is their
own rig's certificate. That is why the seed comes after the unit is started:
nobody is kept off for it. The Registry's job runs in the world whether or not
the script stays connected, so the step can be stopped and started again:
`--seed-only` asks `@mind/file` where the line stands and goes on from there.
`--seed-line` picks what is rated: `standard` (the default), a copy of Standard
Doctrine named `Seedline`, listed as `Seedline Market`; or `meridiani`,
`coprates` or `safe_conduct`, the named source #1 imports as its configured
publisher. A House buys only a line whose rating scored above nothing; a copy
of Standard does.

After the listing the script makes sure the House holds hulls of its own (next
paragraph) and **restarts the world's unit**: a House shops once an IC month, a
month in which it found nothing stays closed until the next one or a restart,
and its first look was at an empty counter. The gateway holds every connection
across the restart. `--no-purchase` stops after the listing.

**Each House holds hulls of its own** (doc 47 cut CO.9). A House buys nothing
without titled hulls (its cap is the floor of 400 per mille of them, so three
for the first licence). In the Active boot #1 seeds every House three Drays at
Ceres Freeport with `@tacsim/port seed ceres_port dray <mark>=org:<House>`
(marks `MER-01` to `MER-03`, `COP-…`, `TYC-…`); the port's next fires lay
them up, dock them and title them to the House on its root scope, and the
script waits until `@asset/list owner=org:<House>` lists three. A mark seeds
once, so a second run seeds nothing new. Nothing of the Co-op's pool moves, so
`+coop/enrol` stays open. `--house-hulls <n>` changes the count (0 seeds
none), `--house-design` the design. Who may fly a House's hull is the
House's to grant: `@org/grant #<member>=<House> unit.deploy` (a holder of
`economy.account.post` on its root scope, an officer, may too). A store an
older bring-up LENT the Co-op's Drays to a House gets them handed back to the
Trust first.

**The fitting shop** (doc 47 cuts CO.6 and CO.13; doc 48 section 4.3). The
shop is an object, and `+core/fit` fits a hull only where it stands: a ship
docked at the berth it stands at, her captain on the deck beside her. In the
Active boot the script stands it at Ceres Freeport's Visiting Berth Gallery,
where the Co-op's Drays and the Houses' hulls dock (five ports have a room of
that name; the one `+atlas` heads `Ceres Freeport` is taken), and locks it to
#1, since a thing left in a room is otherwise anybody's to pick up. The gallery
is a provisional place, the owner's to move: `@teleport #<shop>=#<room>`.
Then #1 reads the counter from the gallery: `+core` must say where the shop
stands, and `+core/fit` and `+core/sell` must get past the place to the core
they were asked for. A refusal there stops the script with the unit stopped.
The document names `hardware.buy_back_permille` (500, the stories' rate: a
stored core sells back at half its catalog price), which is what composes
`+core/sell` and the player core resale (`+core/offer`); and the plain boot
mints the shop's till, Basin's factory-scope account, up to `--shop-till`
(5,000,000 minor: 50,000cr, four Class III cores' worth; nothing refills it but
the shop's own fees). Both figures are provisional. A second run on a box
brought up before this stands the shop too; its document names no buy-back and
is left as it is, since the rate is part of the launch's identity, so that box
has no `+core/sell` until its next wipe.

**The LLM check** (doc 44 section 8, step 8; Q-44-6, Q-44-48). On the started
unit, which has the provider keys, #1 asks a major NPC a question and starts a
simulator match against an AI squad, then reads `@llm/log`. There must be an
`ok` row for an `npc_dialogue_*` route and one for `tacsim_deliberate`, and
`@agent/show` must say the NPC's last turn was the model's. A reply alone
proves nothing: an NPC whose provider fails speaks its fallback line. A route
with no `ok` row stops the script with the box held back, since play does not
run without the LLM. `@llm/budget` and `@llm/dashboard` are recorded in
`<DATA_DIR>/bringup/llm-check.txt` (the ledger starts again at a restart).
`--llm-check` runs this step alone on a running instance; `--no-llm-check`
skips it.

Other switches: `--no-npcs`, `--shop-till <minor>` (the fitting shop's till; 0
funds none), `--no-seed` (no line rated or listed, so no
purchase), `--no-purchase`, `--no-start` (leave the unit stopped after the
Active boot's checks), `--no-systemd` (a rig with no unit: the bot's rig, CI;
it stops after the Active boot, and the rig starts its own world).
`scripts/launch-bringup-acceptance.sh` runs the whole thing on a scratch
instance with its own Redis: an interrupted run and its second run, a reset
and a second bring-up, and then the seed line and the purchase (`SEED=0`
leaves the long step out).
`scripts/bot-minds-lane.sh` is the bot's rig (doc 44 unit MW.19): a scratch
instance rendered with the dev boxes' switches, brought up with `--no-systemd
--no-seed`, and then played by two bots over SSH, one filing and listing a
mind, the other buying a licence and flying it. It needs no root, and the
nightly's `bot-minds-lane` job runs it.

**A second run after a pause waits five minutes.** A world booted more than
30 s after its store's last clock checkpoint runs the post-outage recovery
countdown (`[game].outage_freeze_threshold_s`, `outage_countdown_s`), and
refuses every world action until it ends. The bring-up's own boots follow each
other within seconds; a run started some minutes after a stopped one, or after
a reset's `--bootstrap-staff`, meets the countdown on its first boot, says so,
and waits it out.

### The sequence by hand

What the script types, and the reference for reading its transcript.

**What format 2 adds.** A format-1 document (`"format": 1`) composes the House
chain alone, exactly as before C1. A format-2 document adds a `market` block
(`instance/launch.json.example`): the clerk, the live character that runs
pending-charter settlement and paid-resale terminal steps; the Registry's
`registry_authority` (its organization, its `review` scope and 1 to 32
operators, in ascending order); and the `terms`: the personal Pin's price and
renewal price, the quote window, the personal renewal offer window (IC
seconds), the paid-resale offer window (real seconds) and the pending-charter
settlement window (IC seconds). The Active boot then composes the player market
after the House chain: personal filing and listing (v2 and v3), forks,
dependent filing, entitlements and their renewals, line updates, charter
transfers and pending charters, paid resale, Registry recall and revocation,
withdrawal, owner attestation and parent re-qualification. The boot checks that
the Registry organization exists, that its scope belongs to it, and that the
clerk and every operator are characters; it does not check their status or
their grants.

**Bring-up, from a fresh store** (C0 already requires one at the next deploy).
Every id below is the one your world printed; replace every id in the example.

1. Boot with no `launch_path`.
2. As #1, create the Republic and three system accounts: the Registry's, the
   counter's, and a faucet that only funds the House treasuries in step 3:

   ```
   @faction/create Republic
   @account/system launch.registry=tacsim.credit
   @account/system launch.venue=tacsim.credit
   @account/system launch.faucet=tacsim.credit
   ```

3. Create the three Houses (`Meridiani`, `Coprates`, `Tycho`). For each, with
   the publisher's character as `#<publisher>` (the tests use #1):

   ```
   @org/create Meridiani
   @org/scope create Meridiani=publication
   @account/open org:Meridiani/<publication scope>=tacsim.credit
   @org/grant #<publisher>=Meridiani roll.mind.publish scope=#<publication scope>
   @org/grant #<publisher>=Meridiani asset.title.transfer scope=#<publication scope>
   @org/grant #<publisher>=Meridiani economy.account.post scope=#<publication scope>
   ```

   `roll.mind.publish` is the House publication capability
   (`mush_economy::registry_filing::HOUSE_PUBLICATION_CAPABILITY`). Each
   treasury pays its House's filing fee (100cr) when the House files; the tests
   mint exactly one fee into each from the faucet of step 2, naming both by
   the account numbers the world printed
   (`@econ/mint <faucet account>=<treasury account> 10000`).
4. Create the Basin importer the hardware coordinates name, and the counter
   room, as `crates/tacsim/src/hardware/flow/launch.rs` (`setup_with`) and
   `crates/mush-server/src/world_task/submission_disposition/tests/player_market.rs`
   (`launch_world`) do:

   ```
   @dig Named launch counter
   @create Basin fitting shop
   @create Basin completed work
   @create Basin die depot
   @create Basin agent stock one
   @create Basin agent stock two
   @org/create Basin
   @org/scope create Basin=die-stock
   @org/scope create Basin=factory
   @vault/create HardwareStock0=container:#<die depot> owner=org:Basin scope=<die-stock scope>
   @vault/create HardwareStock1=container:#<agent stock one> owner=org:Basin scope=<die-stock scope>
   @vault/create HardwareStock2=container:#<agent stock two> owner=org:Basin scope=<die-stock scope>
   @account/open org:Basin/<die-stock scope>=tacsim.credit
   @account/open org:Basin/<factory scope>=tacsim.credit
   @facility/open <fitting shop>=2 core_integration core_refit
   @facility/owner <fitting shop>=org:Basin
   @asset/title #<fitting shop>=org:Basin scope=<factory scope>
   @econ/mint <faucet account>=<factory-scope account> 5000000
   @teleport #<fitting shop>=#<Ceres Freeport's Visiting Berth Gallery>
   @lock #<fitting shop>=#1
   ```

   The last three are the fitting shop's (doc 47 cuts CO.6 and CO.13). The mint
   funds the till the shop buys cores back from, which otherwise opens at 0
   (50,000cr, provisional). The teleport stands the shop where it fits hulls:
   until it stands in a room, `+core/fit` fits nothing. Five ports have a
   Visiting Berth Gallery; `@find Visiting Berth Gallery` lists them, and the
   one wanted is the one where `+atlas`, typed in it, heads its map
   `Ceres Freeport`. The lock keeps a player from picking the shop up. After the
   Active boot, `+core` typed in the gallery reads `The Basin fitting shop
   stands at Visiting Berth Gallery.`

   The second origin agent is the first character of a second login, which
   is not #1's (`keeper`): at the welcome screen,
   `create LaunchAgent <password>` makes that login and its character
   `LaunchAgent`. Then, as #1, for each of the two origin agents (#1 and
   `LaunchAgent`):
   `industry.core_die.issue`, `vault.deposit` and `vault.withdraw` with
   `scope=#<die-stock scope>`, and `industry.core.integrate` and
   `industry.core.refit` with `scope=#<factory scope>`, each by
   `@org/grant #<agent>=Basin <capability> scope=#<scope>`.
5. `@org/create Registry` and `@org/scope create Registry=review`.
6. Connected as `LaunchAgent` on that second login, create the clerk and the
   operator with `@newchar MarketClerk` and `@newchar RegistryOperator`
   (`@newchar` adds a character to the caller's own login, and a character
   name is letters, digits, `_` and `-` only, so no spaces). This keeps the
   clerk and the operator off #1's login, exactly as the tests place them
   (`launch_world`); the boot checks only that each is a character.
7. Write `launch.json` from `instance/launch.json.example` with
   `"mode": "initialize"` and the real ids. `registry_issuer` names the system
   principal the launch issues under (the example's `hardware.factory`); choose
   it once per world. `hardware.depot_stock` is the die depot's opening stock
   (doc 48 unit PL.7): a certified die takes its chain goods (instrument boards
   and strategic ore) from the depot when it is issued, and the origin's
   initialize action credits this stock once. The example's 112 t of boards and
   88 t of ore are one month of the full quota, provisional. Leave it out and the
   depot opens empty, so `+core/buy` refuses until the depot is stocked.
   `hardware.buy_back_permille` is the fitting shop's buy-back rate (doc 47 cut
   CO.13), per mille of a core's catalog price: the example's 500 is the
   stories' rate, provisional. Leave it out and the world composes neither
   `+core/sell` nor the player core resale (`+core/offer`); it is part of the
   launch's identity, so it is named now or at the next wipe.
8. Make `launch_path` live for that instance (the owner's choice, above) and
   boot. It boots Initialize.
9. For each operator, as #1:

   ```
   @org/grant #<operator>=Registry roll.registry.recall scope=#<review scope>
   @org/grant #<operator>=Registry roll.registry.revoke scope=#<review scope>
   @org/grant #<operator>=Registry roll.registry.inspect scope=#<review scope>
   @org/grant #<operator>=Registry roll.registry.fine scope=#<review scope>
   @org/grant #<operator>=Registry roll.registry.claims scope=#<review scope>
   @org/grant #<operator>=Registry roll.registry.seize scope=#<review scope>
   @org/grant #<operator>=Registry roll.registry.forfeit scope=#<review scope>
   ```

   The third grant lets the operator read a hull with `@registry/inspect #<hull>`. The fourth
   lets them fine the holder of a hull an inspection found ungoverned with
   `@registry/fine #<hull> <amount>` (the amount in credits, up to
   `[tacsim.minds].fine_cap_minor`); the fine is one obligation on the holder's account, due
   at once, paid to the Registry's levy account. The fifth lets them read the quirk claims
   authors have filed with `@registry/claims`; a claim is testimony, and only an inspection
   establishes anything.
   The sixth lets them seize the core of a hull
   whose latest inspection found it ungoverned, grey or heirloom, with `@registry/seize #<hull>`
   (the inspection at most `[tacsim.minds].seizure_inspection_max_age_ic_days` old): the core
   stays fitted, its title carries the Registry's claim and the hull flies the drive ROM. The
   seventh lets them take the core's title for the Registry with `@registry/forfeit #<hull>`, once
   `[tacsim.minds].seizure_hold_ic_days` have passed.

10. As #1, the three industry initialize actions, `+act initialize-core-die-stock
    with {}`, `initialize-core-factory` and `initialize-core-refit` the same
    way, and then `+act roll-initialize-commerce with {}`, last. Each answers
    `Action accepted.` and then `Action committed.`. The Roll's goes last
    because once it has landed the world boots only Active: the Initialize
    boot's preflight wants untouched commerce records
    (`commerce initialization preflight: commercial records disagree`), so a
    bring-up that stopped after it could not come back for the other three.
11. Set `"mode": "active"` and restart.
12. As #1, read `@mind/launch`. After the launch help (several lines), one line
    beginning `Player market:` states the player market's prices and windows.
    The last line names every operator in ascending order, in one line:
    `Registry operators: #<op> ready.`, or with two operators
    `Registry operators: #<a> ready, #<b> ready.`. An operator shown with
    `lacks` and one or more of `recall`, `revocation`, `inspection`, `fine`, `claims`, `seize`
    and `forfeit` (for example `lacks forfeit`, or
    `lacks recall, revocation, inspection, fine, claims, seize and forfeit`)
    is missing those step-9 grants (re-run each `@org/grant` it names), or the
    Registry is suspended or its scope retired.

**Also:**

- The operators default to one, the owner's staff character: step 6's
  `RegistryOperator`, or any other character the owner names except #0. The
  clerk is a character of its own and never #1 (the document refuses #0 and
  #1 as the clerk).
- Retiring the Registry's `review` scope (`@org/scope retire Registry=#<scope>`)
  or suspending the Registry organization is the kill switch for recall and
  revocation: both stop being offered at once, and the world still boots.
- Destroying an operator or the clerk object refuses the next boot, as a
  destroyed House publisher does, so edit `launch.json` first.
- Every price and window in the example is a provisional default (17g §1
  ruling 6). Personal term and Grace (90 and 3 IC days), the Registry levy (5%)
  and the filing fee (100cr) are doc 17's and are not in the document.
- A terms change reboots: with the market still empty, an initialized world
  whose `launch.json` changes `price_minor` and `renewal_offer_ic_seconds`
  boots Active on the new terms, `@mind/launch` prints them, and every offer
  is listed as before (`named_launch_market_terms_change_across_a_reboot`).
  A change after filings, listings, quotes or licences exist is untested:
  those records pin the exact policies they were made under, so treat a
  terms change on a world in play as needing a fresh store until it is
  measured.
- A world initialized under format 1 is not promised to boot under format 2:
  start the market on a fresh store. A reset removes the world the ids name;
  `scripts/reset-instance.sh` comments `launch_path` as it wipes, and the
  bring-up script starts again from step 1.

**House procurement (doc 17h cut M8f), optional.** A named House buys mind licences from the
player market's listings once per IC calendar month through a procurement agent. The bring-up
script does steps 1 to 5 for all three Houses (each agent on a login named `<House>Agent`, a
member of the Republic, the policy's `standing`; each root-scope treasury funded with one
month's budget). A policy alone buys nothing. A purchase also needs:

- **titled hulls**: the House's cap on one charter is the floor of `cap_permille` (400) per
  mille of the hulls titled to its organisation, counted among the port maps' hulls, the yards'
  and the commissioned ships, so three hulls for the first licence;
- **money in the root-scope treasury**: the account of the House's organisation on its ROOT
  scope, not the `publication` treasury its filing fee comes from;
- **a rated line listed on the player market** whose rating scored above nothing. The House
  counter's own listings are not read.

A House shops once an IC month. A month in which it found nothing to buy stays closed until
the next one or a restart of the world, so a line listed later in the month waits. For each
House that should buy, before booting with the policy:

1. Create the agent as a character on an operator-held login account of its own (never #1's, the
   clerk's or an operator's: the Quote refuses two characters of one account, so its account must
   differ from every seller's). The login is NEVER played: the agent only ever sees the
   `tacsim_procurement` offer the tick queues for it and that offer's refusals.
2. Stand it in the venue room (the counter): the market's Quote, Fund and Grant need it there.
3. As #1: `@org/grant #<agent>=<House org> roll.holder.org limit=<monthly budget in minor>` on the
   House's root scope (no `scope=`), so the grant itself caps any one buy at the month's budget.
4. With a backing faction, make the agent a member of it (the standing rules read membership).
5. Add a `procurement` entry to `launch.json`: `{"org", "scope" (the House org's ROOT scope),
   "agent"}`, and optionally `budget_minor_per_ic_month`, `cap_permille`, `standing` and `roles`
   (`sealed`, `open`, `open_resale`). The boot refuses an agent that is not a live character, a
   scope that is not the House's root and a faction that does not exist. `[tacsim.procurement]`
   holds the budget's and the cap's defaults.

A purchase whose Grant and Refund both keep failing (for example a revoked agent) pages
`escrow held` in the server log; staff settle that escrow by hand.

**House owner attestation (doc 17h cut M8h).** A House filing's free owner licence runs for the
House term (365 IC days) and lapses unless it is attested within Grace after the term ends. The
`tacsim.house_attestation` tick attests each due House filing unattended, as the House's
attestation agent, so the term renews every 365 days. Without an agent, a House's filings lapse
at the end of their first term. For each House:

1. The agent is the House's procurement agent when the House has a `procurement` entry; nothing
   more is needed for it but step 3. Otherwise create one as for procurement step 1 (a character
   on an operator-held login account of its own, never played), and name it in that House's
   `launch.json` entry as `"attestation_agent": <dbref number>`. Naming a different character
   beside a procurement agent refuses the boot, as does an agent that is not a live character.
2. It need not stand anywhere: the attestation is not a market step.
3. As #1: `@org/grant #<agent>=<House org> roll.holder.org scope=#<House scope>` on the House's
   scope (the `scope` of its `launch.json` entry, where its filings were made). The attestation
   moves no money, so a procurement agent's `limit=` grant also attests, but only when that grant
   covers the House's scope.

An agent without the grant pages `grant` in the server log
(`tacsim.house_attestation.refused`) and attests nothing. A House filing that flew on an
ungoverned core during its term is never attested: it logs
`tacsim.house_attestation.unattestable` once and lapses, which is the consequence.

Registry operators recall a filed revision with `@registry/recall <filed>` and revoke a licence
term with `@registry/revoke <licence>` (17g C2d). Anyone the deployment does not name, or whom staff
have not granted both capabilities, gets the same refusal as for a number that does not exist; check
readiness with `@mind/launch` as #1. `@mindrenewal` and `@housemindrenewal` remain the renewal
service's own commands; players use `+minds/renew`.
