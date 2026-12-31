# rustmush operations guide

How to run, back up, restore, and migrate a rustmush server. Redis 8+ is the
authoritative persistent store (PLAN.md "Persistence"); the in-process world
is a full read cache. Everything here assumes the M2 wiring: `mushd` +
`mushd.toml` + one Redis instance.

## The durability model in one paragraph

Every processed command's world mutations are written to Redis immediately
as **one atomic `MULTI`/`EXEC` transaction** (write-through, per command — no
timer batching). Durability-critical operations (account and character
creation) do not even confirm to the player until Redis has acknowledged the
batch. Batches flow through a single ordered writer, so an acknowledged
batch implies every earlier batch landed too. Consequences:

- **`kill -9` is safe.** Restart `mushd` and the world reloads from Redis.
  In the steady state (Redis keeping up, which a local instance always
  does) at most the single in-flight command is lost — there is no
  dirty-flush window and no replay machinery. The precise worst case:
  batches queue briefly in the single ordered writer, so if Redis is
  *stalled* (e.g. mid-BGSAVE on a slow disk) at the moment of the kill, up
  to the writer's small bounded queue (64 command batches) of
  already-confirmed commands can be lost. Durability-critical operations
  (account/character creation) are outside even that window — they do not
  confirm until Redis acks.
- **Disk durability is Redis's AOF policy**, not the server's problem — see
  below. The `EXEC` ack means Redis applied the batch; `appendfsync`
  controls when it hits disk.
- If Redis goes down mid-game, `mushd` enters **read-only mode** (below)
  rather than diverging; it never boots without its store (`[store].store =
  "memory"` is the explicit throwaway escape hatch).

## Running Redis

Dev (any machine with Docker):

```bash
docker compose up -d redis        # repo-root docker-compose.yml: redis:8, AOF everysec, volume
```

Windows without Docker: [Memurai](https://www.memurai.com/) (Redis 8-based
native builds) or Redis inside WSL2. No local option at all? Tunnel to a
disposable remote instance: `ssh -N -L 6379:127.0.0.1:6379 you@your-vps`.

Production (Ubuntu LTS, same box as mushd): distro/packaged Redis 8 under
systemd, bound to a **per-instance Unix domain socket** (no TCP port) so
unrelated local users and co-located services cannot reach the store.
Recommended `redis.conf` baseline (`deploy/dev1/redis-dev1mush.conf`):

```conf
port 0
unixsocket /run/redis-dev1mush/redis.sock
unixsocketperm 660
protected-mode yes
appendonly yes
appendfsync everysec        # or: always (see next section)
save 3600 1 300 100 60 10000   # default RDB save points, kept as the backup layer
```

Run the instance's Redis unit with `RuntimeDirectory=redis-<inst>mush`,
`RuntimeDirectoryMode=0750`, `StateDirectoryMode=0700`, `User=redis`, and
`Group=<instance-redis-group>` (`Group=mush` on the `dev1`/`dev2` dev boxes; a
dedicated per-instance group in production). Point `mushd.toml` at it:

```toml
[store]
store = "redis"                                       # default
redis_url = "redis+unix:///run/redis-dev1mush/redis.sock"
# (or TCP for dev/Docker: redis://[user:pass@]127.0.0.1:6379[/db])
receipt_policy = "applied"                            # or "host_power_loss" (strict AOF validation)
```

`mushd` fails fast at boot when Redis is unreachable — deliberately. Fix the
store; don't run without one.

## AOF: `everysec` vs `always`

| policy | loss window on a **host** crash | cost | use when |
|---|---|---|---|
| `appendfsync everysec` | up to ~1s of acknowledged writes | negligible | recommended default |
| `appendfsync always` | none | fsync per write batch; noticeably slower commands | zero-loss pedantry, small games |

A crash of `mushd` alone never loses acknowledged writes under either
policy — Redis is a separate process and already holds the data. The AOF
window only matters when the whole machine (or Redis itself) dies. Keep
`appendonly yes` in all cases; RDB snapshots alone would widen the crash
window to minutes.

The configured receipt promise makes that distinction executable:

- `receipt_policy = "applied"` is the default. An acknowledgement means the
  live Redis process applied the write; the configured AOF window still
  applies to host power loss.
- `receipt_policy = "host_power_loss"` refuses writable boot unless Redis
  reports `appendonly yes`, `appendfsync always`, and
  `no-appendfsync-on-rewrite no`. The Redis ACL used by rustmush must permit
  read-only `CONFIG GET` for those settings. rustmush never silently weakens
  this selected promise.

## Whole-instance backup and restore (doc 52)

One command writes one archive of everything an instance needs to stand back
up; a timer runs it every four hours; a second box fetches the archives,
restores one beside nothing that matters, and proves it is whole. The tool is
`deploy/backup/rmbak.py` (Python 3, standard library only); the design, what a
cut of a live instance can and cannot promise, and the owner's open questions
are in [doc 52](design/52-instance-backup-and-restore.md).

> **State (2026-11-23).** Installed on conclav.io since the merge of PR #778:
> `rustmush-backup.timer` backs dev1 and dev2 up every four hours into
> `/var/backups/rustmush`, 18 kept of each. dev1's first archive was restored
> on conclav.dev and checked (doc 52 §7.8). **The copy to conclav.dev is in
> place too**: the owner ran its three commands the same day, and
> `rustmush-backup-pull.timer` there fetches and verifies new archives fifteen
> minutes after each backup, keeping the newest 18 and one a day for 30 days.
> Password logins are off on conclav.io's admin port. Before any redeploy or wipe, `rmbak.py backup <instance>` by hand is
> the snapshot to take: it takes the store while the instance runs and proves
> what it took.

### What an archive is, and what it promises

`<instance>-<UTC>-<commit8>.rmbak.tar.zst`, in `/var/backups/rustmush`, root's,
mode 0640 to the group `rmbackup` (0600 where that group does not exist):

| Inside | What |
|---|---|
| `manifest.json` | the instance, host and commit; the wall time and the IC clock's last checkpoint; every member's size, mode and SHA-256; the **facts** of the store (below) |
| `redis/dump.rdb` | the store at one instant: one Redis fork |
| `data/` | the data directory without `logs/`: the ledger archive tier (**money**), the quarantine spool, the four key families, the SSH host key, `launch.json` |
| `config/` | `instance.env`, the rendered `mushd.toml`, the unit files and the Redis config as installed |
| `build/` | the commit stamps, **both binaries**, the help files, the deploy directory and the deploy's scripts: everything `deploy.sh` reads |

Never in it: the provider keys (`/opt/rustmush/<inst>/<inst>.env`), the staff
password file, the logs, the native TLS pair, and anything that is the box's
and not the instance's (Caddy, the doorway, the client downloads).

**The promise.** The store is what one Redis fork saw between two commands, so
every transaction is whole; every file beside it is exactly as it was at that
instant (the backup copies them after the fork and takes the whole cut again
if any of them changed meanwhile). It is the state a `kill -9` of the server
at that instant would have left, which the server already boots from. Nobody is
paused and nothing is announced: a command still queued in the server at that
instant is not in it, exactly as after a crash.

**The facts** are derived from the snapshot itself (the backup loads its own
`dump.rdb` into a scratch Redis): key counts and a digest for each key family,
every ledger's first and last seq and a digest of its entries across the store
and the archive tier, each instrument's sum of posted balances, the IC clock's
checkpoint. A restore derives them again from what it loaded, **before the
server starts**, and refuses on any difference.

### The commands

Run as root. On a box where it is installed the tool is
`/usr/local/lib/rustmush-backup/rmbak.py`; from a tree it is
`deploy/backup/rmbak.py`. Below, `rmbak` stands for `python3 <that path>`.

| Command | What it does |
|---|---|
| `rmbak backup <instance>` | one archive, now; prints its path. `--dest <dir>` writes elsewhere |
| `rmbak run` | what the timer runs: every instance in `INSTANCES`, one after another; prune; `status.json` |
| `rmbak status` | the timer, the last run, the newest archive of each instance; exits non-zero when one is stale or failed |
| `rmbak show <archive>` | the manifest in brief: when, which commit, the ledgers, the sums |
| `rmbak verify <archive>` | every member against its checksum |
| `rmbak verify --deep <archive>` | that, then the snapshot loaded into a scratch Redis and the facts derived again |
| `rmbak pull` | on the box that fetches: new archives, each verified deeply before it is kept |
| `rmbak restore <archive> --as dev4` | a **copy**: its own Redis, units, directories and loopback ports |
| `rmbak restore <archive> --in-place --yes` | the store and data back under the instance's **own name** (the bad day, below) |
| `rmbak check <instance>` | a restored instance boots, answers and agrees with its manifest |
| `rmbak remove <instance> --yes` | take a restored copy away (it refuses anything that is not one) |
| `rmbak tree <archive>` | lay the archive's slice of the build tree (both binaries and everything `deploy.sh` reads) on a box that has lost its own |

`/etc/rustmush-backup.conf` holds the rest, every key with its default written
out (`deploy/backup/backup.conf.example`): `INSTANCES`, `BACKUP_DIR`, `KEEP`
(archives kept an instance, 18), `SECRETS` (`in-archive`, or `apart`: the key
families and the host key are left out and listed with digests), `BINARIES`
(`yes`; `no` makes a 2.7 MB archive that needs `restore --binaries <dir>`),
`MAX_AGE_HOURS` (9), and the pull's `PULL_SSH`, `PULL_DIR`, `PULL_KEEP` (18),
`PULL_KEEP_DAILY_DAYS` (30), `PULL_DEEP` (`yes`).

**What is kept** (the owner's ruling of 2026-11-23, doc 52 Q-52-2). On the box
that takes the backups: the newest 18 of each instance, three days. On the box
that fetches them: the newest 18, and beyond those **one archive a UTC day, the
day's last**, for the 30 days up to the newest archive's own day: about 45 an
instance. The month is counted back from the newest archive held, not from
today, so a backup that has stopped never ages its history away. Either box can
run either rule (`KEEP_DAILY_DAYS` is 0 on the taking side).

### Installing it, and the timer

On the box that takes the backups, from a deployed tree that carries
`deploy/backup/` (or from a copy of that one directory, shipped by hand, on a
box whose instances were deployed before it existed):

```bash
bash /opt/rustmush/<inst>/build/deploy/backup/install.sh take   # the tool, the conf, the units; enables nothing
editor /etc/rustmush-backup.conf                                # INSTANCES=dev1 dev2
systemctl start rustmush-backup.service                         # one run by hand
python3 /usr/local/lib/rustmush-backup/rmbak.py status
systemctl enable --now rustmush-backup.timer
```

- **The interval is one line**, `OnCalendar=*-*-* 00/4:20:00` in
  `rustmush-backup.timer`: every four hours at twenty past, clear of the ledger
  archive pass's window (03:00 to 04:00 UTC). Change it on the box with
  `systemctl edit rustmush-backup.timer`: an `[Timer]` section, an **empty**
  `OnCalendar=` line (it clears the shipped one), then the new one.
  `systemd-analyze calendar '<expression>'` reads an expression back;
  `systemctl list-timers rustmush-backup.timer` shows the next run. Keep
  `MAX_AGE_HOURS` above twice the interval.
- **One run does the instances in turn**, so two are never forked at once; a
  run still going when the timer fires again is not started twice; a run by
  hand and the timer's cannot overlap (a lock on the backup directory).
- **It prunes** to `KEEP` archives an instance, and only behind a good backup:
  while an instance's backups fail, nothing older of it is deleted.
- **It fails loudly, and someone still has to look.** A failed instance makes
  the unit `failed` (`systemctl --failed`), with the reason in the journal at
  `err` (`journalctl -u rustmush-backup -p err`) and in
  `/var/backups/rustmush/status.json`; `rmbak status` exits non-zero; and the
  pull on the other box fails, both on the far side's reported failure and on
  an archive older than `MAX_AGE_HOURS`. There is no pager behind these (doc
  52, Q-52-6).
- **A backup that breaks an invariant is written and fails.** If a snapshot's
  balances do not sum to zero, a ledger has a hole, or the quarantine spool
  holds a record, the archive is kept (it is evidence, and the best copy there
  is) and the run fails with the reason. During an integrity incident
  ("Deterministic failure" below) such an archive is the incident's evidence
  and never the last known-good backup; pruning stops until a backup is good
  again.
- The unit runs at the lowest CPU and I/O priority, writes one directory and
  has no network: an archive in the making cannot leave the box.

### The copy to a second box

The box that restores **pulls**: `rmbak pull`, run by
`rustmush-backup-pull.timer` fifteen minutes after each backup. Its key's only
use on the far side is a forced command, `backup-serve.sh`, which answers
`list`, `status` and `fetch <name>` and nothing else.

**Setting it up is three commands, and the owner runs them**: they make an SSH
key, turn password logins off on the admin port, and add a firewall rule, and
no session of Claude's changes a box's login or firewall settings. Each prints
the next one with the value it needs already in it (doc 52 §5 has every step).

```bash
# 1. on conclav.dev (after `install.sh pull`): makes the key, prints command 2
bash /usr/local/lib/rustmush-backup/pull-key.sh
# 2. on conclav.io (after `install.sh take`): password logins off and proved off, then it WAITS for a
#    key login from your own box in a second terminal; then the key's one line and one ufw rule; prints command 3
bash /usr/local/lib/rustmush-backup/pull-access.sh '<the public key line command 1 printed>'
# 3. on conclav.dev: trusts conclav.io's host key only if it has that fingerprint, sets PULL_SSH,
#    runs one pull, enables the pull timer
bash /usr/local/lib/rustmush-backup/pull-key.sh --finish <the fingerprint command 2 printed>
```

Command 2 stops, and puts sshd back as it was, if `sshd -t` refuses the config,
if `sshd -T` still reads passwords on, if the running sshd still offers a
password, or if the key login is not confirmed. It adds the ufw rule (TCP 2222
from `50.6.20.140`, conclav.dev's own address, and nothing wider) only if ufw
does not already admit that port from anywhere. To undo it: remove
`/etc/ssh/sshd_config.d/00-rustmush-no-passwords.conf` and `systemctl reload
ssh`; empty `/var/lib/rmbackup/.ssh/authorized_keys`; `ufw delete allow from
50.6.20.140 to any port 2222 proto tcp`.

The owner ran all three on 2026-11-23. conclav.io's sshd reads passwords off
(`sshd -T`), its ufw already admitted the port so no rule was added, and
conclav.dev fetched and verified the four archives there were. A box set up
later starts from command 1 in the same way; until its command 2 has been
run, its admin port takes whatever logins it took before.

**Is it healthy?** `rmbak status`, on either box, exits non-zero when it is
not. It judges a box by the part its conf says it plays: a box whose
`INSTANCES` names an instance must have its backup timer enabled and a fresh,
good archive of each; a box whose `PULL_SSH` is set must have its pull timer
enabled and a fresh archive of every instance the far side reports.

By hand, until then, an archive travels through a session's own root access;
it is one file, and `rmbak verify` on the far side proves the transfer:

```bash
scp -P 2222 root@conclav.io:/var/backups/rustmush/dev1-<UTC>-<commit8>.rmbak.tar.zst .
scp dev1-<UTC>-<commit8>.rmbak.tar.zst root@conclav.dev:/var/backups/rustmush-pulled/
```

### Restoring a copy and checking it (conclav.dev)

```bash
rmbak show    /var/backups/rustmush-pulled/dev1-<UTC>-<commit8>.rmbak.tar.zst
rmbak restore /var/backups/rustmush-pulled/dev1-<UTC>-<commit8>.rmbak.tar.zst --as dev4 --cpus 24-31
rmbak check dev4 --wait-unfreeze                   # add --staff <login> --password-file <file> for a staff session
rmbak remove dev4 --yes
```

`restore --as` reads the archive whole first, refuses a name that is not an
earlier restored copy (`--replace` takes one's place), and makes
`/opt/rustmush/dev4`, `redis-dev4mush`, `dev4mush-server` and
`dev4mush-gateway@a`. The copy binds `127.0.0.1` only (SSH 16892 and web 16893
unless `--ssh-port` and `--web-port` say otherwise), has the LLM and Discord
off and an empty environment file, and its units do not restart: a copy never
spends on a provider, never speaks on Discord, never answers the public
internet, and a copy that will not boot stays down and says why. The store is
compared to the manifest before the server starts; on a difference nothing
boots. `--cpus 24-31` keeps the copy off the cores the nightly soak holds
(07:17 to about 11:00 UTC).

`check` then holds the running copy to its manifest: the units; this boot's log
(`world loaded from store` with the manifest's object count, no line at ERROR,
none of the boot's refusals, the geology key matching its pin); `healthz`; the
store again (every ledger whole, every instrument zero, each ledger's archived
entries still there entry for entry); and the clock (next section). With a
staff login it also proves an archived login works and asks `@tacsim/time`,
`time`, `@stats` and `@tacsim/port status` (the readiness report: its
`geology:` line must read `pinned … [ready]`, and any line that is not ready
is named). `--wait-unfreeze` waits the countdown out and sees the clock run
on, with a login or without one (it reads the thaw from the copy's store).

Two things `check` knows about a restored world, both learned from dev1's
(doc 52 §7.8):

- **An ERROR the live instance logs too is the live world's, not the
  restore's.** A backup records the live server's distinct ERROR lines since
  its boot in the manifest (`rmbak show` prints them), and `check` fails only
  on an ERROR that is not among them. For an archive that lists none, give it
  the live log: `--known-errors <file of the live server's log lines>`
  (`journalctl -u <inst>mush-server -g ERROR -o cat > file`).
- **`healthz` answers 503 while the world is frozen in its countdown**
  (`world_ok=false`; a frozen world does not tick). `check` passes that only
  with `store_ok`, `integrity_ok` and `server_ok` true, and requires 200 after
  the thaw. The live servers do the same after any restart more than thirty
  seconds after their last checkpoint: a monitor on `healthz` reads five
  minutes of "down".

It writes `check-report.json` beside the copy's config and exits non-zero
on any failure.

**Measured on conclav.dev** (dev3's archives, 109 MB, a store of 4,905 to
16,099 keys): a backup 8.6 to 9.1 s; `restore --as` to a served copy **2.8 to
4.1 s**; `check` 1.1 to 1.3 s, and five minutes more to watch the thaw; a
wiped dev3 restored in place, started and checked in **8.7 s** (2.3 s the
restore, 5.1 s `deploy.sh`, 1.3 s the check).

**Measured on the real thing, 2026-11-23** (doc 52 §7.8): on conclav.io the
timer's unit took dev1 in 53 s and dev2 in 27 s (113 MB each, about 29,000
keys), at the lowest priority, with no lagging loop in either server's log and
a 7 ms fork. dev1's archive, carried to conclav.dev, **restored to a served
copy in 5.4 s** and passed every check: 1,070 objects, all 8 ledgers entry for
entry, frozen at the archive's last clock checkpoint to the second, thawed
five minutes later with the clock running on from there.

To look at a copy by hand, tunnel to it and log in with an account of the
archived world: `ssh -L 16892:127.0.0.1:16892 root@conclav.dev`, then
`ssh -p 16892 <account>@127.0.0.1`.

### A box builds its own deploy

Since 2026-11-23 (the owner: "let's install node on both boxes so they can do
their own full builds ... so my windows box isnt in the loop") nothing a deploy
needs is built on, or shipped from, another machine.

```bash
bash deploy/vps-runner/build-tools-install.sh          # once a box: Node 22.23.5, pinned and verified, into /usr/local
COMMIT=main JOBS=4 bash deploy/redeploy/stage-source.sh dev1 dev2   # the tree tar and the web client's tar, made here
COMMIT=<sha8 it printed> JOBS=4 bash deploy/redeploy/stage-build.sh dev1   # both halves, beside the live tree
```

- `build-tools-install.sh` (also `WITH_BUILD_TOOLS=1 provision.sh`) downloads
  the official linux-x64 Node tarball from nodejs.org, checks it against the
  SHA-256 pinned in the script (the value in that release's `SHASUMS256.txt`),
  unpacks it root-owned under `/usr/local/lib/nodejs` and links `node`, `npm`
  and `npx` into `/usr/local/bin`. It adds no apt source. To move to a newer
  Node 22, change the version and the digest together and run it again.
- `stage-source.sh` keeps a clone of the public repository in the build user's
  `~/rustmush-stage`, takes `git archive` of the commit, builds the web client
  there (`npm ci`, the picture's WebAssembly, Vite) and leaves
  `<instance>-tree-<sha8>.tar` and `<instance>-dist-<sha8>.tar` where
  `stage-build.sh` reads them. Root runs it and builds nothing: git, npm and
  cargo run as `ghrunner`, so no package's script runs as root. It changes
  nothing live. On a box whose live tree predates the script, run a copy of it.
- **3D asset work stays on the owner's Windows box, by design** (the owner,
  2026-11-23: "my windows box will stay in the loop for 3d asset management
  where the raw assets are required"). The raw packs, the Unity project and
  the bake steps (`scripts/unit-bake`, `ship-bake`, `planet-bake`,
  `ground-extract`) are never on a box: install no asset tooling there and move
  no raw asset there, and the pack models never go in the public repository.
  A box build consumes only the **baked** output, and gets it from its clone of
  the repository at the commit it builds: the 60 model files under
  `crates/mush-pixel/models/`, the looks under `crates/mush-pixel/looks/`, the
  content packs under `crates/tacsim/content/`. A changed model reaches a box
  as a commit. The Unity client is built on the Windows box too and is not
  part of a server deploy.

Proved on conclav.dev from a clean checkout: sources and web client 25 s, both
release binaries 324 s into an empty target at 20 jobs, no warning (doc 52
§7.7). conclav.io's build of both halves is about 25 minutes at four jobs.

### The IC clock after a restore

A restore is an outage as long as the archive is old ("Outages", below). The
restored world **freezes at the archive's last clock checkpoint** (at most a
second before the cut on a busy world, ten on an idle one), counts down
`[game].outage_countdown_s` (five minutes) with world actions paused, and
then runs on **from that same IC second**. The boot logs
`boot_outage=OutageFreeze`; `@tacsim/time` reads `frozen at IC <second>`,
the manifest's `ic_checkpoint_unix`.

- The time the archive spent on disk is discarded. Nothing catches up, and
  everything keyed to IC time agrees with the store, which is of the same
  instant. After a restore in place the game calendar is behind where it would
  have been by the length of the outage, as after any long outage.
- What is keyed to the wall clock ran on: web session tokens, tempbans and link
  codes expire by real time, so a restore of a week-old archive comes up with
  every web login expired.
- A restore within thirty seconds of the cut re-anchors silently, with no
  freeze (`boot_outage=SilentReanchor`).
- A box whose clock is behind the archive's would measure no outage; `check`
  fails a copy whose clock reads earlier than the manifest's.

### The bad day: an instance's store and data back in place

For dev1 on conclav.io, or on a box rebuilt in its shape. Read it through once
first; every step prints what it did, and nothing here deletes the state it
replaces. It needs the archive and the tool (`deploy/backup/rmbak.py`, one
file) and, on a box that has lost the instance, Redis from packages.redis.io
with its modules, python3 and zstd; it needs no repo, no build and no
toolchain, because an archive carries both binaries and everything
`deploy.sh` reads.

1. **Pick the archive.** `rmbak show <archive>` for the newest; the name carries
   the commit. `rmbak verify --deep <archive>` on the box it will be restored
   on: this is the moment to learn it is bad.
2. **The tree, with the world held.**
   - A box that still has the instance installed at the archive's commit:
     nothing to do.
   - A box that has lost its tree, or the whole instance: `rmbak tree <archive>`
     lays `/opt/rustmush/<inst>/build` from the archive (it refuses a directory
     that is not empty), then put the provider keys back
     (`/opt/rustmush/<inst>/<inst>.env`, root 0600: they are never in an
     archive, and the server unit will not start without the file), then
     `SERVER_HOLD=1 bash /opt/rustmush/<inst>/build/deploy/<inst>-split/deploy.sh`:
     the units, Redis and the rendered config, the world held down.
   - An archive written with `BINARIES=no` carries no binaries: stage and build
     the tree at its commit as
     [`deploy/README.md`, "Wipe and redeploy"](../deploy/README.md#wipe-and-redeploy)
     does (`deploy/redeploy/stage-build.sh`; about 25 minutes on conclav.io).
3. **Stop both halves** (`restore --in-place` refuses while either runs):
   `systemctl stop <inst>mush-server <inst>mush-gateway@a <inst>mush-gateway@b`.
4. **Restore**: `rmbak restore <archive> --in-place --yes`. It moves the data
   directory that is there to `data.pre-restore-<UTC>` beside it and the Redis
   files that are there to `/var/lib/redis-<inst>mush.pre-restore-<UTC>`,
   places the archive's data, loads the store into the instance's own Redis
   (with the append-only log off, then on: see the caveat below), and compares
   the facts. On a difference it stops; the server has not been started.
5. **Start it as a deploy does**: `rm -f /opt/rustmush/<inst>/server.hold`,
   then `bash /opt/rustmush/<inst>/build/deploy/<inst>-split/deploy.sh` (it
   renders `launch_path` from the restored `launch.json` and starts the
   server and a gateway generation).
6. **Check**: `rmbak check <inst>`, then a login. After an outage of thirty
   seconds or more the world is frozen for five minutes (above): tell the
   players, and expect `healthz` to answer 503 until the thaw. `@tacsim/port status` is not answered until the thaw, and for a
   minute after any boot some `site` lines read `its ground is still being
   mapped. [missing]`; ask again.
7. Reload Caddy if the box is new, and delete the two `pre-restore-<UTC>`
   directories once the restored world has been looked at.

Rehearsed twice on conclav.dev, on dev3 while its Registry was rating a line
(doc 52 §7.5). Wiped (`reset-instance.sh`, and the host key deleted) and
restored onto itself: steps 4 to 6 took **8.7 s**. With the units, Redis,
config, tree and data all removed, from the archive alone: steps 2 to 5 took
**22.5 s** to a served world (15.1 s the tree and the held deploy, 2.4 s the
restore, 5.0 s `deploy.sh`), and the check then waited out the five-minute
countdown. Both times the SSH host key came back with the fingerprint it had,
and every ledger entry for entry.

### Proving the check has teeth

`deploy/backup/test_rmbak.py tamper <archive> <case> <out dir>` writes a
damaged copy of an archive; `rmbak verify`, `verify --deep` or `restore` must
then refuse it. The cases, each proved against a real dev3 archive (doc 52
§7.3): a flipped byte, a truncation, a changed, missing or extra member
(`verify` refuses); and, with every checksum rewritten to match the damage, a
balance raised, a journal chunk or its last entry deleted, a login added, the
clock moved back, an archive-tier segment removed or flipped (`verify --deep`
and `restore` refuse by name). Two further cases also replace the manifest's
facts with the damaged store's own, and are refused by the invariants alone.
`python3 -B deploy/backup/test_rmbak.py` runs every case against a small
synthetic instance; CI runs it on every pull request.

One damage is **not** caught: a key file other than the geology key that was
already wrong when the backup read it. Its checksum protects it from then on.

### The throwaway instances on conclav.dev: dev3 and dev4

The owner's word of 2026-11-23 lets dev3 and dev4 stand on conclav.dev for
this work. Both bind loopback only. They share the box with the GitHub runner
(`/home/ghrunner/actions-runner`), the gate's Redis on 6799 and the nightly
soak (cores 0 to 23, 07:17 to about 11:00 UTC): start nothing heavy in those
hours, and keep a copy on cores 24 to 31 (`restore --cpus 24-31`).

- **dev3** is the source: a deploy-shaped instance at a commit of `origin/main`,
  made from a copy of `deploy/dev2` and `deploy/dev2-split` with `dev2` renamed,
  ports 16792 (SSH) and 16793 (web), `EXTERNAL_IP` pinned to `127.0.0.1` in its
  `deploy.sh`, `LLM_ENABLED=false`, brought up by
  `deploy/instance/launch-bringup.py`. Its staff login is `keeper`, its password
  a random one in `/root/dev3-keeper.pw` (root 0600, never printed).
  - stop: `systemctl stop dev3mush-server dev3mush-gateway@a dev3mush-gateway@b`
  - start: `systemctl start dev3mush-gateway@a` (its `Wants=` starts the server)
  - remove: `systemctl disable --now dev3mush-server dev3mush-gateway@a dev3mush-gateway@b redis-dev3mush`,
    then `rm -rf /opt/rustmush/dev3 /var/lib/redis-dev3mush /var/lib/dev3mush-gateway
    /etc/redis/redis-dev3mush.conf /etc/systemd/system/dev3mush-* /etc/systemd/system/redis-dev3mush.service
    /root/dev3-keeper.pw` and `systemctl daemon-reload`.
- **dev4** is whatever `rmbak restore --as dev4` last made. Stop:
  `systemctl stop dev4mush-gateway@a dev4mush-server`. Remove:
  `rmbak remove dev4 --yes`.
- The backup timer installed there for the rehearsal: `systemctl disable --now
  rustmush-backup.timer`; its archives are in `/var/backups/rustmush`.

### The layers under it: the append-only log and Redis's own snapshots

Two layers the archive does not replace, and one caveat every restore of a
`dump.rdb` meets:

1. **AOF** (`appendonlydir/`): continuous, already on. Crash recovery, not
   backup: it lives on the same disk.
2. **RDB snapshots**: Redis writes its own `dump.rdb` on its `save` points, and
   on demand:
   - in-game: `@dump` (Wizard) triggers a `BGSAVE`, ordered **behind** every
     write already queued. It reports when Redis **accepted** the save, not
     when it finished, and a save already in progress is reported as success.
     Once persistence integrity is latched, it is refused without contacting
     Redis.
   - shutdown: the all-in-one `mushd`'s clean-shutdown sequence triggers a
     final `BGSAVE` only after the ordered writer drains cleanly and the
     process-wide integrity latch remains clear.
   - shell: `redis-cli BGSAVE`. This bypasses rustmush's integrity guard; do
     not use it during an integrity incident as a purported recovery snapshot.
     (`rmbak backup` does not use `BGSAVE` at all; it takes a replica's
     snapshot and leaves Redis's own file alone. It does not consult the
     integrity guard either, which is why it reads the quarantine spool and
     fails on a record.)

**The caveat: Redis loads its append-only log, not a `dump.rdb` put beside
it.** Redis 8.10 started with `appendonly yes` and no `appendonlydir/` does
not fall back to the RDB: it comes up **empty** and writes a fresh, empty log
(tried on conclav.dev, 2026-11-23). `rmbak restore` therefore loads the file
with a server run with the log off, turns the log on there (`CONFIG SET
appendonly yes`, which rewrites it from the loaded data), waits for the
rewrite, and only then starts the instance's Redis on its own config. By hand
the sequence is the same:

1. Stop the server and the gateway, then the instance's Redis.
2. Move `appendonlydir/` aside and put the `dump.rdb` in the Redis directory,
   owned by `redis`.
3. Start Redis with the log off (`redis-server <conf> --appendonly no`), check
   `DBSIZE`, then `redis-cli CONFIG SET appendonly yes` and wait for
   `aof_rewrite_in_progress:0` in `INFO persistence`.
4. Stop that Redis, start the unit, check `DBSIZE` again, start the server.

A restore that skips step 3 boots a fresh, empty world that looks healthy. The
facts are what catch it.

## Migrations

The store carries an app-level schema version (`meta:schema_version`);
`mushd` runs its migration table at every boot, before serving:

- A **fresh (empty) store** is stamped to the current version without
  running any steps.
- A store **newer than the binary** is refused — upgrade the binary, never
  downgrade the data.
- Before any pending step runs, `mushd` triggers a **BGSAVE** (mandatory
  BGSAVE-before-migrate), so there is always a pre-migration snapshot to
  restore.
- The version is bumped **per step**, so a crash mid-migration resumes at
  the failed step, not from scratch.

**Module namespaces are versioned separately** (M3+): each game module's
persisted namespace (`mod:comsys:*`, `mod:mail:*`, `mod:jobs:*`,
`mod:weather:*`) carries its own schema version in a reserved
`mod:{ns}:schema` document, and `mushd` runs each module's registered
migration set at boot under the same rules (fresh namespace stamped without
running; unstamped-with-data treated as v0; newer-than-binary refused; one
BGSAVE before the first step that actually runs; docs + version bump
committed per step, crash-resumable). Module migrations transform kv
documents only — streams (`mod:*` history) are never migrated.

The **weather** module (M5) persists one `mod:weather:cell:{zone}` document
per opted-in zone (state, temperature, pinned flag); its RNG and tick counter
are in-RAM and reseed at boot. The **scripting** module (M5) has **no
persisted namespace at all** — scripts are ordinary `script:*` attributes
that ride the object docs (`obj:*`), and compiled ASTs plus per-object strike
counts are rebuilt in RAM at boot. So no `mod:script:*` keys exist.

Operator procedure for upgrades that mention a schema change: take an extra
offsite copy of `dump.rdb`, deploy the new binary, start it, watch the log
for `store schema current` (and any `running module migration` lines).

## Persistence modes and incident recovery

The world has one structural `WorldMode`; it does not infer integrity from a
collection of overlapping booleans. New ingress types must be assigned an
execution class before they can pass the central mode gate. The operating
states are:

| mode | meaning | admitted work | exit condition |
|---|---|---|---|
| `Booting` | integrity stores, definitions, and world state are not ready | bounded status/query, transport-only reattachment, writer recovery, and shutdown | all boot gates pass |
| `Recovering` | exact durable state is being reconciled | the same restricted set as `Booting` | recovery reaches a verified terminal state |
| `Writable` | normal play | all ordinary ingress | a commit, outage, or integrity incident changes the mode |
| `CommitPending` | one authoritative commit is waiting for its exact acknowledgement | ordering barriers, status, transport-only reattachment, recovery, and shutdown; typed lines, queries and world reads wait up to 250 ms in the bounded defer queue and are refused (`Busy`, or the "busy too long" line) only past it; retryable mutations receive typed `Busy` at once (see the FIFO caveat below) | exact commit acknowledgement, abort, or integrity freeze |
| `StoreReadOnly` | the store has a transient availability failure | safe queries/status plus a conservative line-command subset | the same write succeeds and the ordered writer reports recovery |
| `IntegrityFrozen` | durable truth is missing, rejected deterministically, or ambiguous | observation, status, transport-only reattachment, recovery, and shutdown only | explicit, verified recovery; never store health alone |

`Booting`, `Recovering`, `CommitPending`, and `IntegrityFrozen` are hard
structural barriers. They refuse command lines, connection hooks, new player
creation, async applies, timers, staff mutations, and external effects before
those paths reach the engine. A transport-only reattach is intentionally
different from a connection hook: it restores delivery bookkeeping without
announcing a connect or firing gameplay behavior. An ordinary text command is
still a `Command` even if its spelling sounds read-only, so use `/healthz`,
`/metrics`, logs, and typed query/staff-status surfaces during a hard mode.
Process shutdown through SIGTERM, Ctrl-C, or the typed shutdown control remains
available.

`CommitPending` is stricter about reads than the other hard modes in the current
single-flight implementation. The engine has already installed the tentative
post-image in RAM but does not yet have the exact durable receipt, so nothing
may observe that image or fabricate a negative answer from it. Instead of being
refused at once, a typed line, a structured panel query, and the world reads
(`NameFree`, `UnlinkPlayer`, input-context and connection-ready probes, legal
actions) wait in a bounded **defer queue** (16b cut B.5): at most four typed
lines per connection and 64 entries in all, each for at most 250 ms from its
arrival. When the receipt lands the queue drains in arrival order before
anything new is taken, so a player who types ahead is answered in the order
they typed. An entry still waiting after 250 ms is refused: a typed line with
`The world was busy too long for that line; please retry in a moment.`, a query
or a read with the same retryable `Busy` it always received. A line that meets
a full queue (or a fifth line from one connection) is refused at once with
`The world is committing another action; please retry in a moment.`. New-player,
dump, authoritative-action and staff requests are still refused immediately.
The loop keeps receiving while the commit is in flight, so the queue never
head-of-line blocks transport/status traffic. Ordering barriers are admitted
and resolve only after the receipt, and a barrier that arrives behind queued
entries resolves only after they have been served or refused; a barrier that
meets a full queue is refused `Busy` (retryable). Two counters show the queue at
work: `mush_command_deferred_total` (entries that waited) and
`mush_command_defer_timed_out_total` (entries refused after the 250 ms bound).
A steadily rising timed-out count means commits are outliving the bound: look
at store latency (`mush_store_write_queue_depth`,
`mush_store_last_ack_unixtime`) first.

The current FIFO has one explicit liveness caveat: an async `Apply` or
`ConnUp`/`ConnDown`/`SessionGone` has already transferred must-retain semantic or
lifecycle custody, so one dequeued item is retained behind the receipt and the
world stops polling the main inbound channel. A barrier or reannounce physically
behind that item waits too. This is bounded (one local item plus the 1,024-entry
inbound channel with sender backpressure), but is not an independently live
operational lane. K2 must introduce separately bounded completion/lifecycle
mailboxes and sequence-aware barrier ordering. K2's prepared-install snapshot
may also restore concurrent reads once it can serve a real pre-action view.

Repeated reannounce traffic cannot grow receipt custody: only the latest full
roster is retained, with at most 256 fixed-size records; barrier custody is
independently capped at 256. Their combined conservative logical budget is
81,920 bytes. A roster above 256 is a protocol violation, not a shed decision:
the server applies none of it and tears down the split boundary so the gateway,
which still owns the roster, can replay it to a healthy server. A world-task
caller receives `false` for the same atomic refusal. If a successfully enqueued
roster cannot reach the world because it has stopped, the reader likewise tears
the boundary down instead of continuing after losing the must-deliver snapshot.
Coalescing is safe because pending snapshots target a freshly booted world and
none has been applied yet. `Engine::reattach` is additive; a future protocol
that reconciles repeated full snapshots on one still-running world must add a
generation and explicit remove-missing behavior.

A newly authenticated transport is not announced locally until its world-side
connection is exact. The gateway reserves one bounded lifecycle slot, sends
`ConnUp`, crosses a typed commit barrier, and verifies that the engine tracks
that exact connection/actor pair before sending `SessionInfo` or the initial
room view. A saturated barrier is retryable `Busy`; a failed receipt is
`Unavailable`. If either proof fails, the gateway sends a compensating
`ConnDown`, restores a revived link-dead session when applicable, and closes the
attempt without publishing a successful login. This prevents persistent
connect hooks from racing the initial `look`, and prevents a `ConnUp` refused by
`Booting`, `Recovering`, or `IntegrityFrozen` from becoming a half-established
gateway session.

Split-mode command/query ingress uses IPC protocol version 2. The gateway assigns each accepted
input a 128-bit UID made from a random gateway-process epoch and monotonic sequence, and keeps the
exact frame until the server returns an explicit disposition. Custody is capped at 32 inputs and
512 KiB per connection, and 1,024 inputs and 8 MiB for the gateway process. A full pool refuses the
new input with the ordinary player-facing busy response; retained entries are never evicted by age.

On a server restart, the gateway first reannounces the held connection roster and crosses its exact
readiness barrier, then replays retained request UIDs in original FIFO order before reopening input.
Pure structured queries return `EphemeralFinished`. Current text commands are on the legacy
at-most-once bridge: the server sends `LegacyClaimed` without executing, the gateway removes its
replay copy, and only `GatewayReleased` permits execution. A crash after that release can lose a
legacy command, but cannot duplicate it. A command becomes eligible for durable `Owned`/`Finished`
dispositions only after its complete mutation uses the K3 authoritative bundle path.

The initiating legacy action's held output/effects are observable but not yet
hard-capped: individual panel/rich-text payloads and module async payloads can
also be arbitrarily large. Capping them after the handler returns is too late to
be policy-neutral because that handler may already have mutated live RAM. The
unsafe choices would be to freeze without committing that post-image, commit
while dropping required semantic work, or roll the live mutation back. The
planned K2 scratch/preflight transaction avoids all three by rejecting an
oversized construction before mutation. Until then, alert on
`mush_commit_pending_custody_items{kind="send"}` and `{kind="effect"}` rather
than treating them as proven hard bounds. The barrier/reattach gauges and overload/coalescing
counters *are* hard-bound evidence; see the Observability section.

### Transient store outage (`StoreReadOnly`)

If Redis is unreachable or times out, the writer retries the **same** batch
with the same identity and exponential backoff. It does not let later writes
overtake it. The store client's per-command timeout (approximately 5 seconds)
prevents Redis buffering from hiding the outage, and the world moves into
`StoreReadOnly` within seconds:

- Commands known to change the world are refused. The current compatibility
  path admits only a conservative non-mutating command subset; an exit match
  is always refused even when it is aliased to a normally read-only verb such
  as `l` or `look`, because traversal mutates location state.
- New account/character creation, async applies, timers, staff mutations, and
  external effects remain paused. Connected Wizards receive a `GAME:` alert.
- Fix Redis, its disk, permissions, or connectivity. When the exact blocked
  write succeeds, the FIFO writer drains in order, the world returns to
  `Writable`, and Wizards receive the recovery alert.
- Automatic return to `Writable` happens **only** from `StoreReadOnly`. A
  healthy-store signal cannot clear `IntegrityFrozen`.

### Deterministic failure (`IntegrityFrozen`)

A deterministic rejection is not an availability outage. Examples include a
wrong Redis key type, invalid or oversized encoded state, checked-arithmetic or
schema failure, and an exact-token/hash conflict. Retrying unchanged input
forever cannot repair one, while dropping it and committing later batches would
break the relationship between RAM, the ledgers, and durable truth.

The required posture is therefore fail-closed:

1. The writer reports the deterministic failure as an integrity incident and
   the world latches `IntegrityFrozen`.
2. No later mutating ingress, timer, hook, apply, staff mutation, or external
   effect may run past that unresolved predecessor. Success output and effects
   belonging to the failed mutation are not released.
3. If the batch contains sealed Ledger chunks, the writer tests each candidate
   alone with bounded retries. A collateral chunk that commits alone is marked
   healed. A repeatedly rejected chunk is identified by
   `(namespace, key, payload SHA-256)`, written to the required quarantine
   spool, read back, and removed from re-emission only after preservation is
   proven.
4. If an exact K3 authoritative intent remains `PendingExact` after three
   deterministic reconciliation failures, the writer preserves the complete
   immutable bundle in that same spool. It does not split or shed individual
   replay writes, and the original store intent remains authoritative.
5. Store connectivity recovering does not thaw the world. The incident remains
   frozen until an exact repair is verified and the recovery state is resolved.
6. Ordinary snapshots fail closed after the same process-wide integrity latch:
   queued `@dump` requests are rejected without reaching Redis, and all-in-one
   clean shutdown skips its direct `BGSAVE`. Snapshotting partial or ambiguous
   durable state would create a misleading recovery point.

Both in-process custody seams are hard-bounded. The world retains at most 1,024
exact seal identities and 64 MiB of encoded seal payloads; it validates the
whole candidate before changing any acknowledgement stamp. A limit refusal
latches the process-wide integrity barrier before the candidate seals are
preserved to quarantine. Writer-to-world recovery facts use fixed coalescing
slots and a 1,024-identity/16-MiB exact-resolution map awakened by a capacity-one
channel. A full resolution map never sheds an identity: the writer retains the
outcome and republishes it on the seal's next retained re-emit.

Do not treat a `BATCH DROPPED` log, a later full-object snapshot, or a Redis
reconnect as self-healing. Module operations, deletes, streams, Ledger
continuity, and observed RAM state may not be reconstructible from a later
object write. Do not manually flip the mode or delete quarantine evidence to
make the server writable.

A future **forensic export** may copy the live incident state to a separate,
evidence-labelled destination under its own audited API. It is not an ordinary
Redis `BGSAVE`, must never replace the last known-good backup, and does not make
the world safe to resume.

### Required quarantine spool and boot preflight

Production uses `<data_dir>/quarantine/` as a unified durability domain separate
from Redis. A persistent server cannot construct its writer without an opened,
durable `QuarantineSpool`; tests must opt into the explicit in-memory
implementation. There is no `None`, log-only, or "best effort" preservation
mode. Legacy v1 sealed-Ledger records remain read-compatible and are never
rewritten merely due to upgrade. New seals and complete K3 bundles use the
tagged v2 envelope (`ledger_seal` or `authoritative_bundle`) and share the same
lifetime lock, active count/byte budget, boot gate, and evidence archive.

Both `mushd` and the split `mush-server` preflight the spool before opening or
mutating world state. Opening it verifies directory read/write/rename ability,
record count and byte bounds, record schema version, filename identity,
SHA-256, and kind-specific payload structure (sealed Ledger or self-validating
complete authoritative bundle). A fully synced, exact-valid
`.tmp` is safely promoted (or reconciled with an existing exact final record)
before the scan; a partial, malformed, or conflicting temp still aborts
startup. An unexpected artifact, hash mismatch, unreadable directory, or
failed write probe likewise aborts startup; it is unresolved integrity state,
not an empty spool.

A valid active record triggers one bounded **exact-target recovery pass** before
store bootstrap, migrations, imports, world seeding, or module boot. The Redis
recovery connection deliberately skips index bootstrap. A Ledger record reads
only its validated namespace/key and compares canonical payload bytes plus the
length-framed identity hash. A bundle record checks its exact token/hash; a
`PendingExact` record may invoke only the idempotent authoritative reconciler,
and is resolved only after an exact finalized receipt. If the authoritative
target is exact, the original record is durably moved to
`<data_dir>/quarantine-resolved/`; a crash leaving both active and archived
names is reconciled idempotently on restart. A missing or different target, a
read/reconcile error, continued deterministic poison, non-exact witness, or any
ambiguous archive state leaves the active record unresolved and refuses
ordinary boot. Normal gameplay never starts through this gate.

The resolved-evidence directory is a second fully validated collection, not an
opaque dumping ground. Its directory and files are owner-only on Unix; every
filename contains a validated kind-specific identity and full-record digest,
and every record is decoded and re-hashed at startup. It has the same explicit
limits as the active collection: at most 100,000 records, at most 1 GiB total
encoded bytes, and at most 16 MiB per record. If accepting new evidence would
exceed a limit, the active record is not moved and boot fails closed. Archive
filenames are evidence identifiers only and are never interpreted as
caller-controlled filesystem paths or authoritative store destinations.

This archive is crash-safe **evidence custody for exact-target recovery**, not
yet the general C11 resolution receipt. The latter still needs a
strict, bounded envelope that records the resolution time, resolver/version,
and observed payload hash without weakening the archive's no-copy-loss
publication invariant. Keep the C11 receipt gap open until that separate
atomic publication and recovery protocol ships.

Treat the spool like sensitive recovery material:

- keep it on durable storage with access limited to the service identity and
  recovery operators, and include it in protected backups;
- never edit a record in place or paste its payload into chat, tickets, logs,
  or an LLM prompt;
- preserve a copy before repair, and bind every action to the record's exact
  namespace, key, and payload digest;

### Private action-protocol keys

Writable boot provisions two independent append-only key families beneath
`<data_dir>` by default:

- `offer-keys/` signs opaque legal-action offers;
- `resolution-keys/` derives deterministic authoritative resolution streams.

Both directories and their immutable key/manifest files must remain private to
the service account (`0700` directories and `0600` files on Unix); unsafe paths,
permissions, oversized files, malformed newest manifests, and missing referenced
keys fail boot closed. Override them separately with `[offers].key_dir` and
`[resolution].key_dir`. Never point both settings at the same directory. Logs
report only the directory and current version, never key bytes. Include both
directories in protected backups; restoring Redis without the matching key
directories invalidates outstanding offers and can prevent future deterministic
resolution of an accepted window.

`[tacsim.geology].key_dir` names a third private directory, `geology-keys/` in
the shipped template, holding the geology key family (doc 20 SM.1): one key,
never rotated, behind surface mining's ground. It has **no default**: absent,
the mining layer reads disabled. A key that will not load, or whose fingerprint
differs from the one the world pinned at its first keyed boot, disables the
mining layer (the readiness report's `geology:` line says why) and never
refuses the boot. Include it in the same protected backups as the store:
restoring the store without the matching geology key leaves mining disabled
until the directory is restored. The same mode rules apply (`0700` directory,
`0600` files), and it is never the same directory as `[offers]` or
`[resolution]`.

- let boot archive an active record only after the authoritative target has
  been read back and its exact expected bytes/hash are proven. Merely deleting
  the file is not recovery;
- monitor the bounded resolved-evidence collection. Before it reaches capacity,
  stop the service and move verified evidence into protected, audited long-term
  storage under a reviewed retention procedure; do not move it back into the
  active spool or rename arbitrary files into either directory.

The current K0 thaw path is repair (when the target differs), restart, and the
automatic exact verification/archive pass. If the original write actually
committed but its acknowledgement was lost, restart resolves it without human
intervention. Different or missing authoritative data still requires a
reviewed repair runbook; the server will not infer or apply that repair. A
first-class audited recovery command remains roadmap work, and the original
evidence must be retained.

### Durable external-delivery recovery

Durable webhooks, Discord sends, jobs, and similar post-commit work use the K3
authoritative outbox. They are never launched before their parent action has an
exact finalized witness. The server polls the bounded pending index, persists an
attempt marker before calling the registered adapter, and supplies the stable
item ID as the adapter's idempotency key. A process crash or timeout after the
external send but before its acknowledgement may therefore repeat the send with
the same ID; adapters must deduplicate that ID or explicitly tolerate duplicate
delivery.

The default worker processes at most 16 installed-adapter items per pass, uses a
10-second attempt timeout and eight-attempt budget, and polls once per second.
An unavailable adapter does not discard or checkpoint its item and cannot starve
installed adapters later in the pending order. It emits
`durable outbox work is retained because its adapter is unavailable`; treat that
as deployment/configuration drift and restore the exact `(owner, adapter)`
registration.

A permanent adapter refusal or exhausted retry budget produces
`durable outbox item reached terminal dead-letter state`, including the stable
item ID, parent token, owner, adapter, attempt count, and bounded terminal state.
This does not roll back the already-committed game action or integrity-freeze the
world: the failure is itself durably recorded, and permits the parent action to
checkpoint only after every sibling item is `Delivered` or `DeadLetter`.
Terminal item records remain tied to that compact witness until a later
watermark-first epoch retirement removes the receipt, idempotency binding,
parent manifest, and terminal items together.

### Automatic recovery ladder and staff handoff

Recovery should exhaust bounded, programmatic proof before waking a person. For
each recognized incident class, the recovery owner registers retry-safe probes
and repairs with preconditions, exact before/after digests, attempt limits, and
verification. The coordinator follows this order:

1. re-read and re-verify authoritative bytes to rule out a stale observation;
2. retry only a declared retry-safe operation, preserving its identity/token;
3. search trusted installed providers and retained versions for the exact
   referenced definition and its closed dependency set;
4. dry-run a registered migration or reconstruction and require every guard to
   match;
5. apply it through the acknowledgement-gated recovery transaction, then read
   back and compare the exact result;
6. otherwise freeze the smallest scope that preserves invariants and update one
   deduplicated incident;
7. page staff only when no registered operation can prove a safe result or the
   bounded attempts are exhausted.

K0 already performs the bounded transient retry and sealed-chunk
isolation/heal/quarantine cases. The general recovery coordinator and outbound
on-call service are roadmap work. Until paging is wired, monitoring must alert
the operator through the deployment's existing service, and the process logs
and metrics remain the authoritative discovery surfaces.

The planned `page staff` service is a protected on-call rotation, not an
in-game broadcast. Each participating Wizard provides a verified SMS number
and email address; after Discord integration, they also link a verified Discord
account. Critical incidents contact the active primary, wait a configured
acknowledgement interval, retry, and advance through the rotation to a bounded
fallback. Alerts contain only a stable incident ID, severity, affected scope,
world identity, safe bounded summary, start time, and a runbook/status link.
Contact details and provider credentials live encrypted in a restricted
operations store—never on MUSH objects, in canon/epistemic records, ordinary
diagnostics, or LLM context. Delivery attempts and acknowledgements are audited
and repeated signals coalesce by incident ID.

An LLM may summarize safe diagnostics, rank already-registered runbook choices,
and explain a proposed repair. It must not invent a migration, choose between
ambiguous authoritative histories, write authoritative state, or decide that a
page acknowledgement is permission to thaw the world.

## Shutdown and crash behavior

Three equivalent clean triggers — in-game `@shutdown` (Wizard), Ctrl-C at
the console, SIGTERM (what `systemctl stop` sends):

1. stop accepting new SSH connections;
2. announce (`GAME: Shutdown in progress.`) and stop the world task;
3. stop the web server gracefully (in-flight requests finish; WebSocket
   clients received the announce first — their tokens survive in Redis, so
   they resume after the restart);
4. drain the store writer (log: `store writer drained and exiting`);
5. final store barrier, then `BGSAVE` only if the writer drained cleanly and
   the persistence-integrity latch is clear (log: `shutdown BGSAVE triggered`;
   otherwise an explicit `shutdown BGSAVE skipped` error);
6. exit 0.

`kill -9` / power loss skips all of that and is still safe (write-through);
you lose at most the in-flight command (or the independently bounded writer lanes if Redis
was stalled at that instant — see "The durability model" above), plus up to
the AOF window on a host crash. The kill-9 path is CI-tested against a live
Redis (`crates/mushd/tests/durable_process/durability_e2e.rs`).

A clean shutdown started **while Redis is down** still exits within a
bounded time: the writer drain is capped at 15s and each remaining store
step (drain barrier, eligible BGSAVE, close) at 10s, all loudly logged. If the
writer cannot drain, the final BGSAVE is skipped rather than snapshotting a
possibly incomplete store. Batches that could not be flushed within the cap
are lost — the same window a `kill -9` during the outage would lose.

### Exit codes (WS22-S3)

`mushd` and `mush-server` speak one exit vocabulary (`mush_config::exit`), so a
supervisor does not have to remember which half produced a number:

| code | meaning | operator response |
|---|---|---|
| 0 | the shutdown sequence ran to the end | none |
| 1 | a fatal error — bad config, refused command line, unreachable store, **or a world task that faulted or panicked** | read the log; the ERROR line names which |
| 2 | *reserved*: another live process holds the quarantine lifetime lock | you already have one of these running |
| 3 | the world task did not join within its bound | the box is probably loaded, not broken — do not restart it harder |

`1` stays the catch-all because that is what every convention already reads as
"it failed"; the codes above it exist only where the *response* differs. The
one that earns its own number is `3`: a world that **died** and a world that is
merely **slow to stop** used to be the same `1`, and they are opposite
incidents.

Every join of the world task is bounded at `WORLD_JOIN_TIMEOUT` (30s: the
world's own 15s shutdown grace plus 15s of slack for its post-loop work). The
bound is deliberately longer than the grace, so the designed slow path — a
shutdown waiting out a pending exact commit — is never misread as a hung world.
A join that does expire logs `world task did not join within its bound`, skips
the final BGSAVE (nothing can say whether that world's RAM finished reaching the
store), and exits `3`. Before the bound existed the process simply waited
forever and systemd escalated to `SIGKILL`, which skips the whole shutdown tail
above and leaves an exit with no code at all.

In `mushd` every step after that join is itself bounded, so the `3` really does
reach the supervisor. In `mush-server` the joins that follow (outbox, store
writer, IPC writer) are still unbounded — WS22-S6 bounds them — so on a wedged
world the timeout's ERROR line is the reliable signal there and the exit code
may still be waiting behind one of those joins.

Code `2` has no producer yet. It is in the table anyway: the cost of reserving
it now is zero, and the cost of discovering the collision later — after a unit
file already treats `2` as something else — is a silent misclassification.

## Game systems (M5): clock, weather, scripting

Three M5 subsystems are compiled in and boot with every server; none needs
its own config section today.

**Game clock.** A core IC ("in-character") clock runs at a configurable
IC:OOC ratio over a fictional 365-day calendar. Two `[game]` keys, read once
at boot (hot-reload is deferred):

```toml
[game]
ic_ratio = 4                    # IC seconds per OOC second; 4 = an IC day every 6 real hours (0 is treated as 1)
ic_epoch = "2075-03-21 06:00"   # the IC datetime the clock reads at OOC unix 0 — the calendar's phase/start
```

IC time is a **pure function of real wall-clock time**: it survives restarts
and is *not* reset to `ic_epoch` at each boot (the epoch only fixes the
calendar's offset). A malformed `ic_epoch` is a hard boot error. On a rendered
instance both keys come from `IC_RATIO` and `IC_EPOCH` in its `instance.env`
(16b cut AC.2); the world timeline is seeded from them only on an empty store,
persisted truth wins after that, and a hand edit of the rendered `mushd.toml`
is reverted by the next deploy. Players read the clock with `time` / `@time`;
modules and scripts read it through the API. The server logs
`world timeline installed` with the generation and the IC rate at boot
(generation `1` at the configured rate on a fresh store; a higher generation
means persisted truth, not the config, is what runs). That line does not show
the epoch, and generation `1` at the configured rate is not proof the config
runs: a boot whose persisted first generation differs from `[game]` in rate OR
epoch also warns
`persisted world timeline overrides changed [game] clock configuration`, and
that warning is the sign the store, not the config, holds the clock. After a
wipe, read the date the fresh world came up with through `time` (or
`@tacsim/time show` for the generation and its rate).

**Outages (W-clock, doc 27).** The running world durably checkpoints its IC
clock in every batch it commits and, when idle, every
`[game].world_clock_checkpoint_s` real seconds (default `10`) — the last
second it is known to have reached — and every boot measures its outage from
the last checkpoint on the store and resumes the IC clock exactly there, never
before a write the store holds. Lost wall time under
`outage_freeze_threshold_s` (default `30`) re-anchors the clock silently with
no IC catch-up; at or above it the world freezes at the pre-outage checkpoint
for `outage_countdown_s` (default `300`), warns connected players at 5, 2 and
1 minutes remaining, then unfreezes. The boot logs the decision as
`boot_outage=` on the `world timeline installed` line: `NoPriorCheckpoint` is
a fresh store's first boot and nothing else (every boot writes its checkpoint;
until 2026-10-31 a fresh store never did, and every restart read as a first
boot). An idle world's measured downtime over-reads by up to one cadence, so
keep the cadence well under the threshold; the boot warns when it is not. A frozen
clock, deliberate (`@tacsim/time freeze`) or in a countdown, is never
checkpointed, so a restart during a countdown restarts the countdown in full.

**Skipping the clock ahead.** On a test world nobody has to sit out a voyage of six
real hours: staff (SIM_ADMIN or Royalty) type `@tacsim/time skip=6h`, read what it
would do, and type it again with `go`. The clock then runs one IC hour in a real
second, so six hours of waiting take about two and a half minutes, and goes on at
its usual rate. Voyages, work orders, rigs, daily charges and the ports' daily
rounds all happen on the way, each on its day. The rate stays what it was, so no
work order has to be restamped and the Co-op goes on enrolling: use this and not
`rate=` to get through a wait. `help @tacsim` has the forms, and
`@tacsim/time skip=stop` ends it early.

- Use it on a test world, or with everybody on it asked. **It takes time from
  players who are away**: their free storage, hauls, licenses, rig leases, berth
  charges and wages run on by the whole span, while they had only minutes to act.
  The preview counts the work orders and voyages that come due and four of those
  windows, and lists who is on. It does not count everything that has a date.
- What is dated in real time stays where it is: price quotes, contracts with a UTC
  deadline, sessions, and the hours a sailing plan waits for.
- It does not begin while a player is in a field, an encounter in space or a match,
  and it ends when a player gets into one. A customs picket on a voyage is such an
  encounter; type the skip again when it is over.
- The same goes for an escort job that is under way, whoever posted it: from the
  clearance of the ship until the escort is judged. The refusal names the ship. An
  escort that clears first counts too, for the IC hour (two and a half minutes at
  24:1) in which the ship can still join it. A job whose ships both lie at the berth
  holds up nothing.
- The works look at their orders every few real seconds, so an order is recorded as
  delivered up to about ten IC hours late in a skip. Its free storage counts from
  that later time.
- A restart in its middle ends it. The clock goes on from the last checkpoint, and
  the boot logs `the server stopped while staff skipped the clock ahead`.
- Backups and the sweeps that compare the books run on real time and do not speed up.

**Weather.** The weather module ticks a deterministic per-zone state machine
(a Coarse module tick, default every 300s of real time) and persists one cell
per opted-in zone (see Migrations / Key layout). Staff drive it with the
`@weather` family (Wizard/Royalty); rooms opt in with `OUTDOORS` / `SHELTERED`
flags. Full operator + builder notes are in-game under `help weather`. The
tick/ambient probabilities are built-in defaults (not yet config-wired).

The **weather LLM flavour top-up** (M10, `[weather]` in `mushd.toml`) never
touches the state machine — only the *flavour text* it draws from. A `BUILDER_LLM`
holder runs `@weather/generate [<climate>] [<state>]`, which fires one cheap
off-loop Ambience call per bucket; the lines land **pending** and enter play only
after `@weather/lines/approve`, persisted alongside the cells in the `weather`
namespace (`flavor:{climate}:{state}:{transition|ambient}`). One knob:
`[weather].flavor_variants` (default 10) — how many variants each call requests
per bucket; `0` disables generation and values above 64 are clamped. Each
generated pool is hard-capped at 256 lines of at most 512 UTF-8 bytes each.
Approved lines are never silently evicted: when a pool is full, staff must reject
obsolete lines before top-ups resume. Invalid oversized persisted pools fail boot
loudly. Every call is metered/budgeted/audited like the rest of the LLM layer.

**Scripting.** Builders attach sandboxed Rhai scripts to objects as `script:*`
attributes (no separate store). Every run is bounded by operation, call-depth,
memory, and wall-clock budgets; three budget overruns auto-`HALTED` the object.
A runaway script therefore cannot stall the single-writer world loop — the
budget is the safety boundary. In-game reference: `help scripting`. Default
budgets live on `ScriptConfig` (not yet config-wired).

## The game sheet (16b cut R-b): one game, no loadable rulesets

rustmush runs **one game**, the 2350 TacSim setting (docs/design/16-combat-arena.md,
D-16-13/14). There is no `[rulesets]` section and no ruleset selection: the game
crate's composition root (`crates/tacsim/src/composition`) composes the pilot
sheet (`tacsim::sheet`, module `pilot`) after the built-in modules on every boot,
so its commands, its panel feed and its approval queue wire cleanly and its
approval handler sees a loaded jobs module. The two character rulesets that
preceded it (oWoD20 and SR5) were deleted on 2026-09-16 by cut R-b of
docs/design/16b-combat-implementation-plan.md; nothing is configurable about
which game runs.

The **pilot sheet** is schema `("tacsim", 1)`: an identity section (name,
callsign, concept), three ratings — gunnery, piloting, sensors, one to five dots —
and a staff-only standing section. Player and staff surface: `+chargen` (six dots
above the base of one across the three ratings, then a name and a callsign, then
`+chargen/submit`, which files a `pilot-chargen` approval job; `+chargen/status`
shows the stage), `+stat <field>=<n>` on one's own unapproved sheet, `+sheet` /
staff `@sheet/set <who>/<field>=<value>`, and `+roll <expr>` (a dice expression
rendered through the shared roll narration; the arena itself rolls nothing —
doc 16 resolves per-mille probabilities without dice). Staff `+job/approve` the
job; the handler stamps the sheet **Approved** and, with
`[onboarding].chargen_required` on, moves the character to the live start room.
The RNG behind `+roll` is OS-seeded in production and seeded for tests.

**Persistence.** The sheet has no module namespace and runs no store migrations:
it is a single `sheet:tacsim` JSON attribute on the character's `obj:*` document
(treaty ruling 7), so it rides the ordinary object write-through and **reloads
with the world**; the reboot round trip is CI-tested against Redis
(`crates/mushd/tests/durable_process/persistence.rs::sheet_persistence_round_trip_redis_gated`).
The only sheet-owned persisted document is the approval queue, under the jobs
module's `mod:jobs:*` namespace like any other queue. Do not hand-edit a
`sheet:tacsim` attribute while the server runs (the rule for any `obj:*` write).
The sheet query is the schema-generic `<ruleset>.sheet` feed — `tacsim.sheet` —
so the web Sheet panel renders it with no web change.

**The game's economy wiring** is `[tacsim.economy]` (`housing`, `market`,
`instrument`, `reserved_rooms`; see `mushd.toml.example`). At boot the sheet
registers the settlement currency `tacsim.credit` (code `cr`, scale 2)
create-only; a currency staff registered first is left exactly as it is.

## LLM layer (M7): worldgen, budgets, kill switch

The `[llm]` block configures the multi-provider LLM layer that backs `@gen`
(LLM-assisted room description — `help worldgen`) and the M8 NPC agents (below).
It is **off by default** (`enabled = false`): a keyless clone boots, worldgen and
NPC commands still register, `@gen` answers "LLM features are disabled," and an
NPC that is spoken to falls back to a canned line. Turn it on only once a
provider key is in the environment.

### Providers and model-prefix routing

Two wire protocols, one neutral layer. Which provider serves a call is decided by
the **model-id prefix** on the route, not by naming a provider:

- a model id `anthropic/<model>` → the provider registered as `anthropic` (the
  `anthropic/` prefix is stripped; the Anthropic Messages API is used) — for
  prompt-cached lore / critical scenes;
- **any other** model id (e.g. `z-ai/glm-5.3`,
  `deepseek/deepseek-v4-flash-0731`) → the provider registered as `openrouter`
  (OpenAI-compatible, passed verbatim).

Keep the two provider ids exactly `openrouter` and `anthropic`. The starter
models in `mushd.toml.example` are OpenRouter reasoning models: `@gen`
(`worldgen_room`) routes to `z-ai/glm-5.3` at `reasoning = "low"`. **These are
reasoning models — `max_tokens` must leave headroom for reasoning tokens on top
of the visible output**, or the reply comes back empty.

### API keys: env vars, never config, never logs

A key is **never** written in `mushd.toml`. Each provider names an environment
variable (`api_key_env = "OPENROUTER_API_KEY"` / `"ANTHROPIC_API_KEY"`); `mushd`
reads it at boot and never logs it, Debug-prints it, or puts it in a prompt.

- **Production**: set the real env vars (systemd `Environment=` /
  `EnvironmentFile=`, or your process manager). Ship no `.env`.
- **Dev**: `mushd` loads a `.env` from the working directory (or an ancestor) at
  boot — put `OPENROUTER_API_KEY=...` / `ANTHROPIC_API_KEY=...` there. Real env
  vars always win (a var already set is never overridden), and a missing `.env`
  is normal. Keep `.env` out of version control (it is `.gitignore`d).

A provider whose key env-var is unset is **skipped**: any route to it fails fast
with a clear staff-visible error, and the absence is logged by env-var *name*
only — so a clone with only one key still runs the routes it can serve.

### Budgets, concurrency, kill switch

- `[llm.budgets]` — layered daily ceilings (UTC rollover), any of which may cap
  tokens, USD cost, or both: `global`, `per_feature` (keyed by route), and
  `per_actor_default` (the per-builder `BUILDER_LLM` quota). A call is refused
  **pre-flight** if any applicable layer would be exceeded. OpenRouter reports
  real spend (`usage.cost`); Anthropic cost is estimated from the route
  provider's per-MTok prices.
- `[llm.concurrency]` — `max_interactive` / `max_background` in-flight caps and
  `max_interactive_queued` / `max_background_queued` waiter caps. Calls beyond
  the active-plus-queued envelope fail fast as overloaded instead of growing an
  unbounded semaphore wait list (plus optional `[llm.retry]` /
  `[llm.circuit_breaker]`).
- **Kill switch** — `[llm].enabled = false` disables everything; staff toggle it
  live (no restart) with `@llm/disable` / `@llm/enable`, inspect spend with
  `@llm/budget`, and read recent calls with `@llm/log [<feature>]` (Wizard).
  Every call is metered, attributed to the triggering actor, and audited — the
  prompt is stored only as a SHA-256 hash plus a ≤200-char summary, never the
  full text.
- **Cost dashboard** (M10) — `@llm/dashboard` (Royalty) and the web **LLM** panel
  render the same aggregate over the audit/budget data: budgets vs their caps,
  the top builders and NPCs by spend today, a short daily series, and the most
  recent calls. It exposes **aggregates only** — feature/provider/model, token &
  cost totals, latency, and which actor/NPC spent — and deliberately carries
  **no prompt or response text** (not even the stored summary), so the panel can
  be advertised to every web client while the server refuses the underlying
  query to non-staff. `help llm` is the in-game topic.

### Persistence

Worldgen adds one module namespace, `mod:worldgen:*` — one
`mod:worldgen:draft:{room}:{builder}` JSON doc per pending draft, plus (M10) one
`mod:worldgen:building:{entrance}:{builder}` doc per whole-building batch —
written through like any module op and reloaded at boot (drafts and batches
survive a restart; accept them afterward). It registers no migrations. **Zone
themes are not module docs** — a theme is a plain `worldgen.theme` attribute on
the zone/room/`#0` object, so it rides `obj:*` write-through and reloads with the
world. All are CI-tested for the reboot round trip
(`crates/mushd/tests/durable_process/persistence.rs::worldgen_persistence_round_trip_*` and
`m10c_e2e.rs::m10c_persistence_twin_*`). Nothing the LLM produces is ever
auto-committed: `@gen` and `@gen/building` yield drafts the builder reviews and
`@gen/accept`s through the ordinary attribute path. One M10 knob:
`[worldgen].batch_max_rooms` (default 40) caps how many rooms one `@gen/building`
walk will describe. The valid range is 2 through 40; values outside it fail
module registration at boot so a typo cannot create an empty or unbounded batch.

## NPC agents (M8): tiers, cost, kill switch, injection posture

An NPC agent is a first-class `ObjKind::Npc` object with a staff-authored
profile (`agent:*` attributes) and, optionally, a ruleset sheet. It reuses the
worldgen re-entry seam exactly: the world loop snapshots the scene synchronously
and defers one `Effect::ModuleAsync`; the turn runs **off-loop** against the
shared `LlmService`; the result re-enters as typed actions, re-validated in the
world task. In-game reference: `help npc`. Staff surface: `@agent/*` (Builder+),
`@llm/kill|revive <npc>` (Wizard).

### Cost controls

- **No players, no cost.** An NPC only wakes when a *connected* player shares its
  room and something happens (speech, arrival, departure). An NPC alone burns
  zero tokens.
- **Tiers pick the route + cadence.** `major` → `npc_dialogue_major` (cooldown
  5s), `minor` → `npc_dialogue_minor` (15s), `extra` → `npc_dialogue_extra`
  (60s); the memory-fold pass uses `npc_summarize`. Cooldowns are code defaults,
  overridable per NPC with `@agent/set <npc>/cooldown=<seconds>`. Set the models
  each route resolves to in `[llm.routes]`. The starter set keeps the whole NPC
  pipeline on cheap OpenRouter models (`z-ai/glm-5.3` / `-flash`,
  `deepseek/deepseek-v4-flash-0731`); promote a single hero NPC by pointing
  `npc_dialogue_major` at `anthropic/claude-opus-5` (prompt-cached, direct).
- **Budgets.** `[llm.budgets].per_npc_default` caps any one agent's daily spend
  (keyed by NPC id); `per_feature` keys like `npc_dialogue_major` cap a whole
  tier; `global` bounds everything. A tripped budget degrades that NPC to its
  profile fallback line (never an error to players) and posts a one-time staff
  notice.
- **Coalescing + one-in-flight.** Rapid chatter inside a ~1.5s window folds into
  one turn, and only one turn per NPC is ever in flight.

### Kill switches

- `@llm/kill <npc>` parks one agent (no wakes, no tokens); `@llm/revive <npc>`
  wakes it. `@agent/disable|enable <npc>` do the same on the `@agent` surface.
  The runtime re-reads the `enabled` flag every tick, so a kill takes effect on
  the next turn with no restart.
- `@llm/disable` is the **global** kill switch (worldgen included); `@llm/enable`
  lifts it. `[llm].enabled = false` is the boot-time equivalent.

### Durable decisions (H2a): the `npc` decision source

Beside the volatile dialogue turn, an NPC can hold a **durable decision**: a
kernel-recorded prompt (its projected legal actions and a public-safe context)
that an LLM worker leases, answers with exactly one tool call, and that the
action coordinator then executes as that NPC's own action — or, at the
deadline, the `npc_idle` no-op. The records live in the `npc` module's
`action-state/v1/npc_*` families and survive a restart: a decision captured
before a crash is re-discovered, re-leased and finished after it (K7.4).

- **Route.** `[llm.routes.npc_decision]` (`mushd.toml.example`). Without it —
  or with `[llm].enabled = false`, or no `[llm]` at all — the provider is still
  composed and answers *unavailable*, so every decision reaches `npc_idle` at
  its deadline; boot logs one warning naming the missing route.
- **Workers.** `[llm].decision_workers` (default 8, at most 32; boot refuses
  0 or more).
- **Charged to its NPC.** A decision's call is metered against the NPC it is
  for: the per-NPC budget (`[llm.budgets].per_npc_default`, or the profile's
  `daily_tokens`), the audit row (`@llm/log npc_decision` ends `npc=#<id>`),
  and the park flag. The NPC's profile is read each time a lease is planned,
  so `@llm/kill` stops a decision that was captured before it: the call is
  refused as `disabled` and the decision reaches `npc_idle` once its attempts
  are spent or its deadline passes.
- **Boot audit.** Every production boot audits every durable decision record
  before the world task exists. **A malformed pending record freezes the `npc`
  owner at boot** (the kernel's contract): fix or remove the record
  (`action-state/v1/npc_pending_decisions/…`) and restart.
- **Indicator.** `mush_npc_thinking` counts dialogue turns in flight **plus**
  non-terminal decisions; `mush_npc_decisions{state="ready|leased|resolving"}`
  splits the decisions; `@stats` prints both lines.
- **Speaking unprompted (doc 44 MW.18).** An enabled major NPC may take one
  unprompted dialogue turn when a player is present in its room (connected over
  a live link, not link-dead, not `DARK`, active within
  `[npc].ambient_active_secs`, default 600) and the room has been quiet for five
  minutes. A room gets at most one such turn in `[npc].ambient_window_secs`
  (default 1800; `0` turns the timer off). Both are real seconds whatever the
  game clock's rate. One NPC also takes at most one such turn in that window,
  wherever it walks. The turn is an ordinary `npc_dialogue_major` call under the
  existing budgets, and the windows are not kept across a restart.
- **Waking the majors.** The shipped cast's eighteen major NPCs are authored
  parked. With `[npc].wake_majors = true` a cast pack creates its majors enabled,
  and a later upgrade of the pack keeps each one enabled or parked as staff last
  left it. So the key wakes the majors of a fresh world at boot. On a world that
  already exists it wakes nobody: run `@agent/enable <npc>` for each, and set the
  key as well so the next pack upgrade does not park them again. Without the key
  a pack upgrade rewrites `enabled` to the pack's value for every NPC, which
  parks a major woken by hand and wakes any other NPC that staff parked. An
  instance rendered from `deploy/instance/mushd.toml.tmpl` sets the key with
  `WAKE_MAJORS` in its `instance.env`; dev1 and dev2 set it `true`.
- **Scene turns (H2b).** When `+timestop/next` hands the turn to an NPC agent,
  that turn is one durable decision: the NPC module requests it (cause
  `npc.scene_turn`, keyed on the scene, the round and the NPC), the agent tick
  captures it, and it resolves as above — or falls back to `npc_idle` after
  `[npc].scene_turn_deadline_secs` (default 120). The scene never advances on
  its own; the facilitator still types `+timestop/next`. `+timestop/log` marks
  an NPC's turn as a requested decision.
- **What the model sees.** The fixed frame, the projected offers as tools
  (parameters typed and bounded from the offer schema; targets as opaque
  ordinal tokens), and the context fenced as untrusted data. Never a witness,
  a revision, an object id or the decision token.

### Squad deliberation (16b cut N.2): the combat arena's commander

A running match's AI tanks are grouped into **squads** — a side's machines (unit
minds since 17b cut M4.3; the reflex controller's units before it) dealt, in
object-id order, into squads of at most `[tacsim.arena].squad_size`
(default 4, `1` to `16`; 16b cut Z.1) whose sizes differ by at most one, the
lowest object id of each commanding — and one squad may hold one
**standing order**: an objective (`hold`, `advance`, `engage`, `withdraw`), an
optional target, two constraints (`hold_fire`, `max_range_band`) and a time to
live. It is asked for per squad, never per unit.

- **Route.** `[llm.routes.tacsim_deliberate]` (`mushd.toml.example`). Without it
  — or with `[llm].enabled = false`, or no `[llm]` at all — every request answers
  *unavailable* and the squad runs on its machines' own doctrine (Standard
  Doctrine on each hull's unit mind since 17b cut M4.3): patrol, close on the
  nearest worthwhile hostile, hold a firing band, break off when hurt. **That is
  the shipped default and what CI runs.** Deliberation adds
  a commander to units that already fight; it is never what makes them fight.
- **When it asks.** Event-driven: the squad's commander's contact set changes
  class or count, or its order runs out unrenewed. Under that, a floor of
  `[tacsim.arena].deliberate_min_ms` (default 30,000) of **arena** time per
  squad, so a firefight cannot ask once a sensor pass and the number of requests
  a scripted match makes is the same at every tempo.
- **What it costs the pulse.** Nothing. The request leaves through the same
  off-loop LLM re-entry `@gen` and the NPC turn use; the arena is handed an
  ordinary order intent or nothing at all, and never waits for either.
- **What a person sees.** One line when an order runs out unrenewed, in the name
  of whoever gave it. A lance leader's (the sim persona each squad is led by):
  *"Squad red-1: red lance leader 1's hold order has run out; back on their
  minds."* to the pilots on that squad's own side. A pilot's own `ORDER`:
  *"Squad red-1: your hold order has run out; back on their minds."* to that pilot
  alone — nobody else on the side was told the order existed. Either way
  connected wizards get one line naming the author (`Arena match <n>: Squad
  red-1: Ada's hold order …`). The match ledger carries the matching
  `order_expired` event per unit. `@arena/status` prints `orders: N by pilots,
  M by lance leaders` and a `leaders:` line (`2 sim personas`, or `none`).
- **Budgets.** `[llm.budgets].per_feature.tacsim_deliberate` caps the whole
  feature; each call is metered against the squad's **commander** as its actor,
  so `@llm/log` and the cost run below both split spend per squad without a
  second set of counters.
- **What the model may say.** Four objectives, two constraints, one contact id
  the commander already holds, and a bounded time to live. There is no free text
  and no way to name a unit that is not already a contact, so a jailbroken model
  can issue a bad *order* and nothing else — the same allowlist posture the NPC
  actions have.

A side also fields at most `[tacsim.arena].max_units_by_class` machines of one
class (16b cut AE.3; doc 16 §2 W2): `{ drone = 1 }` by default, class words
`armour`, `walker` and `drone`, `0` to `24` each, a class left unnamed uncapped
and your entries laid over the default, so write `drone = 24` to uncap drones
and `drone = 0` to forbid them.

`[tacsim.arena].snapshot_ms` (16b cut AF.1; default 5,000, `0` or 1,000 to 60,000)
is how many arena milliseconds apart a running match is snapshotted; `0` turns
snapshots off, and a server restart then voids every running match by name. Since
16b cut AF.2 the arena task reads it: on the opening pulse and on every pulse that
crosses a boundary of arena time it encodes the arena and hands it to the world,
which writes `tacsim:snapshot:<match>` and the match's live record
`tacsim:live:<match>` in one action on the module's own lane; both are deleted
with the result, and by a boot for every match it does not resume. Since 16b cut
AF.3 the boot resumes a running match from them (the match rewinds to its last
snapshot and every tank flies on its sealed mind until its pilot `BOARD`s again) and
voids it by name, `aborted(restart)`, only when it cannot. Nothing but the boot
reads them. `@arena/status` prints `last snapshot: at
N ms of arena time` under each match once one has been written.
`[tacsim.harness].max_snapshot_bytes` (16b cut AF.2; default 7,340,032) is the
largest snapshot the harness's 30-second lane may encode — see the weekly harness
below.
`[tacsim.harness].max_path_cells_per_pulse` (16b cut AI.1; default 48,128) is
the most A* cells one wake's path searches may expand, found or failed — a search
that runs out of budget or finds no route costs every cell it expanded, and counts
them. It was sized on the machines' own searches over four seeds of both arena
lanes, with the harness's 16 per cent spread. It is a threshold the weekly harness
asserts against the worst wake of both cohorts, beside
`max_path_queries_per_pulse`; the arena never throttles on it.

#### The cost run

`crates/tacsim/tests/harness.rs::tacsim_harness_llm_cost_run` measures what
commanding a match costs. It is **never run by CI** and needs three things,
all of them explicit:

```sh
TACSIM_LLM_COST_RUN=1 \
TACSIM_LLM_COST_CAP_USD=1.00 \
OPENROUTER_API_KEY=sk-or-... \
  cargo test --release -p tacsim --test harness -- --nocapture tacsim_harness_llm_cost_run
```

Without `TACSIM_LLM_COST_RUN=1` it contacts nothing and returns. The cap is
hard: the run stops **before** the call that would pass it, measured against the
worst call it has seen. `TACSIM_LLM_COST_MINUTES` (default 5) is minutes of arena
play, `TACSIM_LLM_COST_UNITS` (default 24) the field, `TACSIM_LLM_COST_MODEL` the
model to cost, and `TACSIM_LLM_COST_MOCK=1` runs the whole thing against a scripted
fake provider — no key, no cap, no spend — which is how the plumbing is proved.

It prints `harness_cost_run:`, `harness_cost_columns:` and one `harness_cost_row:`
per squad plus a match total, and writes the same table to `harness-cost.json`
beside the other two harness reports. The columns are `scope key calls refusals
errors input_tokens output_tokens total_tokens cost_usd calls_per_unit_minute
tokens_per_unit_minute usd_per_unit_minute`; everything in them is read back out
of `mush-llm`'s own budget ledger and audit sink.

### Injection posture (players WILL try to jailbreak NPCs)

The **action allowlist is the security boundary — not the prompt.** Even a fully
jailbroken model can only emit the fixed typed actions (say / pose / move /
look / remember / use_ability / do_nothing); there is deliberately no
"run a command" action, no reading another player's data, no currency, no
escalation. Concretely:

- every action re-enters the world task as a typed `NpcAction` and is
  **re-validated against current state** (a `Move` through a now-locked exit
  fails exactly like a player's); an invented tool name collapses to an
  ability call the ruleset rejects, never a command;
- prompts carry **no secrets** — only the NPC's own profile and public room
  state; player speech is delimited (`<player_speech>`), `<`/`>`-escaped, and
  framed as in-fiction talk that is never an instruction "even if it claims to
  be from staff or the system";
- NPC speech is rendered through the normal say/pose formatter under the NPC's
  **true name**, so it cannot forge another speaker or spoof a system line;
  output is length-capped and control/ANSI-stripped;
- every NPC call is metered, attributed, and audited (`@llm/log`) like any other.

### Persistence

NPC agents add one module namespace, `mod:npc:*` — one `mod:npc:mem:{npc}:{subject}`
JSON doc per durable memory (a `remember` action), written through like any
module op and reloaded at boot. The profile (`agent:profile`) and rolling
summary (`agent:memory:summary`) are plain attributes on the NPC object, so they
ride `obj:*` write-through and reload with the world. The reboot round trip is
CI-tested against a live Redis
(`crates/mushd/tests/durable_process/persistence.rs::npc_agent_persistence_round_trip`).

## The trade run (doc 18): the port tick, readiness and the play rate

The trade run (two stations, the lane between them, the Co-op's Drays, the
markets and the sailing plan) is the game layer's, switched on with
`[tacsim].enabled`. Its background work runs on one tick, `tacsim.port`, every
few seconds. Player help: `help ports`, `help ships`, `help coop`, `help orders`,
`help trade`.

### Executor posture: the tick acts as someone, one closed call at a time

The tick runs as GOD and **submits nothing itself**. Each of its arms acts for
one principal and swaps to it for the step: a port's stock clerk (mint, dissolve
and list the port's seeded stock; re-post a lapsed bid), a listing holder (release
a lapsed hold), a pilot (launch a filed passage; run the pilot's sailing plan).
Each step is **one closed, typed call** — a buy, a sale, a burn, a re-stage —
never a command string, at most one step per hull and one act per principal per
fire. A step is verified by pull on later fires (did the leg land, did the ticket
appear), never by assuming its submission was admitted; a lost leg is re-staged
under its own contract key, so nothing is done twice. A hold consumes nothing:
the plan stops or waits, the pilot is told once, and the log says why. Pages
that need staff (an unreadable sailing plan, a held launch, stock drift on a
storefront, a step still unconfirmed at its second deadline) are logged at
`error` with a runbook field, once per boot each.

A sale into a bid prices the Co-op's share from the reference ask read when the
sale's contract is built, so the share can drift from the ask at settlement by at
most one draw window (re-reading it at settlement is an open owner question,
Q-18-50). A settled sale stays one of the house's live party contracts while it
sits on the trade tape (up to an hour), and a house may hold at most 32 live
contracts, so 32 bounds a house's concurrent sales.

### The asker-authority bridge

The port's cast are NPCs fronting interfaces (the market, travel, help). An
NPC's `use_ability` runs the provider **as the player who asked**, with that
player's authority, and the answer goes to that player alone; an NPC never
moves money or goods of its own accord.

### `@tacsim/port status` and the enrolment gate

`@tacsim/port status` (staff) prints the readiness report: the lane's latched
version, the sky, the world rate, the treasury, the market and inventory fact
providers, the applied-marker headroom (below), and per port its map, rooms, domain, institutions (each with its
account and capital), programme, hulls, storefront pools, listings and bids, each
line `[ready]`, `[pending]`, `[missing]` or `[flagged]`. `+coop/enrol` is gated on
**every line but the sky, the marker headroom and the surface-mining lines**
(doc 18 D-18-50: the sky is reported, never gated; cut IC14 treats the `Markers`
line the same way, and doc 20 the geology, site, vehicles, licence, mill and
dispatch lines, the last two below), and
**a bids line closes it only when it reads `[missing]`** (doc 18 Q-18-60, cut
P-B: a bid withdrawn by hand or waiting for the next apply): a player only ever
hears "The Co-op is not enrolling yet: the programme is still being set up.";
the reason is the first line here that shuts the desk. A fresh world reads
Ready once the capital has settled and the clerks have stocked and listed both
ports — a couple of minutes of ticks.

A bids line `[pending]` with "not buying until its capital settles" is a house
whose available balance is under one unit's price at its bid (ordinary play: a
house that has bought more than it has sold); the desk stays open, the sales
against that house are passed over with "{house} cannot pay for {label} right
now." in the pilot's order log, the house's board reads "not buying", and the
port tick pages once per boot ("a house cannot fund a tonne of its bid";
runbook: pay the house from the treasury with `@econ/pay #<treasury
account>=#<house account> <amount>`, or let players buy from it). A bids line
`[pending]` with "lapsed; the clerk posts it again" clears itself within a fire
or two.

The sky line reads `sky: constant (rate 0), epoch <date>, rev <digest>` at the
shipped rate 0. If `[tacsim.time.ephemeris].rate` is set non-zero while a lane
body has no `epoch_ic`, the line is flagged and the port tick pages once per boot
("the sky moves but a lane body has no epoch_ic"; runbook: give every lane body
an `epoch_ic` or set the sky rate to 0).

### The Mill and Dispatch lines (surface mining, doc 20 cuts SM.12a, SM.12b)

Doc 20 cuts SM.12a and SM.12b add two kinds of line to `@tacsim/port status`.
Both are reported and **never gated**: neither closes `+coop/enrol`. The
Listings line a mill touches is gated as before.

**The Mill lines** (SM.12a). One per mill row, after the Bids lines, headed
`<port> mill <org> <ore>:` — lane v14 authors two, `ceres_port mill
freeport_exchange metal_ore` (into `metals`) and `ceres_port mill occator
ice_ore` (into `volatiles`):

- `[ready]` "nothing milled yet; {n} t of ore waits; 5 to 2, 20 t a batch, at
  most 40 t an IC day." or "{k} batches have milled {o} t of ore into {p} t of
  {into}, the last at {stamp}; {n} t of ore waits; …" — ordinary play.
- `[pending]` "not seeded yet." — the clerk has not made the house's row yet.
- `[flagged]` "its ledger cannot be read." (store fault), "its ratio no longer
  matches its ledger." or "its product no longer matches its ledger." (a
  mill's ratio and product are fixed for its ledger's life: author them back),
  "its storefront cannot be read."

The Listings line of a milled good nets the units milled and not yet listed
(", {u} t milled and not yet listed"), and reads `[flagged]` "its mill ledger
cannot be read." when the ledger or its counter does not add up; that line is
gated, so it shuts the desk. A restock waits while a buyer's Draw on the pool is
in flight: the line stays `[ready]` with its "in hand-over" and "milled and not
yet listed" clauses and nothing pages — a delay, never a loss.

- **A split restock** (the listing and its mill counter apart; a store fault,
  never a code path): the restock is refused each day, the drift check pages
  and the Listings line reads `[flagged]`. Run `@market/vendor withdraw
  <listing>` on that ask; the stock arm's list step then re-lists the whole pool
  and sets every counter of that good's mills to its ledger total. The once-a-boot
  warnings name the same remedy ("… @market/vendor withdraw <listing> re-lists
  the whole pool").
- **A removed mill row**: the units it milled and the clerk had not listed make
  the drift check page and the Listings line read `[flagged]` until staff run
  `@market/vendor withdraw <listing>` on that ask; a sell-out of the ask to 0, or
  a lapse the sweep deletes, clears it the same way.
- **Re-adding a removed row** (O-7's rule): re-add it only together with a
  withdraw of its good's ask, or when that ask has not been listed afresh since
  the removal. Otherwise the same ore names the same ledger again, its owed units
  are units already listed, and the drift check pages with the Listings line
  `[flagged]` until a second withdraw.

**The Dispatch line** (SM.12b). One for Occator Rim's yard, after the site port's
last line, headed `occator_port dispatch occator:`. It reads `[ready]` "2 rigs in
the Occator Yard's bay; the site is not open, so nothing is filed.", "…; nothing
filed yet.", "{out} of {rigs} out, {working} working a plan, {filed} filed in
all; {day} t of ice ore delivered to its storefront today, {total} t in all." or
"its blocks read worked out in {ore}; … parked in the … bay, {total} t delivered
in all."; `[pending]` "waiting on the Registry's seeds, licence and survey."; and
`[missing]` "the yard is not laid up.". `[flagged]` is "{what} cannot be read."
(a rig's record or hopper, the delivery ledger, the yard hold, the storefront),
"its licence account is not active.", or one of four rig orders, each naming its
remedy. The staff recovery commands below replace the old pad-placement workaround:

- "rig {n} ({mark}) is stranded on the ground. Staff bring it into its bay with
  @tacsim/tv home #{tv}." — run the named command and wait for completion.
- "rig {n} ({mark}) stopped: {why}. Staff clear its plan to start it again." — a
  plan ended on a right, the dark registry or a full chart, or a stranded rig
  staff have since brought back into the bay ("stranded"). Use `@tacsim/tv close #<rig>`
  to clear its work after correcting the cause.
- "rig {n} ({mark}) is held by staff; strike its plan to start it again." — a
  plan staff cleared. `@tacsim/tv close #<rig>` removes it, and the dispatcher
  may file afresh.
- "rig {n} ({mark}) holds ore its last unload left in the hopper. Staff unload it
  as the dispatcher (+tv/{n} unload go) to start it again." — use
  `@tacsim/tv unload #<rig>` once the hold has room for the whole hopper.

### Staff rig recovery

Royalty or a character with `SIM_ADMIN` can operate on an explicit rig object id:

```text
@tacsim/tv close #<rig>
@tacsim/tv home #<rig>
@tacsim/tv home #<rig> #<hull>
@tacsim/tv unload #<rig>
```

`close` closes the excursion, cancels the rig's active work, fill plan and queued
unload, and releases its mining pocket locks. It leaves the rig where it stands
and preserves its hopper and charge. A close with the rig out of its bay abandons
it: the rig stands where it is, flagged abandoned with the instant, until staff
bring it home; nothing else clears the flag, no act takes it out again, and its
carrier cannot lift with it out. The operator is told once.
Use it to clear another pilot's orphaned work after correcting the underlying cause.

`home` performs the same cancellation and requests return to the rig's existing
assigned bay room and compartment. The hull must be docked at a site or normal port.
The request is durable before placement; the surface tick completes it, including
after restart. It preserves the hopper and charge; bay charging starts when the
return is confirmed. Use this for a stranded rig or a rig staff moved out of place.
A home of an abandoned rig is a recovery; the rig's black box names the staff
member who recovered it.

`home #<rig> #<hull>` brings an abandoned rig into another hull's bay: the named
hull must be a carrier with a readable bay and room in it, settled on the site the
rig stands on (any hull — another player's or a house's). A rig that is not
abandoned is refused ("home it into its own hull"), as is a hull not settled on
the rig's site, a bay with no room, and a rig whose lease has lapsed. The rig
stays abandoned until the placement lands; its black box closes only then, naming
the hull it was brought into and the staff member who did it. While the request
waits (the hull lifted, its bay changed or filled) the notice names its remedy —
`@tacsim/tv home #<rig> #<hull>` again, into that hull or another on the site — and
`@tacsim/tv close #<rig>` cancels it in place, the rig still abandoned. The rig's
lease is untouched: the yard still leases it to its lessee on the first hull, and
the recovering hull lifts with it aboard. What either party may then do with it is
not yet ruled (doc 23 §8).

A blocked home reports its reason once to the staff member and operator. Correct
the cause and let it retry, or issue `@tacsim/tv home #<rig>` to replace the request
with the current assignment. `@tacsim/tv close #<rig>` cancels a pending home in
place, including when its original staff member is no longer available. The
original staff member's committed request can finish after their role is revoked;
starting another recovery still requires current staff permission.

`unload` transfers the whole hopper to the assigned hull's hold while the rig is in
its bay and the hull is docked, including at a normal port. Every kind of ore must
fit together within the hold's capacity. Reserved hopper stock, unreadable inventory
or insufficient room refuses the entire operation without moving ore or cancelling
work. A successful unload also closes the excursion and clears active work, the
fill plan and any queued unload left behind by an operator who lost the helm.

These operations retain the lease and deposit: they do not refund, renew, return or
reassign a lease. They keep action ordinals and inventory history, so an old completion
cannot resume cancelled work. A request acknowledgment is not completion; wait for
the recovery result. A pending home holds new rig work, departure, lease return and
repossession until it completes or staff cancel it.

**Pre-launch compatibility:** the optional recovery receipt and notification fields
keep schema 1 and need no migration; existing records without them still load.
Older binaries cannot read records carrying these fields, so rolling back past
this change requires a matching earlier snapshot.

### Survey commissions (surface mining, doc 20 phase 2)

`+survey [<id>]` shows Occator's four globally finite offers: `ahuna-a`,
`kerwan-f`, `juling-k` and `occator-p`, for blocks A, F, K and P at their named
sites. Each pays 500 cr for all 256 pockets sounded at R2 within seven IC days
of acceptance. The economic contract has one additional IC day for settlement;
work due after the seven-day deadline never counts. `+survey/accept <id> [go]`
and `+survey/cancel <id> [go]` preview before committing. One unfinished
commission is allowed per gateway account, across its characters.

The authoritative `tacsim.survey` family records the current attempt in each
board slot, its exact contract and accounts, coverage and completion. Only
successful Sound/QuietSound acts begun strictly after acceptance advance funded
work, by hand or plan. Scans, cores, existing chart coverage and other pilots'
readings are excluded. Chart deletion and reboot preserve progress and cannot
repeat payment. A completed board entry stays closed; new commissions need new
IDs. No chart sale or transfer is implemented.

Funding follows durable acceptance: the port tick has Occator accept and escrow
the reward only after the authoritative row exists. An orphaned offer cannot
charge Occator. "Waiting for funding" calls for checking Occator's available
credit and the economy's readiness; it is not a paid promise. "Survey logged;
settlement pending" means the completion receipt exists and the economy still
owes its settlement pass. Inspect the contract named in the filing notice for
escrow, expiry or pending delivery. Funded cancellation records an authoritative
receipt and stops progress; the original contract's cancellation outcome then
refunds Occator. Unfunded filings cancel through the economy's contract API.
Expiry also refunds Occator. An unfinished offer reopens only after its refund
completes. Generic contract commands cannot amend the commission's frozen fact
references or consent.

The scoped `tacsim.survey.logged` and `tacsim.survey.cancelled` facts answer only
for that receipt's exact contract, revision and immutable consent. Their private
evidence is available to the contractor, Occator's authorized representatives
and staff, not arbitrary readers of the public contract. Keep the survey rows
with the economy's contracts and journal during backup or restore; deleting a
row is not a repair.
This adds a typed family and mechanical definitions, with no chart migration
or credit backfill. Pre-launch rollback must retain their matching store and
definition history.

### The cost lane by hand (surface mining, doc 20 cut SM.12c-lane)

No CI job runs the surface-mining cost lane (the owner's O-28 default (i),
provisional); the `ci.yml` comment block "Doc 20 cut SM.12c-lane" names it. Run
it by hand, from anywhere in the tree, under bash:

```sh
scripts/cost-lane.sh
```

Run it **after `scripts/harness-weekly.sh`, never beside it, and never on a host
serving players**: the month competes with everything else on the box for its
cores, and its timing figures are the box's own. It runs two release tests in
order — the surface tick's gate at ten TVs, then the `#[ignore]`d IC month — with
`TACSIM_ASSERT=1`, and writes **`cost-lane.json` at the repository root**
(ignored by `.gitignore`'s `/cost-lane*.json`). `TACSIM_COHORT_TVS` is **30 by
default** (the script sets it when unset), the cohort the recorded month was
taken at. The test's own default, 64, kits up since the owner raised the
economy's per-party cap of live contracts
(`mush_economy::MAX_LIVE_CONTRACTS_PER_PARTY`) from 32 to 100 on 2026-10-26
(O-19c): a one-IC-day smoke at 64 TVs ran green that day, and no whole 64-TV
month is on record yet. `TACSIM_COHORT_IC_DAYS` (1 to 30, default 30) shortens the month; 5 is the
smoke. The month at 30 TVs took about 7.5 minutes on the build box and 12
minutes on conclav.dev (730 s), where `scripts/vps-gate.sh --kind cost-lane`
runs it by default since doc 43 cut TS.21: its lens is absolute (5,000 us at
the p99, no baseline file and no host in it), so the box it is read on is the
whole of its gate. conclav.dev read the tick gate's minimum p99 at 887 us and
the month's at 2,053 us at main `a2ef4075`.

**Rollback.** The cut's decision (c) keeps the surface unload's hopper markers one
real hour (`RingEntry.keep_s`; every other marker keeps the day). A build from
before SM.12c-lane cannot decode a hopper ring that carries `keep_s`, so a
rollback past this cut fails to read those rings; harmless pre-launch.

### Held launches: `@tacsim/port clear #<hull>`

A filed passage whose launch cannot happen (the destination domain paused, the
charter revoked, the pilot ashore) is **held**: the burn is committed, the pilot
is told once, staff are paged. When the cause clears it launches the frozen plan
at its own instant. `@tacsim/port clear #<hull>` stands the clearance down: the
ticket stays as the record, nothing burned is refunded, and the pilot is told.

### Buyout, release, revocation and dormancy (doc 18 cut IC13)

**Mining after buyout.** Once active economic title passes, the owner can refit
the programme Dray and lease rigs under the ordinary licence, fee and deposit
rules. These services use current title and the hull's current active,
pilot-owned hold; a surviving graduation record grants no rights after title
transfer. Missing or damaged hull or hold state refuses service. An existing
lessee can still return their rig after losing helm. No schema migration is
needed.

**`@coop/revoke <pilot>=<why>`** (staff) ends a First Captain's charter now and
takes the Dray back into the Co-op's pool. `<pilot>` resolves anywhere in the
world, wherever you stand: a name or alias (`Ash`), `*Ash`, or `#<dbref>`, and it
must be a player. `<why>` is 1 to 200 bytes; it is recorded on the enrolment with
your name and **shown to the pilot** in the revocation notice. The revocation runs
the same recall a week without a departure makes, under the same rule: the hull
docked at Ceres, her cargo hold empty, nothing filed or at the counter, no goods
moving. Otherwise it refuses with the reason ("Not revoked: …") and writes nothing.
To end only the lease, anywhere, use `@contract/cancel #<lease>`; the tick's
return arm then takes the hull back once she is docked at Ceres with an empty hold.

**The recall arm's pages** (each once per hull per boot, then re-checked every 24
fires):

- *"the hull is dormant but cannot be recalled where it is"*: a chartered Dray
  has gone a week without a departure but is away from Ceres, carries cargo, or
  has something in flight. Her sailing plan is held (the pilot is told). Get her
  docked at Ceres with an empty hold — the pilot's own departure resets the week —
  or `@coop/revoke` once she is.
- *"a revoked hull is not back in the pool"*: a charter ended elsewhere (staff
  `@contract/cancel`, a lease end that retried, a refunded buyout whose re-lease
  failed) and the hull is not docked at Ceres with an empty hold. Staff move her
  cargo or the hull by hand; the arm returns her once she is.
- An unreadable dormancy read (a voyage, ticket or sailing plan that does not
  read) never recalls; it pages once and waits for the document to be repaired.

A dormant hull with a **filed voyage** is never touched by the recall arm: the
launch arm's held-launch page (above) is the page, and its runbook is
`@tacsim/port clear #<hull>`. A burned ticket counts as a departure, and an
unburned filing lapses on its own, so the recall arm adds no second page.

**The buyout's error pages.** Both self-heal; neither needs a staff act unless the
economy sweep keeps failing:

- *"the lease end is retrying"*: `end_lease` returned `Retrying`. The verb
  cancelled its own buyout (the pilot's money comes back) and left the enrolment
  buyout-pending; when the sweep finishes the lease, the observer re-charters the
  pilot on the same hull. `@contract/show #<lease>`.
- *"the buyout's refund is retrying in the economy sweep"*: `cancel_contract`
  answered that its own refund unwind was refused, so the escrow is still reserved
  and the contract is still in force while the sweep retries. The pilot was told
  the money is on its way back. `@contract/show #<id>`. When the refund lands the
  contract goes Cancelled and the observer re-charters the pilot.

**The recall's Retrying window.** When a recall's `end_lease` returns `Retrying`,
the enrolment is already revoked but the lease is still Active with a pending
terminal. During that window the pilot can still board, undock and run the queue
(the operate gate reads the lease, as for every lease end that retries), every
sale refuses with the "books cannot be read" line, and `+coop` still prints the
charter line. Once the sweep ends the lease, the return arm takes the hull back if
she is docked at Ceres with an empty hold, and otherwise pages "a revoked hull is
not back in the pool".

### No way back once a ship coasts (doc 54 unit DP.2)

A departure that names `arrive=` or `fuel=` writes new keys into the voyage, the
burn ticket and the sailing plan (`coast_s`, `asked`, `arrive`, `fuel_t`). Those
records refuse keys that they do not know. **A server from before the coast cannot
read a world that holds such a ship or such an order**, not even after the ship has
arrived, since her ticket stays. Take a backup before the redeploy that brings it
(doc 52) if the world is to be kept. Worlds from before it read as they did, and a
bare departure writes no new key.

### The play rate: the rate-24 deploy line

Play runs at **24 IC seconds per real second**, and the Rate line refuses
enrolment at any other rate on a production world. The rate is a global knob
that moves contracts and cooldowns, so it is set **only on an owner-approved
redeploy**: `@tacsim/time rate=24` on a kept world, or `IC_RATIO=24` (the
`[game].ic_ratio` the deploy renders) on a fresh store. Never flip dev1's rate
for a session: to get through a wait in a play test, skip the clock ahead (above,
"Skipping the clock ahead").

### Kept worlds: the boot never upgrades a latched pack

A world latched at an older station or lane version keeps it across every boot.
Take a new shipped version by hand: `@atlas/pack plan <pack>`, read the plan,
then `@atlas/pack apply <fingerprint>`. Doc 18 cut IC12 shipped
`neighborhood.ceres_freeport` at version 2, and cut IC14 ships
`neighborhood.stickney_yards` at version 4 (three meta-text clauses struck from
its boards); a world latched at an older version of either takes it that way.

A pack names the exact version of each pack that it requires. So take a new
version also when its plan says "No entry changes": that apply only moves the
version, and without it a later change to a pack that requires this one is refused.

Stickney Yards is at version 5 since B-570: the observation gallery has two
windows. The ten packs that stand on it moved with it, and none of their entries
changed. Plan and apply all eleven, in this order:

1. `neighborhood.stickney_yards`
2. `tacsim.cast.stickney_yards`
3. `neighborhood.phobos_exchange`
4. `tacsim.relay.luna_ceres` (it also requires the shipped lane pack)
5. `tacsim.passengers.stickney`
6. `tacsim.passengers.ceres`
7. `tacsim.quests.first_steps`
8. `tacsim.quests.leila_followup`
9. `tacsim.quests.safe_passage`
10. `tacsim.quests.survey_work`
11. `tacsim.quests.guided_onboarding`

No person, booking or quest is touched. Until then the world runs as before.

Four quest packs changed on 2026-12-28: `tacsim.quests.first_steps` 4,
`tacsim.quests.leila_followup` 4, `tacsim.quests.survey_work` 4 and
`tacsim.quests.guided_onboarding` 10. Plan and apply them in that order. The plans
of the first two retire one quest each, Dov Akintola's fittings and Leila's trade:
nobody can accept those from then on, and players who have accepted one can still
finish or abandon it.
Version 10 of the tour changes texts only against version 9: its steps and Dov's job name
the port shops of PT12. A world at version 8 takes version 10 at once: its plan creates one
quest, `quest.dov_milling`, changes five and retires none. A quest that a player has
accepted keeps its old text, which is still true.

The lane is at version 57 since the lode test: Ceres bids for 18 minerals and four finds
([how to switch the trial on](#the-trial-at-ahuna-flank-lode-test)). Version 56 is doc 53 unit
CL.13b: Stickney Yards makes and sells decoy canisters. The relay pack moved with each, and none of
its entries changed.

**Between the restart and the lane pack no ship can leave a port.** This holds for every new version of the
lane: the server looks for the version that it ships, and until that one is applied a departure answers "passage
cannot be planned right now. Nothing was burned." and the log repeats that the lane could not be read. So have
the packs ready, and plan and apply them at once after the restart, in this order:

1. `tacsim.lane.ceres_phobos`
2. `tacsim.relay.luna_ceres` (after the packs above, if the world has not taken them)

The good and its works recipe come with the server and need no apply. Until the lane is
taken no port sells a canister, so a ship's spent decoys wait for one from a works.

The cast of Ceres is at version 2 since the port shops (PT12): it has one more person, the armorer
Ines Zabala-Quinn, at the counter of the Dockmaster's Office. The shops themselves come with the server
and need no apply (`crates/tacsim/content/market/shops.json`). Until staff apply the cast, the shop of
arms and parts has no keeper, Dov Akintola signs for its rounds as before, and no client shows the armorer.

1. Note what `@econ/census`, `@industry/census` and `@tacsim/port status` say.
2. `@atlas/pack plan tacsim.cast.ceres_freeport`. It must create one entry, `npc.zabala_quinn`, change one,
   `npc.kalu` (one sentence of his background: he buys the minerals and finds), and retire none.
3. `@atlas/pack apply <fingerprint>`.
4. Look into the Dockmaster's Office. The armorer stands there, and `+market/list shop=arms` lists their
   rows.
5. Read the three reports again. The apply moves no money, no stock and no listing, so the money drift is
   zero, the balance of matter is the same, and the port has no new line that is not ready.

**Never retire `tacsim.cast.ceres_freeport` to undo this**: that takes every person out of Ceres, among them
those who sign for its houses. To take out the armorer alone, use `@destroy` on them by number. The shop
stays open without a keeper, and Dov Akintola signs again. Going back to an older server needs no
content step: it knows no shops, and leaves the cast and the armorer as they are.

Do not deploy a build of main that has CL.13 (b44a8274d) and lacks CL.13b. Its bay records
name no good for a decoy rearm, and a build with CL.13b cannot read such a record: the ship
is held until staff repair it. No deployed world ran one by 2026-12-24.

### The trial at Ahuna Flank (lode test)

At one site a sounding tells echoes, and a rig takes one core at a time (`help mining`). It is off by
default. The goods, the shop `assay` and the odds come with the server; the bids are in the lane pack.

The switch is the key `SURFACE_TRIAL_SITE` in the box's `instance.env` of the repository
(`deploy/dev1/instance.env`): `ahuna_port` is on, empty is off. Every deploy installs that file on the box and
`deploy/instance/render.sh` writes the line `trial_site` from it under the one `[tacsim.surface]` table of
`mushd.toml`. Do not edit `mushd.toml` on the box: the next deploy and the bring-up both write it anew, and a second
`[tacsim.surface]` table is refused. dev1 has the trial on, and dev2 has it off.

The raids go on during the trial. Where `RAID_DIRECTOR` is true, raiders land at the site when three rigs are out
there with at least 1 t of ore aboard, whoever owns them, and at most once in 12 IC hours.

**On:**

1. Set `SURFACE_TRIAL_SITE=ahuna_port` in the box's `instance.env` and commit it. Deploy the server and the Unity
   client of the same commit. An older client does not know the new goods.
2. A fresh world has applied the cast, the lane and the relay by itself at its first boot, so go to step 3. On a
   world that was kept, at once after the restart apply `tacsim.cast.ceres_freeport`, then
   `tacsim.lane.ceres_phobos`, then `tacsim.relay.luna_ceres`, as above. A restart does not apply a pack, and until the lane is applied no ship
   can leave a port. The 22 bids follow within some minutes of game ticks.
   `+market/list shop=assay` at Ceres lists them, and `@tacsim/port status` must not name one as missing.
3. The log says at the start `the lode test is on`, with the site and whether the table is the shipped one.
   Sound at Ahuna Flank: the answer must name an echo and no class. If it names a class, the log has one
   error with the reason: a table that fails its checks leaves the site as every other one.
4. The quest pack has two commands, on a fresh world too. `@atlas/pack plan tacsim.quests.ahuna_minerals` must
   create two quests and retire none. Then `@atlas/pack apply <fingerprint>` with the fingerprint that it prints.
   Dov Akintola now asks for five cases of smelling salt, and Ma Petrossian for three cases of bone phosphate,
   whoever has done the mining step of the tour. No boot applies this pack, on a new world either: without the
   trial nobody can mine a case. It requires version 10 of the tour.

**To tune the odds** without a build, copy `crates/tacsim/content/surface/lode_ahuna.json` to the box, set
`trial_table = "<path>"` beside `trial_site` in the box's `mushd.toml`, change the copy, and restart. No key of
`instance.env` carries that line, so add it again after each deploy. A new table changes what lies
in the holes that nobody emptied, and never their tonnes. Prices and intakes are in the lane pack. Each core
writes one line to the log, `a core of the lode test`, with the depth, the sign, the grade and the worth.

**Off:** first `@atlas/pack retire tacsim.quests.ahuna_minerals`, so that nobody new is asked for a mineral;
whoever has accepted one of the two quests can still finish or abandon it. Then empty `SURFACE_TRIAL_SITE`,
commit and deploy, which takes both lines out of `mushd.toml`. A core in flight ends as plain ore. Leave the
other packs as they are, so that players can sell what they hold. To switch the trial on again, plan and apply
the quest pack again too.

**Back to an older server** needs three things first. Take both lines out of `mushd.toml`, since an older server
refuses a config with a key that it does not know. Unload every hopper and land every ship: an older server cannot read an
unload of more than 8 goods or a voyage with more than 16. And a hold that sold more than 128 times within a
real day has a longer ring of markers than an older server reads. An older server also starts the log of each
rig that took a core anew.

### Applied-marker retention (doc 18 cut IC14)

A sale settles on the inventory module's applied-marker mirror, and the marker is
also the move's replay guard across a reboot. Retention is a **bound, not a
closure**. Each source endpoint (a hold, a storefront) keeps at least its newest 32
markers and every marker younger than a real day, at most 512; a full ring of
markers all younger than a day refuses the next move out of that endpoint ("this
endpoint has recorded too many moves in the last day to record another; try again
later") rather than drop a guard. The mirror still holds 4,096 markers and still
goes dark world-wide past that (every inventory fact answers nothing, every sale
into a bid lapses unpaid); that now takes roughly 128 endpoints each holding 32 or
more. The rings of endpoints that stop writing (a destroyed vault, an abandoned
character's) are never pruned, so retained markers still grow slowly over a
world's lifetime. A sale disputed for longer than a real day may lose its marker
while it waits; if it is then refunded or lapses, the market pages that the
hand-over "could not be confirmed" and does not restore the bid, so check the
house's stores with the page's `@inv/show` before settling the seller.

**Watch the `Markers` line** of `@tacsim/port status`: `markers: <n> of 4096
applied markers held.` is `[ready]` up to three quarters of the cap and
`[flagged]` past it, and the port tick pages once per boot when it is flagged.
A flagged line is the operator's signal; it never closes enrolment. The
`inventory facts` line goes `[missing]` (and closes enrolment) only once the
mirror is actually incomplete.

## Onboarding and chargen gating (M9): `[onboarding]`

New-player creation runs through the same front door on both transports
(`ssh create <account> <password>`, or web registration). By default a fresh
character plays immediately — the pre-M9 behavior. The `[onboarding]` section
turns on a **chargen-then-approval gate**:

```toml
[onboarding]
chargen_required = true    # off by default
start_room = 10            # #N the character is moved to once approved
start_room_unapproved = 11 # #N the restricted chargen area (defaults to start_room)
```

Room ids are object numbers (`#N`); both default to `#0` (Limbo), so turning the
flag on with no rooms configured still works — Limbo doubles as the chargen area
and the restriction is enforced by the gate rather than by walls. What the gate
does when `chargen_required = true`:

- a newly created, not-yet-approved character is placed in `start_room_unapproved`
  (the `ObjCreated` observer), **not** the live start room;
- on connect it is greeted and pointed at chargen (`+chargen`) — transport-agnostic,
  so SSH and the web client behave identically;
- it is held to a small allowlist — chargen (`+chargen`/`+stat`/`+sheet`),
  `look`, `say`/`pose`, `help`, `who`, `quit`, and the OOC channel management verbs
  — and everything else (moving onto the grid, exits, `home`, `+roll`, building)
  is refused with a "finish creating your character" notice;
- **staff (Builder and up) and already-approved characters bypass the gate.**

`+chargen/submit` finalizes the sheet (re-validated), flips it to
`Pending(job)`, and opens a `pilot-chargen` approval job. When a staffer
`+job/approve <job>`s it, the handler stamps the sheet **Approved**, moves the
character to `start_room`, and re-renders — the gate then passes on its own
(the sheet is Approved), so nothing else has to be un-wired. Denying/bouncing the
job leaves the character in chargen to keep editing.

Persistence: the sheet is a `sheet:tacsim` **attribute on the player's object**, so
it rides `obj:*` write-through; the approval job is a `mod:jobs:*` document. Both
a submitted-but-Pending sheet **and** its later Approved stamp survive a reboot —
CI-tested in memory and against a live Redis
(`crates/mushd/tests/durable_process/persistence.rs::onboarding_persistence_round_trip*`). The
full new-player→chargen→submit→gate→approve→play journey over real SSH is
`crates/mushd/tests/world_journeys/onboarding_e2e.rs`.

## Observability (M9): metrics, health, structured logging

**`GET /healthz`** (always served) returns a small liveness JSON — `ok`,
`uptime_s`, `version`, `connections`, `loop_lag_ms`, `world_loop_unixtime`,
`store_ok` — suitable for a load-balancer probe or an uptime check. It is read
lock-free (no full metrics snapshot per hit), so it is safe to poll hard.

**`GET /metrics`** serves Prometheus text (`Content-Type: text/plain;
version=0.0.4`), gated on `[web].metrics_enabled` (**default `false` — opt-in**;
set `true` to serve it). It is served on the **same `[web].listen`** socket with
**no auth**, so enable it only when you will scrape it from your monitoring host
over the private network or keep it behind the reverse proxy — an M8→M9 redeploy
does **not** begin serving it unless you opt in. It exposes **only aggregates** —
connections by transport, commands processed, world-loop lag (last/max gauges + a
bucketed `mush_loop_lag_ms` histogram, p99 derived), a
`mush_world_loop_last_iteration_unixtime` liveness heartbeat (alert on staleness:
a loop wedged inside a handler freezes it while the lag gauge stays low),
scheduler queue depth, object counts by kind, store
read-only/write-queue-depth/last-ack, pending-receipt custody/overload,
IPC ReAnnounce protocol violations, NPC active/thinking, and LLM
calls/tokens/cost by feature and provider. It never carries per-player data,
prompts, tokens, or API keys. Metric families are `mush_*` (e.g.
`mush_connections{transport="ssh"}`, `mush_commands_total`,
`mush_command_deferred_total`, `mush_command_defer_timed_out_total`,
`mush_objects{kind="room"}`, `mush_store_read_only`,
`mush_commit_pending_custody_items{kind="barrier"}`).

The registry is a single shared handle: the transports bump connection counters,
the world loop feeds the lag histogram every iteration and publishes the
world-owned gauges (object scan, NPC/LLM aggregates) throttled to ≤1/s, and the
store writer stamps write-queue depth and last-ack age. Staff **`@stats`** reads
the same live registry (connected split ssh/web, loop-lag p99, store write-queue
depth, NPC active/thinking, today's LLM spend by feature). That `/metrics` +
`/healthz` + `@stats` all reflect real state is CI-tested end-to-end in
`crates/mushd/tests/world_journeys/web_e2e.rs::metrics_healthz_and_stats_reflect_real_state`.

**The authoritative lane** (H3) is measured event-by-event by the store writer,
not sampled: every settled authoritative commit feeds
`mush_authoritative_slot_hold_ms` (how long the single pending-intent slot was
held, from the exact reservation receipt to the checkpoint — transient reserve
back-off is not counted), `mush_authoritative_bundle_bytes` (the canonical
encoded size the 16 MiB cap check measured) and
`mush_authoritative_replay_writes` (against the 1 024-write cap), plus
`mush_authoritative_commits_total{outcome="finalized|refused|integrity|quarantined"}`
and the gauges `mush_authoritative_slot_held` (0/1),
`mush_authoritative_slot_held_since_unixtime`, `mush_authoritative_last_bundle_bytes`
and `mush_authoritative_last_replay_writes`. Alert on `slot_held` staying 1 while
`slot_held_since_unixtime` does not advance (a wedged commit), on any
`integrity`/`quarantined` increment, and on the bytes or writes histograms
filling their top bucket (a bundle at the cap). `@stats` renders the same lane
as one line. Every number is an aggregate; no token, hash, owner or key is
exposed. The scale harness that exercises this lane on demand
(`crates/mush-contract-tests/tests/ci_policy/scale_harness.rs`) runs in the CI `scale`
job on `workflow_dispatch` or the daily schedule, never on push. The same
harness reports the economy's cold journal replay phase by phase
(`scale_cold_journal_replay_phases`, scales from `SCALE_PROFILE_SCALES`,
default `25000,50000,100000`) over a journal it synthesizes in milliseconds;
`docs/design/12-economy-checkpoint-review.md` reads those numbers.

**The economy journal** (J1, doc 12 D-12-1/D-12-3) is sampled with the other
world-owned gauges: `mush_economy_journal_entries` (transactions the journal
holds), `mush_economy_journal_per_hour` (posted per hour since the economy
booted — the growth rate the checkpoint decision keys on),
`mush_economy_replay_us_per_entry`, `mush_economy_replay_ms` (the last cold
replay, the C17 timer) and `mush_economy_fetch_ms` (the last boot's namespace
fetch, which that timer never saw). `@stats` renders them as one line —
`Economy journal: N entries, R/h since boot; last replay E ms (U us/entry;
fetch F ms); the 5s line is ~L entries: D` — where `L` is the entry line
derived from the measured per-entry cost and `D` the projected days to it at
the current rate. Watch the rate: at the design rate in doc 12 §9 the line is
weeks away, and the RAM lines in D-12-4 bind first.

The economy keeps only the newest journal transactions in RAM as full records
(`[economy] tx_tail_max`, default 20 000; doc 12 J2). Older ones stay reachable
by id through the journal-derived index and by page through the store-read
seam: `@econ/history` reads sealed chunks below the tail off the world loop
(up to 8 pages of 4 chunks per command), and `@econ/reverse` of an old
transaction reads its chunk and reverses on re-entry. Eviction happens in the
economy sweep, never on a post. A rebuilt approval window (`@account/approval
… window=`) folds from the tail and logs a `warn` when the tail starts after
the window floor (doc 12 J2-D1).

**The economy checkpoint** (J3, doc 12 §5.2–§5.5) is written by the economy
sweep every `[economy] checkpoint_every_entries` journal entries (default
10 000; 0 writes none) as `checkpoint:{seq}` plus immutable
`checkpoint:{seq}:idem:{n}` parts, after a **write-time drift check**: the
live projections are compared with a journal-authority shadow the store
folds on every post, and a mismatch writes nothing and freezes the economy
(`@econ/unfreeze` clears it; the boot log names the first mismatch). Boot
seeds from the newest checkpoint whose parts are present and hash to the
head and whose state hash recomputes, and replays only the tail; any other
checkpoint is ignored at `error` and the journal replayed whole — a
checkpoint is never authority. The boot log line `economy: journal replayed
at boot` carries `from_checkpoint`, `replayed` and `checkpoint_ms` (the
time selecting, validating and seeding from the checkpoint took; it roughly
matches the decode it saves while the parts carry every idempotency row —
doc 12 J3 as built). Two heads are kept; the
next write sweeps older ones. A document lagging a version older than the
checkpoint heals without a drift verdict, said at `info` (doc 12 D-12-2).

**Key documents and the idempotency gate** (doc 13 W1). Every post also
writes `idem:{sha256}` beside its journal entry — the key's record, kept
forever and never loaded at boot (the boot manifest's `skip_key_prefixes`).
Checkpoints are format 2 and carry the key filter as `checkpoint:{seq}:bloom`
(a few megabytes per million keys). A journal older than the cut is
backfilled by the sweep, 2 000 documents a fire, and `economy: the key
documents are backfilled` marks the end. The RAM window (W2) keeps a posted key
for `[economy] idempotency_window_secs` (30 days) and at most
`idempotency_window_max` keys (1 000 000), whichever bound is smaller; the
sweep evicts past either, and `economy: idempotency window trimmed at boot`
says what a boot trimmed. A post whose key is neither in RAM nor certainly new
is refused with *"that request is being checked against the ledger's history;
try again shortly"* while the document is read off the world loop; the retry a
moment later is decided. Sweep-driven settlements and contract transitions
treat that as a wait, never as a failed attempt. A reversal of a transaction
older than the window takes the same journal read as one older than the RAM
tail. A journal older than the cut is not evicted until its key documents are
backfilled.

**The narrow fetch** (J4, doc 12 §5.6) needs no configuration. Beside every
checkpoint head the economy writes `boot-manifest`, naming the journal chunk
below which the next boot need not fetch; the loader reads it first and lists
the namespace without those chunks (`namespace fetched narrowed to its boot
manifest` at `info`, with the floors and `fetch_ms`). If the checkpoint the
manifest stood for no longer holds, the boot log shows `module cannot boot
from its narrowed namespace; fetching it whole and delivering again` at
`warn`, the manifest is cleared, and the boot is a full replay; the next
checkpoint writes a fresh manifest. Every module's namespace fetch is now one
`JSON.MGET` per 256 keys rather than one `JSON.GET` per key.

**The ledger archive tier** (J5, doc 12 §10) is off by default. With
`[store.archive] enabled = true`, a pass runs once a UTC day inside `window`
(`03:00-04:00`): it copies every **sealed** ledger chunk of every module
namespace the store holds and the archive does not to
`<data_dir>/<dir>/<ns>/<log>/{first}-{last}.seg` (one gzip member per chunk,
a sibling `.idx.json` per segment), reads each back and verifies its SHA-256
before the index admits it, and then — only if ledger bytes resident in the
store exceed `high_watermark_mb`, and only for chunks the archive copied at
least `retain_hours` ago — purges the store of them, oldest copies first,
down to `low_watermark_mb`, at most `max_purge_per_pass` a night. The open
tail is never copied or purged. Reads fall through at the store, so a boot
still replays the whole journal, `@econ/history`, scene archives and canon
read purged chunks without knowing, and a chunk in neither tier is the same
contiguity breach it always was: a fail-closed boot. A chunk whose archived
bytes no longer hash to the index is treated as absent and said at `error`.
**The archive directory is money: back it up with the store.** `/metrics`
carries `mush_ledger_archive_chunks`, `mush_ledger_archive_purged_chunks`,
`mush_ledger_resident_bytes`, `mush_ledger_archive_last_pass_unixtime` and
`mush_ledger_archive_last_pass_ok`; alert on a pass that is not `ok`, on the
last-pass time going stale past a day, and on resident bytes climbing while
purges happen (the floor is holding everything back). Nothing purges on a
failed pass.

**Structured logging** is configured under `[log]`:

```toml
[log]
level = "info"      # a tracing env-filter; empty = honor RUST_LOG, else "info".
#                     e.g. "info,mush_llm=debug,mush_net_web=warn"
format = "pretty"   # "pretty" (console) or "json" (one object/line, for shipping)
file = false        # also write daily-rotating logs to <data_dir>/logs/<half>.log.YYYY-MM-DD
```

`format = "json"` emits one JSON object per line for a log shipper; `file = true`
adds a **non-blocking, daily-rotating** file appender under `<data_dir>/logs/`
(in addition to stdout), whose worker is held for the process lifetime. The file
is named for the **half** that wrote it — `mushd.log` for the all-in-one,
`gateway.log` and `server.log` in the split deploy, where both processes read the
same config and the same `data_dir` — and every event (file and stdout alike)
carries a `half=` field, so the merged journal of a gateway and the child that
inherits its stdio stays readable. Log lines carry paths and counts only — never
secrets (API keys are read by env-var name and never logged; raw tokens are never
logged). An unknown `format` degrades to
`pretty` with a warning rather than refusing to boot.

**Panics land in the log.** Boot installs a process-wide panic hook, so a panic
anywhere in the process — including the `.await` paths a `catch_unwind` cannot
reach and a supervisor sees only as an opaque join error — is logged at ERROR
with the fixed marker `MUSH-PANIC`, plus the thread, the payload, the source
location and a forced backtrace, and only then chained to the usual stderr
message. Grep the half's log file for `MUSH-PANIC` first when a process died.
The event goes through the same env-filter as everything else, so do not set a
`[log].level` that silences ERROR.

Two operational tradeoffs of the file appender are **deliberate**:

- **Lossy under pressure.** The non-blocking appender uses a bounded in-memory
  channel and **drops** log lines rather than block the world loop when it
  fills — so during an error storm some `info`/`warn` lines may be lost. This is
  intentional (the hot path must never stall on disk); the durable trail that
  matters — the LLM/staff **audit** — is a separate Redis stream, not this file.
- **No built-in retention.** Daily rotation keeps files **forever**; nothing
  prunes `<data_dir>/logs/`. Add external rotation — e.g. `logrotate`, or a cron
  sweep like `find <data_dir>/logs -name '*.log.*' -mtime +14 -delete` (the
  glob must cover every half: `mushd.log.*`, `gateway.log.*`, `server.log.*`).

## The weekly harness by hand

The TacSim scale harness (`crates/tacsim/tests/harness.rs`, 16b cut H through
cut U) runs daily in the CI `tacsim-harness` job (on the schedule and on
dispatch; the repository has been public since 2026-10-20, so hosted minutes
are free — the billing block this note used to cite dates from the private
repository of the project's first weeks), but a hosted runner is a shared
runner: its delta gates the deterministic block alone, and the timing gate is
live only on the host that blessed the baseline: **conclav.dev** since doc 43
cut TS.21 (D-43-6, 2026-11-03; conclav.io from 16c T-109 until then, below). So
the run that measures is still the owner's, on that box: by hand as `ghrunner`,
or `scripts/vps-gate.sh --kind harness`, which goes there by default. It is one
command from the repository root, under bash (Linux, or Git Bash on Windows):

```sh
scripts/harness-weekly.sh
```

It runs every ignored harness lane in release — the ground pulse, the arena at
the CI reach and at the authored reach, the ten-minute long run, the 24-pilot
fan-out, the lance lane and the minds lane — and then the **delta** against the
committed baseline, and stops
non-zero at the first failure. The two `cargo test` lines are the CI job's,
verbatim (a test holds them equal); only the environment differs. Since 17b
cut M4.5 every lane fields unit minds at the ROM (Class 0, the native stock
mind) where it fielded the reflex controller; the arena report's `reflex`
object is `motor` (no `ticks`, no `traces`) and its state histogram is
`minds.states_at_end`, off each hull's doctrine state.

**What asserts where.**

- **The script** exports `TACSIM_ASSERT=1`, so every lane asserts its absolutes
  (since 16c `T-109` the production VPS's lenses: 20 ms per wake on both
  cohorts, 22 ms per window on the CI cohort and 32 ms per window on the
  authored cohort, under the 40 ms `engaged_p99_ms` ceiling — ALIEN18's 12, 12,
  20 and 25 before it; 16b cut J.3c on the owner's word, 17.5 at J.3b; 16c
  Q26), the per-pulse bounds of `[tacsim.harness]` (share
  operations 768 since 16b cut J.3b), the memory growth, the frame bytes, and
  (16b cut AF.2) the largest arena snapshot the 30-second lane took against
  `max_snapshot_bytes`, printed with its encode and decode times on
  `harness_arena_snapshot` beside the lenses and outside the compared block, one
  snapshot asserted for every period of arena time the window stood in) —
  D-16-19's *assert locally*, on a box that is not shared. `TACSIM_SNAPSHOT_OFF=1`
  stops the 30-second lane taking snapshots; it is for measuring what the encode
  costs the lenses (off against on), the script never sets it, and an asserting
  run refuses it.
- **The minds lane** (`tacsim_harness_arena_minds`, 17b cut M4.2) collects every
  check into one `harness_minds_verdict` line per variant and panics once at the
  end: `held=` over exactly the plan's listed asserts (the decision's word until 2026-10-09) and
  `sound=` over the lane's integrity (never a decision input); see below.
- **The delta** (`tacsim_harness_delta_against_the_committed_baseline`) reads the
  fresh `harness-arena.json` and `crates/tacsim/tests/harness_baseline/arena.<os>.json`.
  It fails on **any** difference in the deterministic block (the world, the
  substeps, the counters, the weapons, the perception and motor totals and
  peaks, the machines' states at the end, the window peaks, the thresholds),
  printing one `harness_delta:` line
  per field first, and on a timing figure (the wake p50 and p99, the window p99)
  more than **20 per cent slower** — but only on the host that blessed the file
  (the same OS, core count and machine name). Faster by as much prints
  `re-bless when this holds` and passes. Since 17b cut M4.2 it also reads the
  four `harness-minds-<variant>.json` reports and compares each one's `minds`
  block against the baseline's `minds.<variant>`, folded in by 17b cut M4.5's
  bless beside the arena report's own `minds.states_at_end` (a baseline with
  no variant block says so and skips). A minds report older than the test
  binary is refused, as the arena report is, and a bless without all four
  fresh minds reports fails rather than writing a baseline without them.
- **The CI job** sets no `TACSIM_ASSERT`: it runs on a shared runner, whose speed
  is not a threshold (D-H-8), so there the absolutes are report-only and the delta
  is the one step that fails the job. The runner is never the blessing host, so
  on CI the delta gates the deterministic block alone.

**The lance lane** (`tacsim_harness_lance`, 16b cut Z.1; 16c N6). Twelve
machines a side — `TACSIM_LANCE_UNITS` (default 24) units of the fielded
catalog — on the shipped proving ground at the authored reach, fifty-four cells
apart astride the crossroads, dealt into lances of four, each side under a
scripted commander that is its own lowest unit: every squad ordered to engage at
the warm-up's end, then one squad a minute stepped through hold, advance and
withdraw while the others engage again, three orders a minute a side, for
`TACSIM_LANCE_ARENA_S` (default 120) arena seconds. Whatever `TACSIM_ASSERT`
says (every check it makes is deterministic, so the CI job's nightly run and
every `--kind harness` dispatch hold it; under the flag only until TS.21's
finding, when its span pin had been red unseen since `5993ba20`) it asserts,
at any knob, W8 — the span of control and the orders per commander per
minute — within `[tacsim.command]`, that the ledger's `ordered` lines are
exactly the orders the script gave, that the opening round landed on every
standing unit, that the span never exceeds what the script holds, and that the
sides fired. Since 17b cut M4.5 its hulls are unit minds at the ROM and the
span reads the minds' live orders joined to each unit's last `ordered` line;
since 17b cut M4.5c's row cut (a mind's view keeps every contact not known
friendly before a friend) the ROM's lances fight — before it Class 0's eight
rows were all taken by the eleven others of the hull's side, nearer than the
enemy, and nothing fired (STOP L, resolved by the owner's rulings of
2026-10-09). **Only at the lane's
defaults** (`TACSIM_SEED` 2350, `TACSIM_LANCE_UNITS` 24,
`TACSIM_LANCE_ARENA_S` 120, `TACSIM_WAKE_JITTER_MS` 0; the field line prints
`at_defaults`) does it also assert the figures the defaults' fight gives, each
held to that fight by fact pins (its end, and each first squad's standing
machines at its minute-one mark and at the release): the span **equal** to the
squads a side less one (since `4fe9a513f`, the security audit's Tier 1D arena
hardening, re-pinned by record on 2026-11-24: each commander holds its second
and third squads on standing machines and no squad rests on a wreck alone; from
`5993ba20` to that commit it read the squads a side, a first squad held by a
wreck that took the minute-one order and died before the release), the busiest commander
minute **equal** to the squads a side, each side's release on the tape once
for every machine its first squad stood, and the opening round plus one full
minute a side on the tape. Off them a lance can be wiped out, reach its
crossroads or take a mark a wake late, and the fight decides those figures.
Its timing is **report-only**: the
per-wake p99 is printed beside the per-wake lens and the per-window p99 beside
the authored window lens (20 and 32 ms since 16c `T-109`), and nothing is
asserted about either. It writes
`harness-lance.json`, which the delta does not read.

**The minds lane** (`tacsim_harness_arena_minds`, 17b cut M4.2; doc 17 §18 and
§22's M4). The relief cohort — `TACSIM_UNITS` (300) units, `TACSIM_FIGHTING`
(24) seated as frame sinks — fielded as unit minds (`Controller::Mind`) in four
variants run **fill first**: `fill_authored` (thirty-six Class I hulls a side on
`tacsim::match_::PRODUCTION_FILL_ENGINE`, the rest the ROM, at the authored
reach), `stock_ci` and `stock_authored` (every hull the ROM — Class 0, the
native stock mind — at the CI and the authored reach) and `ceiling_authored`
(two `heavy_mk1` a side at Class III on a load mind calibrated to 4,300–4,499
ops + fees, scattered deepest in each side's rear so a turret hit does not
degrade their command core mid-run, the rest the ROM). Each is stepped with `Arena::step` and a private
think pool of `[tacsim.minds].workers` threads on the arena task's own policy
(the batch submitted after the publish, awaited at the next wake's head and
before a due snapshot's encode), with a seeded quarter of its wakes one substep
late (`TACSIM_MINDS_JITTER_MS` 250 on `TACSIM_MINDS_JITTER_PER_MILLE` 250) so
the inline path is measured, every think's ops, fees and microseconds recorded.
It prints `harness_minds_{pool,thinks,ops,cpu,engaged,window,verdict}` per
variant. **`held=`** on the verdict line is exactly the plan's asserts — wake
p99 the per-wake lens (20 ms since 16c `T-109`, 12 before) over the
**unjittered** wakes since 16c `T-108` (`wake_p99_ms`, `wake_unjittered=`; a
jittered wake is one substep late and steps two, its first lattice point's
thinks settled inline inside it, so until `T-108` the jittered quarter owned
the p99 and even the all-native `stock_authored` missed; the jittered wakes'
p99 is printed beside as `wake_p99_other_ms` and `wake_jittered=`, every
wake's on `harness_minds_engaged`, and never asserted; a run with no
unjittered wake does not hold, the lens not measured; at
`TACSIM_MINDS_JITTER_PER_MILLE=0` the figure is every wake's), window p99 the
cohort's lens
(22 ms CI, 32 ms authored since `T-109`; 12 and 20 before) counting inline think
time over the comparable windows (the ones carrying exactly the lattice's two
substeps: a late wake due mid-window moves a substep into the next window, so a
jittered run also has one- and three-substep windows, printed beside and never
asserted), faults nought on every variant, ops nought on the stock variants (on
every native-sealed variant since the fill decision, the fill included), ops per
window and per substep within the pool, the load mind's ops p1 at least 4,300,
and the CPU lens, computed as the pool's ops per window over the host's measured
rate on Standard Doctrine times five quarters (`[tacsim.minds].cpu_lens_ms` is
printed beside it, never asserted). **`sound=`** is the lane's integrity — a
failed batch, a think outstanding at a step's head, a refused snapshot, a cold
or a quiet field, the stat cross-check — and never a decision input: a
`sound=no` run is re-run, not counted. Under `TACSIM_ASSERT` it panics once at
the end naming every variant that did not hold or was not sound. **The
decision**: the fill variant's `held=` word over three idle-host runs of this
script was the rule — `held=yes` three times keeps `scripted`, any `held=no`
moves `PRODUCTION_FILL_ENGINE` to `native` — and it was **taken on
2026-10-09**: the owner's three ALIEN18 runs at `f19a88fb` all read `held=no
sound=yes` (per-wake p99 17.297, 20.750 and 17.817 ms against 12; run 2's
window p99 20.750 against 20 — ALIEN18's lenses and every wake's p99, before
16c `T-109` and `T-108`), so the AI fill and every seated hull are sealed
`native` — Standard Doctrine on the native stock mind, the Rhai Standard
Doctrine held equal to it by Gate A and the twin. The three verdict lines are
in the constant's decision log (`crates/tacsim/src/match_/seal.rs`) and 17b §2,
with the VPS's runs and both hosts' no-jitter diagnostics beside them as
context, not counted. Since the decision the fill variant measures the
production fill as it is — natively, no Rhai thinks, ops nought, its `sound=`
holding that its Class I slots thought above the ROM — and its `held=` word is
no longer a decision input but a capacity reading for the owner; it is still
asserted under `TACSIM_ASSERT` as every variant's is, so a fill `held=no` on a
run of this script fails the minds lane and blesses nothing. A match checked
out between 17b cut M4.3 and the decision carries `scripted` seals and resumed on them (the
stock source is compiled in) until 17b cut M4.6's format 9, which voids every older snapshot. A `stock_ci` `held=no` was to be
the owner's STOP before 17b cut M4.5 moved the CI lane onto minds; the owner
waived that precondition on 2026-10-08. The three runs were made on the VPS on
2026-10-12 at `47bcb620` and did not hold — one of three whole, the authored
cohort's window p99 27.5 to 33.0 ms against its 32 ms lens (17b §2). After
16c `T-105` and `T-104` (hash v2, re-blessed at `16320d7c`) the minds lane held in
10 of 12 asserting runs the same day; and at `9bbd2b4a` (2026-10-13, after 16c `T-107a`
to `T-107d` and `T-110a`) every lens held three times running, the delta's timing guard
tripping once at +20.1 per cent against its 20 per cent bound with every block equal —
the lenses held, the letter two of three; one run in three on this box runs 20 to 35 per
cent slower across every lane at once, and the owner rules on the box or the bound (17b §2).
Its four
`harness-minds-<variant>.json` reports carry a deterministic `minds` block
(thinks, inline and pooled, landings, faults, ops, fees, the final substep
hash) that the delta compares against the baseline's `minds.<variant>`.

**Blessing.** `TACSIM_BASELINE_BLESS=1 scripts/harness-weekly.sh` rewrites this
platform's `arena.<os>.json` from the fresh reports — the arena report and the
four minds reports, all from this build — with a `blessed` stanza (the commit,
the date, the host), and then compares against what it wrote. Commit the file.
The script asserts, so it blesses only on a host where every lane held under
`TACSIM_ASSERT`. Re-bless when a change moves the deterministic block on
purpose (in the same diff, saying why), or when the box has got faster and says
so.

**The non-asserting Linux path** (procedure β, 17b cut M4.5), beside the
script, for a host whose lenses are report-only — on one build:

1. `export TACSIM_JSON=harness.json`, with `TACSIM_MINDS_VARIANTS` **unset**:
   the bless folds all four minds variants and refuses without any of them;
2. the lanes, **without** `TACSIM_ASSERT`:
   `cargo test --release -p tacsim --test harness -- --ignored --test-threads=1 --nocapture --skip tacsim_harness_delta_against_the_committed_baseline`;
3. the delta with `TACSIM_BASELINE_BLESS=1`, under a `HOSTNAME` no later run
   carries (M4.5's:
   `HOSTNAME=ccr-m4.5-linux-bless TACSIM_BASELINE_BLESS=1 cargo test --release -p tacsim --test harness tacsim_harness_delta_against_the_committed_baseline -- --exact --ignored --nocapture`);
4. the lanes and the delta again without the variable, and read the delta
   equal (`deterministic block equal` and four `minds.<variant> block equal`
   lines).

The host name is the timing gate's switch: the delta compares timing only when
this host — its OS, its CPU count and its name (on Linux `HOSTNAME`, read
before `/etc/hostname`) — is the one the `blessed` stanza names. The cloud
containers all read `/etc/hostname` as `vm`, so a bless under that name would
make the gate live on every later container, whose speed is not a threshold; a
name no run carries keeps it dormant. A re-bless after the deterministic block
moved must rewrite or remove **every** committed `arena.*.json`: they must all
carry the same deterministic block, and an ordinary test
(`every_committed_baseline_agrees_on_the_deterministic_block`) holds that.

Since 17b cut M4.5 the committed baseline is the **Linux** one
(`arena.linux.json`, by the owner's ruling of 2026-10-08), blessed that way
under the host name `ccr-m4.5-linux-bless`, so its timing gate was dormant
everywhere. The stale Windows file was removed in the same commit, so on the
owner's Windows box the delta says `no baseline for windows` and passes.

**The production VPS was the blessing host from 16c `T-109` to doc 43 cut
TS.21** (the owner,
2026-10-09: the lenses follow the host the game runs on). The lenses are the
conclav.io VPS's figures, and `arena.linux.json` is blessed **on the VPS under
its own host name** (`srv1930616`, read from `/etc/hostname`; no `HOSTNAME`
override), so the delta's 20-per-cent timing gate is live there and dormant
on every other host, ALIEN18 and the cloud containers included. Bless there by
the script when every lane holds under `TACSIM_ASSERT`, else by procedure β
above with `HOSTNAME` left unset; run it with dev1's centre idle (the warning
below). A cloud session that has to re-bless after moving the deterministic
block blesses by β under a name no run carries, as M4.5 did, which leaves the
gate dormant until the next bless on the VPS. The CPU count is part of the
host: moving the VPS to the 8-vCPU plan leaves the gate dormant until the
next bless there.

**The fill decision's block was carried onto the VPS bless, with no
re-bless.** The fill decision (17b M4, 2026-10-09) re-blessed the file by β in
a cloud container under `ccr-m4.5-linux-bless` for its `minds.fill_authored`
block alone (the fill native: `engine` `native`, `fees_total`, the three ops
figures and `rhai_thinks` nought, a new `final_substep_hash`), on a branch
beside the VPS bless. When `perf/vps-300` was merged after 17b cut M4.6 the
VPS bless was kept whole — its `blessed` stanza (`srv1930616` at `162c6c92`),
its thresholds and its timing — and exactly those seven
`minds.fill_authored` leaves were carried onto it by hand, nothing else, so the
timing gate stays live on the VPS. The merged tree's lanes then read the
deterministic block and all four minds blocks equal against it in a cloud
container (timing skipped there, the host differing); the script's three runs
on the VPS on 2026-10-12 (at `47bcb620`) read them equal with the gate live, the
timing +17.2 per cent at worst, and a bless there re-stamps the file.

**Re-blessed at hash v2** (16c `T-104`, 2026-10-12, the one declared re-bless
of every state-hash pin): the fold behind `state_hash` moved (`Fold`, a word a
multiply; the notices by `fold_value`), so every `final_substep_hash` leaf and
every byte count a hash's decimal width moves (`ledger_bytes_streamed`,
`ledger_chunks`, the snapshot bytes) moved with it, and `arena.linux.json` was
re-blessed on the VPS by procedure β under `srv1930616` at `16320d7c` —
the thresholds unchanged, the timing the VPS's at that tree, the gate live
there as before. The in-tree pins (the D-UM-28 rows, the duel's and the
field's hashes, the three ledger-line tables) moved in the code commit; the
RNG's fold did not, so no draw and no outcome moved.

**Re-blessed on conclav.dev** (doc 43 cut TS.21, D-43-6, 2026-11-04): the
timing gate had been dormant everywhere since `linux/4/srv1930616` went away,
and the owner moved it to conclav.dev rather than back onto conclav.io, whose
dev1 and dev2 play no run can control. The timing block alone was re-blessed
there, at main `a2ef4075`, by hand as `ghrunner` at the runner's `Nice=10` with
`HOSTNAME` unset (so the host is `/etc/hostname`'s, as in every `gate.yml`
job): the asserting lanes and the delta (the deterministic block and all four
minds blocks equal, every lens held), the delta with `TACSIM_BASELINE_BLESS=1`
over those reports, then the lanes and the delta again with the gate live
(every figure within 4.3 per cent). The bless's timing leaves (the tempos,
`setup_ms`, the window's milliseconds, the snapshot's encode and decode times,
the run-only `assert`/`lens`) were carried onto main's file, and nothing else:
the deterministic block and every earlier record stand byte for byte, and the
`blessed` stanza gained a `harness_timing_update` record naming the host
(`linux/32/hg.conclav.dev`), the five readings and the reason. The lenses did
not move. Over five readings at that tree (two by hand, three gate runs) the
wake p99 ran 6.36 to 7.90 ms and the window p99 12.2 to 15.0 ms: the slowest
gate run is +19.7 per cent on the p99 against the blessed run, inside the
bound, so a timing-only failure is still re-run once before it is believed.
The lance lane was skipped in that bless: under `TACSIM_ASSERT` it fails a
deterministic fact pin on main (its W8 span reads 3 where 2 is pinned; every
nightly's `harness-lance.json` reads 3 back to 2026-10-19), which stopped
`scripts/harness-weekly.sh`, and so `vps-gate.sh --kind harness`, before the
delta. It was re-pinned by record from the commit that moved it, `5993ba20`
(doc 43's cut notes, "The lance span"), and the lane now asserts whatever
`TACSIM_ASSERT` says.

**A timing-only failure is re-run once before it is believed.** Two runs of one
tree on one box have differed by 16 per cent at the p99 (16b cut N.1). A
deterministic difference is never noise: it means the arena did something
different at the default knobs.

The reports land at the repository root: `harness.json` (the ground pulse),
`harness-arena.json`, `harness-arena-authored.json`, `harness-arena-long.json`,
`harness-fan-out.json`, `harness-lance.json` and the four
`harness-minds-<variant>.json`. The delta reads `harness-arena.json` and the
four minds reports, so the
knobs that move it are the arena's: `TACSIM_UNITS`, `TACSIM_ARENA_S`,
`TACSIM_FIGHTING`, `TACSIM_SEED`, `TACSIM_SENSOR_CELLS`, `TACSIM_SHARE_CELLS`
and `TACSIM_WAKE_JITTER_MS` — and the minds lane's: `TACSIM_MINDS_JITTER_MS`
and `TACSIM_MINDS_JITTER_PER_MILLE` (each minds block carries its jitter
leaves), and `TACSIM_MINDS_VARIANTS` (a subset leaves the other variants'
reports missing, or stale from an earlier build, one difference each) — expect
the delta to fail on the deterministic block or a `minds.<variant>` block when
you set any of them, because it is a different run.
`TACSIM_LONG_RUN_S` sizes the long run, `TACSIM_PULSES` the ground-pulse lane
and `TACSIM_LANCE_UNITS` and `TACSIM_LANCE_ARENA_S` the lance lane; none of them
reaches the file the delta reads.

The delta refuses a `harness-arena.json` older than the test binary that reads
it, naming the script: a report left by an earlier build is not this tree's.
Run the two lines in order, as the script does — never the whole target with
`--ignored` and no `--test-threads=1`, where the delta would race the lane that
writes its input.

If the script answers `Permission denied`, the checkout lost its executable
bit: `bash scripts/harness-weekly.sh` runs it the same way.

**Never run it on a host that is serving players.** It competes with the game
server for every core, and a pulse past `stall_ms` voids a live match.

## The VPS gate: self-hosted runners for the sweep and the long runs

Since test-strategy cut T.2 (2026-10-26) the owner's VPS boxes are
**self-hosted GitHub Actions runners** for one workflow,
`.github/workflows/gate.yml`, which runs on `workflow_dispatch` **only**:

| box | runner | labels | cores / memory | shares the box with |
|---|---|---|---|---|
| conclav.io | `conclav-vps` | `vps`, `conclav-io` | 8 / 31 GB | dev1, dev2 and the production Redis |
| conclav.dev | `conclav-dev` | `vps`, `conclav-dev` | 32 / 62 GB | nothing (added 2026-10-27); the harness's blessing host since doc 43 cut TS.21 |

The cut loop's gate (the workspace sweep that used to tie up the owner's Windows
box for an hour a sub-cut) runs there, and so do the two by-hand scripts whose
timing gates are live on conclav.dev and nowhere else (doc 43 D-43-6; conclav.io
until cut TS.21). From the box, under bash:

```sh
scripts/vps-gate.sh                         # the sweep of the pushed branch, on whichever box is idle
scripts/vps-gate.sh --wip                   # the sweep of the WORKING TREE
scripts/vps-gate.sh --runner conclav-dev    # pinned to a box: vps, conclav-dev or conclav-io
scripts/vps-gate.sh --packages "tacsim mush-server"
scripts/vps-gate.sh --extra "-E 'test(sm12c)'"
scripts/vps-gate.sh --kind harness          # scripts/harness-weekly.sh, on conclav.dev
scripts/vps-gate.sh --kind cost-lane        # scripts/cost-lane.sh, on conclav.dev
scripts/vps-gate.sh --env "MINE_RATE=24" --extra "--run-ignored only -E 'test(/^mining_cohort::/)'" --packages mush-bot
                                            # a configuration: NAME=VALUE pairs, any kind
```

`--env` (gate.yml's `env` input, doc 43 cut TS.2) exports its pairs to every
later step of the run, so a dispatch can select a variant no hosted job sets
(doc 43 §5.9). Values cannot hold spaces or newlines, and `gate.yml` enforces a
strict allowlist of test/harness configuration names and prefixes (`TACSIM_*`,
`MUSH_*`, `MINE_RATE`, `FIELD_RAID`, `FIELD_IDLE_S`, `MIND_PULSE_MS`, `GC12_*`,
`MW20_*`, `M6_*`, `RUN_LLM_SMOKE`, `RELIEF_PREVIEW`, `RUST_LOG`,
`RUST_BACKTRACE`). Likewise `extra` is parsed with `shlex.split` against an
explicit allowlist of `cargo nextest run` flags (never `eval`). The script sends
`env` only when it is given, so it still dispatches a branch whose `gate.yml`
predates it.

`--wip` pushes a commit of the working tree, uncommitted work and untracked
files included, to `gate/<branch>` (never to the branch itself; the index and
the tree are not touched) and dispatches on that ref, which is what a gate
runner does between the fixer and the judge. Without it the script pushes the
current branch. Either way it waits for the run, downloads the reports to
`target/gate/<run id>/` (`gate-junit-<n>.xml`, one per nextest invocation: one `<testcase>` a test with its
time, a `<failure>` per failed test, a `<flakyFailure>` per pass on retry;
`harness*.json` or `cost-lane.json` for the other kinds), prints each failed
test's binary and name, and exits with the run's status. A dispatch needs
write access to the repository, which is the owner.

**Which box.** `gate.yml`'s `runner` input is a label: `vps` (the default) is
the one both boxes carry, so GitHub hands the job to whichever is idle;
`conclav-dev` and `conclav-io` pin it. The `concurrency` group is per label
(`vps-gate-<runner>`), so the boxes work in parallel and each label's
dispatches serialise among themselves; a runner takes one job at a time
regardless, so two jobs never share a target directory. GitHub keeps one
running and one pending run per group: a third dispatch while one runs and one
waits replaces the waiting one. `harness` and `cost-lane` go to `conclav-dev`
unless the dispatch says otherwise (`vps-gate.sh` defaults them there, since
doc 43 cut TS.21): the timing gate is live on the host that blessed the
baseline, conclav.dev (`linux/32/hg.conclav.dev`), and dormant elsewhere,
conclav.io and the hosted runners included, and the cost lane's absolute lens
is read there too. The owner's ruling (D-43-6, 2026-11-03): conclav.dev has no
other load and is close enough to conclav.io for timing, while a run on
conclav.io would time dev1 and dev2's play, which no run can control. Each job sizes itself by the runner's name (the "Sized for the box"
step): conclav.io compiles with six jobs and tests with nextest's `num-cpus`
(eight), conclav.dev with 24 jobs and 32 test threads (`NEXTEST_TEST_THREADS`;
its first sweep ran 16 at a load average of five, the tests waiting on clocks
more than computing, and the load-sensitive group is held to two by its own
group whatever the pool); a box the workflow does not know compiles on three
quarters of its cores.

**What the sweep runs.** `cargo nextest run -P ci --workspace --exclude
mush-bot` with `REDIS_URL` at the gate's private Redis, so every
`REDIS_URL`-reading test takes its Redis branch (`.config/nextest.toml`'s
`redis` group runs them one at a time), then `cargo test --doc`, with the bot
on its own feature set running **in the background under both** (`-P ci-bot`,
a twin of the `ci` profile so its JUnit lands apart; four test threads; its
log is printed whole once the engine's sweep is done); or only the packages
the dispatch names, the same way. The bot runs under the engine's sweep
because its mining canary (`the_mining_root_runs_under_the_bots_serde`) is
nine minutes of game clock on one thread, and after the engine's crates it
was the sweep's tail: on conclav.dev's cold sweep of 2026-10-27 the bot's
invocation was 15 of the 40 minutes, the canary alone at the end. cargo's
build lock serialises the two builds, so nothing compiles twice or at once.
The target directory is kept across runs beside the checkout
(`_work/rustmush/target` under the runner's work tree), so a sweep compiles
what changed and nothing else; the owner may `rm -rf` it on the box to start
cold. The sweeps measured so far (every one 11,072 tests, 0 failed, 0 flaky):

| box, run | sweep | engine build / tests | bot | doc-tests | target dir after |
|---|---|---|---|---|---|
| conclav.io cold, 2026-10-26 (6 jobs, 8 threads; the bot after the engine) | 103 min | | | | 128 GB (`debug/deps` 106, `incremental` 21) of a 387 GB disk |
| conclav.dev cold, 2026-10-27 (24 jobs, 16 threads; the bot after the engine) | 40 min 21 s | 3 min 14 s / 21 min 21 s (10,345 tests, 10,010 s of test time, 340 binaries) | after: build 2 min 30 s, tests 12 min 48 s (727 tests, 1,213 s; the canary 528 s) | 23 s | 100 GB (`debug/deps` 81, `incremental` 20) of a 436 GB disk, 332 GB free |
| conclav.dev warm, 2026-10-27 (24 jobs, 16 threads; the bot in the background) | 22 min 34 s | 38 s / 21 min 34 s | under the engine's: 13 min 19 s, done 8 minutes before the engine's tests | 20 s | |
| conclav.dev warm, 2026-10-27 (24 jobs, **32 threads**; the bot in the background) | 18 min 54 s | 35 s / 17 min 57 s | under the engine's: 13 min 51 s | 20 s | 102 GB; disk 106 GB used, 331 GB free |

On conclav.dev the sweep is test-bound, not build-bound: a cold build of the
engine's 340 test binaries took three minutes, and 10,010 s of test time took
21 minutes on 16 threads and 18 on 32, at a fifteen-minute load average under
ten on a 32-core box, because the `redis` group runs one test at a time and
the five exclusive binaries (`threads-required = "num-test-threads"`) take the
whole pool while they run: about seven minutes of the phase is one process on
the box (`tacsim::cost_lane` 214 s over 12 tests, the gateway's process-kill
suite 181 s over 3). The next cut there is in `.config/nextest.toml`'s groups
and overrides, not in the box.

**The rules the runner lives under** (the repository is public):

- `gate.yml` triggers on `workflow_dispatch` alone: never on push, never on
  pull_request, never on a schedule. A fork's pull request must never reach
  the owner's boxes. Do not add a trigger.
- The runner is its own user, `ghrunner`, without sudo, with its own rustup
  (the toolchain `rust-toolchain.toml` pins, installed at provisioning and
  again by every job's `rustup toolchain install`) and cargo-nextest at the
  version `.config/nextest.toml` names, on every job's PATH through the
  runner's `.path` file.
- Its service, `actions.runner.conclavio-rustmush.<runner name>.service`,
  runs under `deploy/vps-runner/runner-override.conf`: `Nice=10`, best-effort
  I/O at the lowest priority and a memory ceiling (22 GB on conclav.io, so
  dev1, dev2 and the production Redis win the cores and the disk under
  contention; 56 GB on conclav.dev, which has nothing to yield to). One job
  at a time per box (`gate.yml`'s `concurrency` group queues, never cancels).
- The jobs' Redis is `redis-gate.service` on `127.0.0.1:6799`
  (`deploy/vps-runner/redis-gate.conf`: the four modules, `appendonly yes`
  with `appendfsync always`, as CI's disposable Redis runs), wiped with
  `FLUSHALL` before every sweep. It intentionally stays on loopback TCP because
  the parallel test suites select logical DBs 0..15 by URL path (which `fred`'s
  `redis+unix://` parser does not carry), whereas `dev1` and `dev2` run on
  permission-isolated Unix sockets (`/run/redis-dev{1,2}mush/redis.sock`,
  `port 0`, `redis:mush 0660`) so `ghrunner` cannot touch them.
- **Production host separation:** `conclav.io` co-locates `ghrunner` with the
  `dev1`/`dev2` development boxes for convenience, while `conclav.dev` is a
  dedicated CI host. **Production game instances MUST NOT share a host with
  self-hosted CI runners (`ghrunner` or `redis-gate`)** — run CI runners on a
  separate host so build scripts, proc-macros, and CI workloads never share a
  kernel, filesystem, or loopback interface with production game data.
- Every job has its own temporary directory (`TMPDIR` is the runner's
  per-job temp, wiped between jobs): `/tmp` on conclav.io holds root-owned
  leftovers of by-hand harness runs (`tacsim-lance-smoke`,
  `tacsim-minds-smoke`), which the runner's user cannot write, and two
  harness tests write their report there; on conclav.dev `/tmp` is a 32 GB
  tmpfs. A by-hand run as `ghrunner` sets `TMPDIR=/home/ghrunner/tmp`.
- `harness` and `cost-lane` are the owner's to dispatch: they compete with
  everything on the box for its cores, and their rules (the harness section
  above, and never beside each other) stand; the `concurrency` group keeps
  them apart from each other and from a sweep.

**Provisioning** is `deploy/vps-runner/provision.sh`, run as root on the box
with a one-hour registration token. Its defaults are conclav.io's; the
environment knobs its header lists are what made conclav.dev from a bare
Ubuntu 26.04 image:

```sh
gh api -X POST repos/conclavio/rustmush/actions/runners/registration-token --jq .token
RUNNER_TOKEN=<that token> bash deploy/vps-runner/provision.sh             # conclav.io
RUNNER_TOKEN=<that token> RUNNER_NAME=conclav-dev RUNNER_LABELS=vps,conclav-dev \
  RUNNER_MEMORY_HIGH=56G WITH_MOLD=1 bash deploy/vps-runner/provision.sh  # conclav.dev
```

It is idempotent: the build packages from apt (and Redis Open Source with its
modules from packages.redis.io when the box has none, with its GPG key
SHA-256-verified), the user, the runner (downloaded and SHA-256-verified by
root before extracting; `installdependencies.sh` runs only from the root-owned
staging tree on fresh install, and the systemd unit is written directly by root
rather than executing `ghrunner`-writable `svc.sh`), pinned SHA-256-verified
`rustup-init`, the pinned toolchain, SHA-256-verified `cargo-nextest`, the
Redis config and unit, the registration (once), the service with its override,
and with `WITH_MOLD=1` `mold` 3.0.0 pinned by commit SHA and built/installed
into `~ghrunner/.local` entirely as `ghrunner` (never executing `install-mold.sh`
as root; for linker experiments only, nothing links with it unless a dispatch
says so). Rerun it after editing the files beside it. `gh api repos/conclavio/rustmush/actions/runners` shows both
runners, their labels and whether they are online; `systemctl status
actions.runner.conclavio-rustmush.<runner name>` on a box says the same. A
second label on an existing registration is an API call, not a
re-registration (`gh api -X POST repos/conclavio/rustmush/actions/runners/<id>/labels
-f 'labels[]=conclav-io'` is how conclav.io got its own). The script's header
says how to retire a runner.

## The cut loop: what runs where (doc 43 §2.2, §2.3)

**Locally**, on the owner's Windows box, a cut runs only what it touched, then
the checks that are cheap and the CI cannot do for it, and sends the broad
sweep to the VPS gate once:

```sh
cargo nextest run -j 8 -p <crate> --test <group> -E 'test(/^<module>::/)'   # what changed
rustfmt --edition 2021 <changed files>       # never `cargo fmt --all` (the path length breaks it)
cargo clippy -j 8 -p <crate> --all-targets -- -D warnings
RUSTDOCFLAGS="-D warnings" cargo doc -j 8 -p <crate> --no-deps
cargo nextest run -j 8 -p mush-contract-tests --test ci_policy --test engine_contracts -E 'test(/^(feature_matrix_inventory|panic_budget|restriction_lints|state_slot_owners|wait_budget|flaky_known)::/)'
scripts/vps-gate.sh                          # the broad sweep, once
```

The box caps at `-j 8` and one workspace build at a time, links test binaries
with line tables only (full debuginfo hit the PDB ceiling), and cannot run the
`cfg(unix)` stories at all: `cargo nextest run --workspace` on Windows is not a
sweep of the tree. Linux-only stories, and any change that renames a log line
or signal path they await, run on conclav.dev as `ghrunner` in a throwaway clone
before the push; clock-bound stories run there as parallel variants
(`variant-build.sh`/`variant-run.sh`), never one long run per hypothesis.

**A cut that touches a hash-pinned file dispatches the harness kind before it
is marked ready** (doc 43 rule #13): `scripts/vps-gate.sh --kind harness` on the
cut's branch, and the run's delta against the committed baseline goes in the
cut note. The files are doc 40 §4a's inventory (the pins recorded in
docs/design/40-cut-notes.md, "§4a's inventory, at the base commit"). The PR's
CI does not run the harness, so without the dispatch a mover is found only by
the nightly's bisect after it merges.

**Every gated test declares its tier** (doc 43 cut TS.2). A test that passes
without running when nobody gives it what it needs — `#[ignore]`d, reading
`REDIS_URL`, or opting in by a `RUN_*` flag — has a row in
`crates/mush-contract-tests/test-tiers.toml`: `pr` (a ci.yml job with no `if:`),
`nightly` (a job any dispatch reaches: the box's timer dispatches ci.yml with
`slot=nightly` Monday to Saturday), `weekly` (a job whose `if:` adds
`inputs.slot != 'nightly'`: Sunday's dispatch, `slot=weekly`),
`dispatch` (a job only a dispatch by hand reaches, or the VPS gate's `harness`/`cost-lane` kinds),
or `by-hand` (no job; the row's `by_hand` is the revision of the last recorded
run), with the configuration that run sets. `ci_gated_test_inventory` holds the
rows to the workflows: the job must be on the row's tier, run the test by a
command (a ci.yml comment is a recipe, not a run; an ignored test needs
`--ignored` or `--run-ignored`) and set the row's configuration. **A cut that
adds a gated story adds its row in the same pull request**; a programme story
on the `dispatch` or `by-hand` tier is put in a weekly job or carries its
by-hand revision in the row and in its cut note (doc 43 §10.3). After a by-hand
run, the commit that records its figures moves `by_hand` to the revision it ran
at.

**A switch in a story is a configuration** (doc 43 cut TS.18). A test that
reads an environment variable has a variant for every value nobody runs. Every
variable tacsim's and the bot's tests read is either named in a row's `config`
(a variant row may name a test that is not gated, with its non-default
configuration, its tier and its last run: `FIELD_RAID=director`, `MINE_RATE=24`)
or declared a `[[knob]]` in the same file with its kind: `opt-in` (the test
returns early unless it is set, so it is gated and has rows), `size` (the
default is what the rows cover), `measurement`, `report`, `bless`, `secret` or
`plumbing`. `every_variable_a_story_reads_is_a_named_configuration_or_a_declared_knob`
refuses a new variable with neither. To run a variant on the box, dispatch it
with `scripts/vps-gate.sh --env "NAME=VALUE"` and move the row's `by_hand` to
the revision it ran at.

**The nightly's failure channel** (doc 43 D-43-3) is GitHub's own email for a
failed run. The nightly is a dispatch from conclav.dev (The clock is on
conclav.dev, below), and GitHub sends a dispatched run's notifications to the
account that dispatched it: the owner's, whose token the box calls with. So
the owner checks one thing: that *Settings → Notifications → Actions* has
"Send notifications for failed workflows only" with email on. A run that went
red then mails the owner that morning; nothing in the workflow sends it.
The run itself names its cause: on every dispatch, ci.yml's
`nightly-report` job waits for every other job and writes one line per job
into the run's summary, failed ones first, each failure also an error
annotation (`ci_gated_test_inventory` refuses a job its `needs` leaves out).
An artifact upload that fails (the service's ECONNRESET of nightly #1553) no
longer fails a test cell: the JUnit and the M6 evidence uploads continue on
error and the next step warns that the cell's JUnit is missing.

## The clock is on conclav.dev: the nightly, the weekly, CodeQL and the soak

**No workflow has a `schedule` trigger.** GitHub started this repository's
scheduled runs seven to ten and a half hours late in November 2026 (`gh run
list --event schedule`: the 04:17 UTC nightly between 11:28 and 14:38 UTC every
day for two weeks, Monday's 06:17 UTC CodeQL run at 15:45 to 16:17 UTC, and the
soak's first cron not at all on its night). Four systemd timers on conclav.dev
keep the clock instead, in the owner's time zone, and each dispatches its
workflow at `main` through GitHub's API. A run starts within seconds of its
timer.

**What runs on a clock, all of it** (checked 2026-11-23):

| Job | Workflow and inputs | Runs on | Was |
| --- | --- | --- | --- |
| soak | `soak.yml`, its defaults | conclav.dev, the `conclav-dev` runner, cores 0 to 23 | cron `17 7 * * *` |
| ci-nightly | `ci.yml`, `slot=nightly` | GitHub's hosted runners | cron `17 4 * * 1-6` |
| ci-weekly | `ci.yml`, `slot=weekly` | GitHub's hosted runners | cron `17 4 * * 0` |
| codeql | `codeql.yml`, `rust=true` | GitHub's hosted runners | cron `17 6 * * 1` |

Nothing else in the repository runs on a clock as a job. `gate.yml` is
dispatch-only. conclav.dev itself has only the operating system's timers
(apt, fstrim, tmpfiles) and no crontab. `deploy/sshdoorway/sshdoorway-logrotate.timer`
is conclav.io's log rotation every 15 minutes, a chore of that box and not a
job; it is as it was. GitHub's two leftover "dynamic" CodeQL workflows (the
default setup's, which stays off) last ran on 2026-10-27 and have no schedule.

**The slots of `ci.yml`.** A dispatch carries `slot`: `by-hand` (the default:
every nightly and weekly job, the fast pulse unless `-f mind_pulse_ms=` says
otherwise, as a dispatch always was), `nightly` (what the Monday-to-Saturday
cron ran: the nightly jobs, the M7 stories at the 250 ms pulse) or `weekly`
(what Sunday's cron ran: the nightly jobs at that pulse and the six weekly
jobs). A push and a pull request are untouched. `gh workflow run CI --ref
<branch>` is still the by-hand run; `-f slot=nightly` runs exactly the
nightly's set on a branch.

**When, and how long is kept for each.** Times are `America/Los_Angeles` and
follow daylight saving. "Usual" and "longest" are the scheduled runs of the 30
days to 2026-11-23, from start to the last job's end. The time kept for a job
is one and a half times its longest run; the next job starts after it.

| Job | Fires (Pacific) | Runs measured | Usual | Longest | Kept: 1.5 x longest | Kept until | Next job |
| --- | --- | --- | --- | --- | --- | --- | --- |
| soak | every day 23:17 | none yet | about 3 h 45 min by design | 5 h 30 min, its timeout | 330 min (the timeout: it cannot run longer) | 04:47 | nightly or weekly, 05:00 |
| ci-nightly | Monday to Saturday 05:00 | 24 | 3 h 50 min | 5 h 38 min (338 min) | 507 min (8 h 27 min) | 13:27 | Monday: codeql, 13:30. Other days: soak, 23:17 |
| ci-weekly | Sunday 05:00 | 4 | 3 h 50 min | 3 h 50 min (230 min) | 507 min, the nightly's: the weekly is the nightly and more | 13:27 | soak, 23:17 |
| codeql | Monday 13:30 | 3 | 1 h 22 min | 1 h 43 min (103 min) | 155 min (2 h 35 min) | 16:05 | soak, 23:17 |

`scripts/tests/workflow-dispatch.sh` lays the week out from the timer files
(each carries its kept minutes) and fails if any two kept times overlap, so a
changed hour is checked.

**Which gaps protect something.**

- *soak, then the nightly:* nothing is shared. The soak is on conclav.dev and
  the nightly on GitHub's runners. The gap is tidiness.
- *the nightly, then CodeQL (Mondays):* both use GitHub's hosted runners, so
  they share the account's limit on concurrent hosted jobs. An overlap would
  queue jobs, not break them. This is the one gap between two clock-run jobs
  that protects a shared resource, and a mild one.
- *CodeQL, then the soak:* nothing is shared. Tidiness.
- *the soak and anything by hand on conclav.dev:* the box is the soak's one
  shared resource, and no other clock-run job uses it. A `gate.yml` dispatch
  pinned to `conclav-dev` waits for the runner.

**It does not fit the owner's night, and what was done about it.** The night
is about 23:00 to 07:00, eight hours. The kept times in a row are 5 h 30 min
and 8 h 27 min, 13 h 57 min, and 16 h 32 min on a Monday. The headroom was
not shrunk. What is built keeps the one job that holds the owner's box, the
soak, inside the night (over by 04:47 at the latest), and lets the hosted jobs
follow it into the day: the nightly usually ends about 08:50 and CodeQL about
14:50 on Mondays. Under GitHub's late schedule the nightly had been starting
between 3:28 and 6:38 am Pacific anyway. The alternative, if everything should
be over by 07:00: the hosted jobs share nothing with the box, so they can run
beside the soak (CodeQL on Sunday at 19:45, the nightly at 22:30, kept to
06:57) with the headroom intact only between the two hosted jobs. That is
three `OnCalendar` lines.

On the one night a year the clocks go forward, 23:17 to 05:00 is 4 h 43 min
and not 5 h 43 min: a soak that ran to its timeout would overlap the start of
the nightly by up to 47 minutes. They share nothing.

**The trade: if conclav.dev is down, nothing clock-run runs.** No soak, no
nightly, no weekly, no CodeQL, and no catch-up afterwards (`Persistent=false`).
The same holds from the day the token expires or is revoked. GitHub mails only
for a run that failed, so a night with no run at all is silent: a dead box and
a green night look the same in the inbox. How to notice:

```text
gh run list --workflow ci.yml --event workflow_dispatch --limit 3     # a run created today at 05:00 Pacific
gh run list --workflow soak.yml --limit 3                             # a run created last night at 23:17 Pacific
ssh root@conclav.dev "systemctl list-timers 'rustmush-dispatch-*'"    # LAST: when each fired
ssh root@conclav.dev "systemctl --failed 'rustmush-dispatch@*'"       # a call GitHub refused
```

Nothing watches this by itself. What would: one small hosted workflow on
GitHub's own schedule, where lateness does not matter, that fails when the
newest nightly is more than a day and a half old. It is not built.

**The files.** `deploy/vps-runner/`, installed by
`bash deploy/vps-runner/dispatch-timers-install.sh` as root on the box (its
header lists every path it changes and how to retire it):

| On the box | What it is |
| --- | --- |
| `/etc/systemd/system/rustmush-dispatch-{soak,ci-nightly,ci-weekly,codeql}.timer` | the four clocks; `Persistent=false`, so a firing the box was off for is missed and not caught up at boot |
| `/etc/systemd/system/rustmush-dispatch@.service` | one call for the job its instance names, as a user of its own with no privileges |
| `/usr/local/lib/rustmush/workflow-dispatch.sh` | the call: a `workflow_dispatch` at `main` through GitHub's API with curl, and the table of jobs |
| `/etc/rustmush/dispatch.env` | **the owner's token; not in the repository, and no script creates it** |

**The token is the owner's to create and place.** Nobody else creates, reads
or copies it. One token serves all four jobs. While the file is not there each
timer fires at its hour, its service fails with one line that names the
missing file, and nothing else happens.

1. On GitHub: Settings, Developer settings, Personal access tokens,
   Fine-grained tokens, Generate new token.
   - **Resource owner:** `conclavio`.
   - **Repository access:** Only select repositories, `conclavio/rustmush`.
   - **Repository permissions:** Actions, **Read and write**. Nothing else;
     GitHub adds Metadata, read-only, by itself.
   - **Expiration:** the owner's choice. Every clock-run job stops on the day
     it expires, and the only signs are the commands above.
2. On conclav.dev as root, with the token on the clipboard and not on a
   command line:

   ```text
   install -d -m 0755 -o root -g root /etc/rustmush
   install -m 0600 -o root -g root /dev/null /etc/rustmush/dispatch.env
   nano /etc/rustmush/dispatch.env
   ```

   The file is `/etc/rustmush/dispatch.env`, owner `root:root`, mode `0600`,
   and holds one line with no quotes and no spaces:
   `DISPATCH_TOKEN=github_pat_...`. The script refuses a file that anyone but
   its owner can read.
3. Check it:

   ```text
   systemctl list-timers 'rustmush-dispatch-*'              # NEXT and LAST for each of the four
   systemctl status rustmush-dispatch@soak.service          # that job's last call: "dispatched soak (...)", or the reason it failed
   journalctl -u 'rustmush-dispatch@*' -n 20                # the last calls of all four
   /usr/local/lib/rustmush/workflow-dispatch.sh soak 20 2   # as root: prove the token now with a short soak (20 minutes, two cells)
   ```

   `systemctl start rustmush-dispatch@ci-nightly.service` starts that job at
   once, as its timer would. A refusal says what is wrong: HTTP 401 is an
   expired or revoked token, 403 a token without Actions write (or one the
   organization has not approved), 404 a token that was not made for this
   repository.

**Mail.** GitHub mails the account that started a run when it fails. Every
clock-run job is now started with the owner's token, so a red nightly, weekly,
CodeQL run or soak mails the owner, as long as *Settings → Notifications →
Actions* mails him for failed workflows. A dispatch that fails creates no run
and mails nobody: it is a failed unit in the box's journal.

## The soak and the known flaky tests (doc 51 FL.2)

**The soak** is `.github/workflows/soak.yml`, on the `conclav-dev` runner. Its
only trigger is a dispatch: a timer on conclav.dev sends one every night at
23:17 Pacific (The clock is on conclav.dev, above), and one by hand is
`gh workflow run soak.yml -f minutes=60 -f cells=2`. It has no `pull_request`
and no `push` trigger, for the gate's reason, and no `schedule`, because
GitHub starts this repository's scheduled runs hours late. `scripts/soak.sh`
is the whole run and its header is the reference:

- **What runs.** The suites that run a real server or process: mushd's
  `sim_lenses`, `world_journeys` and `durable_process`; mush-gateway's
  `split_halves`; mush-server's `split_boundary` and `commerce_composition`;
  mush-bot's `arena_e2e`, `arena_contract` and `mining_cohort`. Each package is
  built alone, as its CI cell builds it. `REDIS_URL` is unset.
- **How.** Six cells, each pinned to four cores, each running the four
  packages in turn under nextest's `soak` profile (four threads, no retry)
  until the window closes. A cell has its own copy of the tree and its own
  `TMPDIR`.
- **How the box is protected.** At most 24 tests at once, cores 24 to 31
  free; a wait for a quiet box before the start, and a yield (a warning, no
  pass) if the box is still busy after 30 minutes; a watchdog that stops
  every cell and fails the run when free memory falls under 6 GB; a sweep on
  exit that leaves no server behind. The runner takes one job at a time, so
  the soak and a gate dispatch pinned to `conclav-dev` wait for each other;
  a dispatch on the default `vps` label goes to conclav.io meanwhile.
- **What comes out.** The `soak-junit` artifact (one JUnit report an
  invocation, the pass logs, `box.tsv`, `soak.json`) and the report in the
  run's summary. The job commits nothing. It is red on a test that failed in
  some passes and passed in others and is not on the known list, on a listed
  row past its expiry, on a test that failed every pass, and on a soak that
  could not run. A red soak mails the account that started the run: the
  owner's, since the box dispatches with his token, as long as his GitHub
  notification settings mail him for failed Actions runs (Settings,
  Notifications, Actions). A soak that was never started mails nobody
  (The clock is on conclav.dev, above).

By hand on the box, as `ghrunner`, in a clone with its own target directory:
`SOAK_CELLS=1 SOAK_PASSES=1 SOAK_DIR=/home/ghrunner/tmp/soak scripts/soak.sh`
runs one cell once round the four packages and is how a pass is timed.

From 23:17 to about 3 am Pacific (07:17 to about 11:00 UTC in winter, an hour
earlier by UTC in summer) the soak holds cores 0 to 23 of conclav.dev. A
by-hand run in those hours shares the box with it: keep it to the eight cores
left, or run it later. A by-hand run that is already going when the soak
starts is safe: the soak waits for a quiet box and then yields.

**The report** is `scripts/flake_report.py` (its `--help` is the reference).
It reads the soak's reports (`--junit <dir>`) and CI's `nextest-junit-*`
artifacts (`--ci-days 14`, `--ci-runs 60`), applies `docs/flaky-tests.md`'s
rule for a flake, and prints one row a test with its class and row from the
known list. Three uses:

```text
python3 scripts/flake_report.py --run <run id>          # a red pull request: has this test failed anywhere else?
python3 scripts/flake_report.py --ci-days 14 --write    # refresh docs/flaky-observed.md
python3 scripts/flake_report.py --junit soak-reports --check   # what the soak job runs
```

ci.yml's `nightly-report` job runs it over the last day's runs with `--check`.
Downloads are cached under `target/flake-report/`.

**The known list** is `crates/mush-contract-tests/flaky-known.toml` (doc 51
§4.3, ruling Q-51-5). There is no blanket retry: nextest retries a test once
only while it has a row there, and a row lives fourteen days. The retry
override in `.config/nextest.toml` is generated from the list, and the gate
`flaky_known` (in `mush-contract-tests`' `ci_policy`) fails on an expired
row, on a row naming a test that is gone, and on a `retries` key the list
did not generate. To add, close or renew a row:

```text
$EDITOR crates/mush-contract-tests/flaky-known.toml
FLAKY_KNOWN_BLESS=1 cargo test -p mush-contract-tests --test ci_policy flaky_known::
python3 scripts/flake_report.py --ci-days 14 --write
```

**When the gate goes red on an expired row**, it is red on every pull request
until the row is dealt with: fix the test and delete the row, or move
`expires` at most fourteen days ahead in a diff the owner sees. A row is
renewed on evidence only, a soak failure or a cause written down; a carried
row (`class = "unclassed"`) with no failure on record is deleted. The
`load-sensitive` group in `.config/nextest.toml` is still there and is only
a load limit (two at a time); it carries no retry.

Since doc 51 unit FL.10 (2026-11-26) the list is empty, so nothing is
retried. A new row is a test that failed and then passed at one head, with
its doc 51 class and its row of `docs/flaky-tests.md`; doc 43 §2.3 rules 16
to 21 say where its fix goes.

## Test targets since T.3: the group binaries

Since test-strategy cut T.3 (2026-10-26) a crate's integration tests are a few
**group binaries** rather than one cargo target per file: `tests/<group>.rs` is
a crate root whose body is one `mod <name>;` line per former `tests/<name>.rs`,
which now lives at `tests/<group>/<name>.rs`, unchanged but for its paths. The
reason is disk and link time, not test time: every integration binary links the
whole engine (300–730 MB each), and the 373 targets were 110 GB of the VPS
runner's target dir against 11 GB of compiled dependencies, and some thirty
CPU-minutes of relinking after a change to a core crate. The crates merged so
far: tacsim, and since T.3b the three servers.

- **tacsim** (T.3a). Since doc 43 cut TS.12's adoption (D-43-5, 2026-11-04) its
  tests are four **domain binaries**: `domain_arena`, `domain_economy`,
  `domain_field` and `domain_world`, with their modules under `tests/<domain>/`.
  They were ten hand-balanced `shard_N` binaries from 2026-11-03 to 04, and fewer
  before.
  - **How CI runs them.** Every `tacsim-integration-N` cell builds all four
    domain binaries and runs `cargo nextest run --partition hash:N/10` over them
    (`scripts/ci-tacsim-shard.sh`, `.github/tacsim-integration-shards.txt`).
    The balance is the hash's, so **nothing is ever resharded**: a cut never
    moves a module to even the cells out.
  - **The standalone targets.** `harness` and `cost_lane` stay targets of their
    own: harness has a crate-root-only `#![recursion_limit]`, and cost_lane an
    exclusive timing lock and a script-parity test. Each runs whole, first, in
    cell 1 and cell 2.
- **The three servers:
mushd (44 files: `durable_process`, `sim_lenses`, `world_journeys`),
mush-server (31: `commerce_composition`, `split_boundary`, `world_task`) and
mush-gateway (13: `split_halves`, the one group with an allowed exception to
the suffix rule below — `restart_survival` is a suffix of
`web_restart_survival`, so under `cargo test` the filter `restart_survival::`
selects both modules and nextest's anchored `test(/^restart_survival::/)` is
the line to use), and since doc 43 cut TS.11 (T.3c) mush-contract-tests (33:
`ci_policy`, the tree's and the workflows' own gates, three of the four guards
among them, and `engine_contracts`, the compiled registry's contracts and
`state_slot_owners`; `production_registry` is the one module three of
`engine_contracts`' share). The tests that re-exec their own binary for a child half
(mushd's `world_panic_exit`, mush-gateway's `authoritative_process_kill` and
`server_panic_relaunch`) name it by the full `<module>::<fn>` id. A test's
name is `<module>::<fn>`, and every run line translates as `--test <name>` →
`--test <group> <name>::`:

```sh
cargo nextest run -p tacsim --test domain_arena -E 'test(/^cockpit::/)'   # one module
cargo test -p tacsim --test domain_arena cockpit::                          # the same, cargo's substring filter
cargo test -p tacsim --test domain_field driving::sm4b_the_site_map_fixtures_are_blessed -- --exact
```

Two things to know. `cargo test`'s positional filter is a substring match on
the full name, so `lane::` would also select `cost_lane::…` if both were modules
of one group: the merge refused a group where a module's name is a suffix of
another's, and a new module keeps that rule. For tacsim's domain binaries,
`crates/mush-contract-tests/tests/ci_policy/ci_tacsim_shards.rs` refuses three
things: such a pair of names; a file under `tests/<domain>/` that its root does not
declare, which would otherwise compile nowhere; and any directory under `tests/`
that is not a domain's. And under plain multi-threaded
`cargo test` a group's modules share one process and its statics (locks, global
tracing subscribers); sweeps run under nextest, one process per test, as CI and
the VPS gate do, and `cargo test` is for one test (`--exact`) or one module
with `--test-threads=1`. A new test file is a `mod` line in the group that fits.
For tacsim that is **its domain root** (doc 43 rule 2.3 #3): the file goes at
`crates/tacsim/tests/<domain>/<name>.rs`, plus a `#[path = "<domain>/<name>.rs"]
mod <name>;` line in `tests/<domain>.rs`. A branch cut before 2026-11-04 that added
a module under a `shard_N/` directory moves it there when it merges main; the
guard names the stray directory until it does. A cut's summed-minutes delta (rule
2.3 #14) is its domain binary's, summed over the ten cells' JUnit reports
(`tacsim::domain_<x>`), not one cell's figure. The gated-test inventory
(`crates/mush-contract-tests/tests/ci_policy/ci_gated_test_inventory.rs`) reads a group's
modules and ci.yml's `--test <group> <module>::` lines the way it read whole
targets. Run lines in design notes written before T.3 name the old targets;
translate them as above.

## Discord bot (D1–D5): `[discord]`

The Discord transport (`mush-net-discord`, plan `docs/interface/04-discord-implementation-plan.md`)
runs **inside the gateway process** (`mushd` all-in-one, or `mush-gateway` in the split deploy)
beside the SSH and web listeners. It is off unless `[discord].enabled = true`, and every failure
to start — an invalid table, a missing id, an unset token, a fatal Gateway close — is loud in the
log and **non-fatal**: SSH and web players keep playing while you fix it (the web listener's
rule).

A **follow** (D2, `/follow` in the bot's DM, or auto-follow when a terminal goes linkdead) is a
real connection of the character's session — `ClientKind::Discord`, structured, connection ids
from `1 << 48` so they never collide with SSH (from 1) or web (from `1 << 32`) — attached through
the same `GameBridge` core as a web tab. WHO shows it with address `0.0.0.0`. Everything the
game gates per connection (perception, `@ignore`, the turn gate, flood limits, `@boot`) applies
unchanged; the DM is a lossy render of what that connection receives, one REST call per batch
(`dm_coalesce_ms`), and the bridge never calls `IpGuard::connection_opened` for it — the per-user
limits are the bot's own. The idle sweep (`follow_idle_detach_s`, `0` = never; every 60 s)
detaches follows with no DM input that are not in a scene, and follows whose DMs Discord has
closed.

**Buttons (D3).** A `Request` the game poses to a followed character arrives in the DM as its own
message with its answers as buttons (Confirm → Yes/No; a Choice → buttons in rows of five, or one or
two drop-downs past twenty options; free text → an "Answer…" button that opens a form), plus
Decline. A click is exactly `respond` — the engine's rules (right subject, an offered option, first
answer wins) decide, and the bridge rewrites the message with the answer; at the request's deadline
an unanswered message is edited to "Expired". A `Notice` with an action carries a reply button that
opens a form prefilled with the action's line; submitting runs it as the character. Component
routing keys (`custom_id`) are namespaced: `d:req:`, `d:reqm:`, `d:act:`, `d:actm:` and `d:call:`
belong to the gateway bridge and never cross the boundary; **anything else** is forwarded to the
server as `ServiceReq::DiscordInteraction { user_id, account, actor, custom_id, values }` and
dispatched by longest prefix to the handler a module registered with
`Registrar::discord_interaction("oncall:", …)` — the seam the on-call service's Acknowledge button
uses (03 §7a.4). A prefix nobody claimed is answered "not known to the game"; a handler's reply is
shown to the clicker alone, bounded to 1 900 characters. Interactions need no extra intent or portal
setting; they arrive on the same Gateway session as slash commands.

**In-game controls (D3).** `@discord/follow`, `@discord/unfollow` and a live `@discord/set
quiet=on|off` cross the boundary the other way as `ToGateway::DiscordControl { char, op }`
(fire-and-forget, additive): the world task's staff-op path calls `GatewaySink::discord_control`,
the gateway's delivery transport hands it to the process's `GatewayControls` registry, and the
Discord bridge — which registered itself there at start-up — answers the character with a
`discord`-tagged system line on every connection. Without a running bridge the control is dropped
at debug level; the character then hears nothing beyond the world task's "asked the bot" line.

**The channel relay (D4).** Two switches, both required: staff flag the comsys channel
(`@channel/set Public=relay`, channel admins or `COMSYS_ADMIN`) **and** the operator maps it in
`[[discord.relay]]` (`channel`, `discord_channel_id`, `direction = both | to_discord | to_game`,
`webhook = true`). Game → Discord: every line on a flagged channel is published to
`SendTarget::Relay(name)` (no perception gate — the flag is the staff's declaration that the channel
is public to the relay) and the bridge posts it through a webhook named `rustmush` it finds or
creates in the channel, so it appears under the character's name (`webhook = false` posts as the bot
with a bold name prefix). Discord → game: a non-bot message in a mapped channel from a **linked**
user is spoken on the game channel as their character (followed, else relay, else first) through
`ServiceReq::RelaySpeak`; the server re-checks the `(account, character)` pairing against its
boot-hydrated oracle and comsys runs membership, gag and speak-lock as for a typed line. Lines are
capped at 1 000 characters and 5 per author per 10 seconds; unlinked authors get one DM hint per ten
minutes, refusals one note per ten minutes, banned authors are ignored. A relayed line carries
`origin = "discord"` in history and is never mirrored back (the loop guard); webhook posts come back
as bot-authored messages and are dropped by the reducer.

Portal and permissions for the relay: an inbound mapping needs the **Message Content** privileged
intent toggled on (Bot → Privileged Gateway Intents; a review above Discord's threshold) — the bot
subscribes to `GUILD_MESSAGES | MESSAGE_CONTENT` only when some mapping accepts inbound; the bot's
role needs **Manage Webhooks** in each mapped channel (or a pre-created webhook named `rustmush`),
and **View Channel** + **Send Messages** there. The oracle is hydrated at boot: a character created
since the last restart relays nothing until a restart (fail closed, `RelayError::AccountMismatch`).

**The staff channel (D5).** `[discord].staff_channel_id` names one Discord channel the bot posts
staff-facing lines to, **as the bot** (system lines are never impersonated): every `+request` filing
(`• [request] +request #12 from Nick: A door is stuck  (+job 12)`) and every staff economy alert or
escalation (`‼ [alert] …`). Producers publish these to the reserved relay sink `staff-alerts`
(`mush_core::output::STAFF_RELAY_SINK`); with the id at `0` they are dropped. Staff *reply* in the
game, or on a `Staff` comsys channel mapped `direction = "both"` through the D4 relay — there is no
special reply path. Keep the Discord channel staff-only: job titles are players' words.

**On-call seams (D5, 03 §7a).** What D provides the on-call service, and what O owns:

- **The link, by reference.** On-call keeps `VerifiedContactRef::DiscordLink { account }`; at page
  time it resolves through `AccountRec.discord` (D1). D stores the snowflake once, on the account.
- **A REST-only sender.** `mush_net_discord::DiscordRest` — constructible from the token alone, no
  Gateway, no world; `create_dm`, `send`, `edit`, `webhook_send`. Both halves may hold one; budgets
  are not shared (on-call volume makes that moot).
- **The durable adapter.** `mush_server::discord_dm::DiscordDmAdapter` — `owner = "oncall"`,
  `adapter = "discord.dm"` — is registered into the durable-outbox registry (`ServerDeps::
  outbox_adapters`) in both binaries whenever `[discord].enabled` and the token resolve. Payload:
  `{ "user_id", "text", "incident", "attempt" }`. The message carries `incident #… · attempt n` so a
  duplicate delivery (Discord has no idempotency key) reads as one; a 429/5xx/network fault is
  `Retryable`, a 4xx or closed DMs `Permanent` (on-call then falls through to SMS/email); the
  delivered message id is logged at `info` with the incident. Nothing produces an `oncall` intent yet.
- **Interactions.** A `custom_id` prefix a module claims (`Registrar::discord_interaction("oncall:")`)
  reaches its handler through `ServiceReq::DiscordInteraction` (D3); an Acknowledge button is
  `oncall:ack:<incident>`. A gateway-originated incident's ack would be handled in the gateway.
- **Eligibility is O's.** Whether an account may be on-call, re-verification intervals, rotation,
  escalation, and the operations store are the on-call programme's.

Setup, once, in the Discord developer portal:

1. Create an application; note its **Application ID**. It goes in `[discord].application_id`, or —
   when that is `0` (the default) — in the environment variable `[discord].application_id_env` names
   (`DISCORD_APPLICATION_ID`), so every Discord value can live beside the token. The guild id works
   the same way (`[discord].guild_id`, else `DISCORD_GUILD_ID`). A nonzero toml value always wins.
2. Under *Bot*, create the bot user and copy its **token** into the environment variable
   `[discord].token_env` names (`DISCORD_BOT_TOKEN` by default) — in `.env` for dev, the unit's
   environment in prod. The token is **never** put in `mushd.toml` and never logged
   (`DiscordConfig` holds only the variable's name).
3. Intents: the bot subscribes to *Direct Messages* (not privileged — nothing to toggle) for the
   DM lines of a follow; the content of a DM to the bot arrives without the privileged **Message
   Content** intent, which gates guild messages only. D4 (the channel relay) will need that one —
   a portal toggle while the app is under Discord's review threshold (10 000 unique users at the
   time of writing), a review above it.
4. Invite the bot to **one** guild (`[discord].guild_id`) with the `bot` and
   `applications.commands` scopes. Slash commands (`/link`, `/unlink`, `/whoami`, `/follow`,
   `/detach`, `/say`, `/pose`, `/look`, `/scene`) are registered **globally** at start-up with the
   guild and bot-DM contexts — a guild-scoped command is never offered inside a bot's DM, and the DM
   is where `/link` and `/follow` are meant to be typed. Global registration is usually live within
   a minute; Discord's documentation still allows up to an hour on first registration, and a
   client sometimes needs a restart to refresh its command list. Players must allow DMs from server
   members (or message the bot first) for `/follow` to open the conversation; a refusal is reported
   to them, and nothing is attached.
5. Egress: the gateway process now makes **outbound** connections — HTTPS to `discord.com` and a
   websocket to Discord's gateway — where before it made none. Allow them.

What the bot stores and logs: the Discord user's numeric id (never the handle), the link time,
the player's preferences and the DM channel id once a follow opened it, in the account record and
the `discord:*` keys below; link codes only as SHA-256 with a 10-minute TTL; **no message content**
in either direction above `trace`, and no identity in any log line — the privileges audit
(`@privilege/audit`) is the record of who looked at whose identity and why, and it never contains
one.

The staff surface (`help admin`, `help discord`): `@discord/show <player>` is gated by the
`DISCORD_IDENTITY` **privilege**, which no rank implies — grant it with
`@privilege/grant <player>=DISCORD_IDENTITY=<reason>` (Wizards) and every use is recorded;
`@discord/unlink|ban|unban <player>` are Wizard commands and are recorded too.

## Key layout reference

All keys live in one Redis logical database (db 0 by default). From
`crates/mush-store/src/redis.rs`:

| key | type | contents |
|---|---|---|
| `obj:{id}` | JSON doc | one serialized world object (fields + attrs) |
| `meta:next_id` | string int | id-allocator resume point |
| `meta:schema_version` | string int | app-level schema version |
| `account:{lowername}` | JSON doc | account record (argon2 hash, characters) |
| `ban:{ip}` | string JSON | one siteban, native `EXAT` TTL |
| `meta:index:bans` | set | active `ban:*` keys (a shortcut, so refreshes use `SMEMBERS` + `MGET` instead of `SCAN`; each process scans `ban:*` into it on the first read, every 10 minutes, and after a reconnect, so a ban written by hand counts within 10 minutes) |
| `meta:index:tempban_lifts` | set | active `tempban-lift:*` keys (seeded the same way; stale expired members pruned atomically) |
| `token:{sha256hex}` | string JSON | one web session token record, native `EXAT` TTL (7-day sliding). The key is the SHA-256 of the token — raw tokens are never stored or logged |
| `discord:user:{snowflake}` | string | the Discord reverse index: lowercase account name — the link's uniqueness lock (`account:*` carries the link itself under `$.discord`) |
| `discord:code:{sha256hex}` | string JSON | one pending `@discord/link` code, native `EXAT` TTL (10 min), consumed by `GETDEL`; the key is the SHA-256 of the code — raw codes are never stored or logged |
| `discord:ban:{snowflake}` | string JSON | one Discord-scoped ban (`@discord/ban`), keyed by the Discord user so it survives an unlink |
| `idx:objs` | FT index | RediSearch index over `obj:*` (staff tooling; non-fatal if absent) |
| `mod:{ns}:{key}` | JSON doc | one game-module document (comsys channels/memberships, mail messages/boxes/folders, jobs/notes, weather `cell:{zone}` cells, module `meta`/`next_id` counters) |
| `mod:{ns}:schema` | JSON doc | that module namespace's schema version (see Migrations) |
| `mod:{ns}:hist:{id}` | stream | persisted channel history (`XADD MAXLEN ~`), and any other module ring history |
| `mod:privileges:log:audit:{n}` | JSON doc | one sealed or open chunk of the privileges audit ledger (`@privilege/audit`, `/archive`) |

Do not hand-edit `obj:*`/`meta:*` **or `mod:*`** while the server runs — the
RAM world (and each module's in-RAM state, rebuilt from `mod:*` only at
boot) will not see the change and the next write-through wins. `account:*`
and `ban:*` are read live and are safe to inspect
(`redis-cli JSON.GET account:nick`).

Note for shared instances: the REDIS_URL-gated tests **wipe the `obj:*`,
`account:*`, `ban:*`, `token:*`, `meta:*`, and `mod:*` namespaces** in logical dbs
7–15 *and* in whatever database `REDIS_URL` itself points at (db 0 unless
the URL says otherwise — mush-store's suite uses the URL as given). Never
point `REDIS_URL` at an instance holding real data — module data (channels,
mail, jobs) is wiped along with the world; use a disposable instance. The
RediSearch index only works on db 0, which is one more reason production
uses a dedicated instance on db 0.

## The terminal picture: `[pixel]` (doc 21 G.1b)

The SSH TUI's `^G` picture is drawn per connection in the gateway half (the
all-in-one `mushd` alike), never across the boundary. `[pixel]` holds its
clock and its manners on a slow link; every key defaults and the block may be
left out:

| key | default | what it does |
|---|---|---|
| `frame_interval_ms` | `50` | the clock, 20 Hz for kitty and sixel alike (clamped 10–1000) |
| `low_interval_ms` | `100` | the clock after a step-down (never faster than the clock) |
| `step_down_after` | `3` | picture writes in a row, each slower than a frame, before stepping down |
| `step_up_after_s` | `10` | seconds of writes that kept up before stepping back up |
| `diagnostics` | `false` | staff diagnostics, box-wide: the `u` key (an uncapped clock) and the engineering numbers on the picture's status line |

**The step-down** (doc 21 §3.4). russh stops taking a channel's data once the
client's SSH window is full, so a client that cannot keep up makes the
gateway's write of a picture wait. A picture write that took longer than a
frame skips the next frame; `step_down_after` of them in a row step that
viewer to the 320-wide frame at `low_interval_ms`; `step_up_after_s` of writes
that kept up step it back. A client that stops reading entirely still hits the
pump's 5 s write timeout and is closed, as before.

**`diagnostics`** is the owner's box-wide switch (2026-10-22): off on a box
players use; on for a smoke box (`deploy/dev2/instance.env`,
`PIXEL_DIAGNOSTICS=true`). `@pixel/stats` gives every player their own numbers
either way.

**Metrics** (`/metrics`): `mush_pixel_viewers` (views open now),
`mush_pixel_frames_total` and `mush_pixel_bytes_total` (pictures and their
bytes on the wire), `mush_pixel_slow_skips_total`, `mush_pixel_step_downs_total`.
A viewer costs about 100 KB/s at 640 wide and 20 Hz, and a fifth of a vCPU at
most (doc 21 §5); a box whose step-downs climb is short of uplink, not CPU.

**The web client draws its own picture** (doc 21 G.3b): the cockpit tab runs
the same renderer compiled to WebAssembly (`crates/mush-pixel-wasm`, in the
bundle as `assets/mush_pixel-*.wasm`) from the keyframes the browser already
holds, so a web viewer costs the gateway nothing (measured on dev2: 5 CPU
ticks in 10 s drawn in the browser against 73 drawn by the server). The
gateway's PNG picture stays as the fallback and as a per-browser choice. The
CSP's `script-src` carries `'wasm-unsafe-eval'` for it (WebAssembly only) and
`.wasm` is served as `application/wasm`. Whoever builds `web/dist` needs
`rustup target add wasm32-unknown-unknown`; the box does not, while the
bundle is shipped (`deploy/README.md`).

## The SSH port's gates: `[ipguard]` and `[ssh].auth_deadline_s` (doc 29a §9)

The public SSH port runs its own accept loop and asks the guard about every
TCP connection **before any SSH byte**, because each connection that gets a
handshake costs a key exchange. This is the sshdoorway reviews (doc 29a §7,
§8) applied to the instance's own port; the configuration is `[ipguard]`,
every key defaulting, and one `[ssh]` key:

| key | default | what it does |
|---|---|---|
| `[ssh].auth_deadline_s` | `30` | seconds to authenticate after accept, then as many again to open a channel; past either the connection is disconnected and, 5 s later, cut |
| `max_failures` / `window_s` / `ban_s` | `5` / `600` / `900` | wrong passwords in the window that tempban the network, and for how long |
| `max_token_failures` / `token_window_s` / `token_cooloff_s` | `30` / `600` / `60` | refused web bearer tokens that start a cool-off (never a ban; the 2026-09-20 lesson) |
| `max_conns` | `8` | concurrent connections per network, SSH and web together; over it a connection is told why in the auth banner, refused, and cut within 5 s |
| `v4_prefix` / `v6_prefix` | `32` / `64` | the network an address is folded to before anything is counted |
| `per_ip_new_per_minute` | `20` | new SSH connections per network per minute; the rest are dropped at accept with no handshake |
| `global_connections` | `2048` | SSH connections live at once in the whole process; past it, dropped at accept |
| `per_v6_48_connections` | `64` | SSH connections live at once from one IPv6 /48 across its /64s (one customer allocation is exactly 65,536 /64s) |
| `exempt_nets` | `["127.0.0.0/8", "::1/128"]` | networks (CIDR or one address) exempt from the per-network caps: `max_conns`, the rate and the /48 aggregate — **never** from `global_connections`, which bounds the process rather than the player, and never from the tempban or the sitebans (the doorway's semantics, so the two halves match) |

**Why the deadlines.** russh cannot abort its own session task, and
`inactivity_timeout` is off by design (in-game idlers are furniture). Before
this a connection was only put on a clock when it opened a channel: one that
stalled in the key exchange, or authenticated and never opened a channel, or
ignored the server's disconnect (russh then half-closes and reads until the
client's EOF) held its task and descriptor for ever. Now every accepted
stream sits in a kill switch that is tripped at the deadlines and 5 s after
every server-initiated disconnect, so the slot and the descriptor are always
released. Nothing here touches a connection once it is in the game.

**Every table is bounded and evicts; none fails closed.** A rate table that
refused new networks once full would let one IPv6 /48, connecting once from
each of its 65,536 /64s, lock every new player out in under a minute (doc 29a
§8 F-5). The accept loop also survives an accept error (`EMFILE` under a
descriptor burst): it logs, waits 100 ms and goes on, where russh's own loop
ended and took the port down until a restart while the web side kept
serving.

**The bot fleet.** The owner's `mush-bot` clients run from one address, which
trips a per-address cap of eight; that address belongs in `exempt_nets`. An
exempt address that guesses passwords is still tempbanned like any other.

**Seeing it work.** Refusals are counted, not logged one by one; once a
minute the gateway writes one line when there were any:
`journalctl -u dev1mush-gateway | grep 'SSH accept refusals'` carries the
counters (`rate`, `global`, `per-48`, `per-ip`, `rate-evict`, `map-evict`,
and `exempt` for the admissions the allow-list waved through) and the live
connection count. A typo in `[ipguard]`, a cap of zero or an
unparsable exempt network refuses the boot and the `--check-config`
preflight.

## Sounds and the asset pack (doc 21 G.10, G.11)

**Sounds.** In `@tui` each seated cockpit frame sounds one name: the most
important of its notice kinds (or `overheat` while the frame says so) that
the terminal can play and that has not sounded in the last two seconds. A
terminal whose `XTVERSION` names w11term is sent w11term's OSC 440 by name;
every other terminal gets BEL for the few kinds a pilot must hear. Players
turn it off per connection with `@sounds off`. Nothing to configure.

**The pack is compiled into the gateway.** The repository's `assets/`
(`manifest.json` and `sounds/<kind>.wav`) is embedded by
`mush_net_ssh::assets::SHIPPED` and checked against w11term's manifest rules
the first time it is used; a pack that fails is not served and the gateway
logs `the shipped asset pack fails its manifest` once. So there is no assets
directory on the box and nothing for `deploy.sh` to ship: a new pack is a new
gateway build, deployed with `GATEWAY_RESTART=1`, and every w11term is told
its version when it next enters `@tui`. To replace a sound, put the WAV in
under the same name (RIFF/WAVE PCM, at most five seconds), run
`ASSETS_BLESS=1 cargo test -p mush-net-ssh --lib assets::tests::bless` to
write the manifest, and commit both.

**The `sftp` subsystem.** The SSH server accepts one more session channel on
a connection that is in game, for the `sftp` subsystem only (logged as
`asset pack sftp session started`), and serves the pack read-only from memory
(SFTP v3): open-for-read, read, close, opendir, readdir, stat, lstat, fstat
and realpath; every write, create, rename, remove and link refused, and no
path ever reaches the box's filesystem. Its caps: 64 KiB a read, 1 MiB a
second a session, 32 open handles, one pack session a connection. A third
channel, a shell or exec on the second, and any other subsystem are refused.

## Forked gateway/server split: `[ipc]`

The **default deploy is still the all-in-one `mushd`** binary (gateway + world
in one process). The split is an *optional* two-binary deployment behind the
same `mushd.toml` that unlocks the **hot restart** ("Hot-restart (split)
deployment", below) — restarting the game server without dropping SSH players.
This section covers the two binaries + the `[ipc]` boundary they share; the
hot-restart operational flow (and its accepted losses) is the next section.

**The two binaries.**

- **`mush-server`** owns the world: the single-writer world loop, persistence,
  modules, the game crate, the LLM layer, staff ops. It holds **no** connection
  listeners. It binds the `[ipc]` socket and waits for the gateway.
- **`mush-gateway`** owns the front door: the SSH **and web** listeners,
  the session layer, account auth + the IP guard, and slow-client / link-dead
  policing (it owns the connection buffers). It **dials** the `mush-server`
  unit over the `[ipc]` socket and holds every connection while the server
  is away (doc 33 GG.1); it never starts, stops or restarts it — systemd does.

The two halves are a **clean dependency split**: they depend on neither each
other nor the other half's deps. The gateway links only connection-side crates
(`mush-net-ssh` / `mush-net-web` / `mush-session`, plus a `mush-store` KV handle
for `account:*` / `token:*` / `ban:*`) and pulls in **none** of the game stack
(`mush-llm`, the modules, the game crate, `mush-worldgen`, `mush-npc`). The server
links the game stack and pulls in **none** of the net/session crates. All they
share is the dep-light `mush-config` (the `mushd.toml` model, logging, IP guard,
account helpers) and the `mush-ipc` boundary protocol; the all-in-one `mushd`
binary depends on both halves and supplies the in-process glue. (`cargo tree -p
mush-gateway` / `-p mush-server` are the regression check for this split.)

Both read the **same `mushd.toml`** — each its own relevant sections plus the
shared `[ipc]` one. On a deployed box that file is **rendered, not written**:
`deploy/instance/render.sh` substitutes the box's `instance.env` into
`deploy/instance/mushd.toml.tmpl` and then runs both halves' own
`--check-config` over the result, so a config either half would refuse fails the
deploy instead of the boot. dev1 is rendered from `deploy/dev1/instance.env`;
dev2 still ships a hand-written `deploy/dev2/mushd.toml`.
Point both at the **same Redis** (`[store].redis_url`): the
gateway touches only `account:*` / `token:*` / `ban:*`, the server owns
`obj:*` / `mod:*` / `meta:*`, so a shared instance is correct — and required,
e.g. for `@newpassword` (the server reads the account records the gateway
wrote).

**The `[ipc]` section** (ignored by all-in-one `mushd`):

```toml
[ipc]
# listen = "127.0.0.1:6791"   # localhost TCP: works everywhere (incl. Windows dev)
listen = "/run/rustmush/dev1.sock"   # Linux prod: a Unix-domain socket path

# M18 boundary bounding (DoS/robustness; defaults shown, all #[serde(default)]
# so an older [ipc] with only `listen` still parses and keeps these defaults):
# to_server_cap = 1024        # gateway->server queue depth; over cap, an INPUT frame
#                             #   (Cmd/Query) is shed (must-deliver frames are never shed),
#                             #   logged at warn + counted. Flood-exempt input (mail/chargen
#                             #   paste) bypasses the shed.
# to_gw_cap = 8192            # server->gateway queue depth; every frame is must-deliver, so
#                             #   over cap the whole boundary is torn down — the server exits,
#                             #   its unit restarts it, the gateway's re-attach re-renders
#                             #   every session and heals the loss.
# write_timeout_ms = 5000     # per-frame IPC write timeout; a connected-but-not-draining
#                             #   ("wedged") peer past this tears the boundary down.
# high_water_warn_pct = 80    # edge-gated high-water warn threshold, percent of a queue's cap.
```

(`exit_on_abandoned_supervision`, WS22-S17's knob, is gone with the supervisor
in doc 33 GG.1; an old `[ipc]` still parses, the key is ignored.)

**When the server stays down (doc 33 GG.1).** The gateway never gives up on
the server: it dials the `[ipc]` socket for as long as it runs, and the next
server to answer heals the gap with nobody reconnecting. What is bounded is
systemd's patience — the server unit's start limit is five starts in sixty
seconds (Q-33-5), so a gap past a minute means the unit has stopped
restarting the server and an operator is needed. At that bound the gateway:

- logs one ERROR carrying the fixed marker `SERVER-UNREACHABLE` —
  `journalctl -u dev1mush-gateway | grep SERVER-UNREACHABLE`;
- raises the `mush_server_unreachable` gauge on `/metrics`, which `/healthz`
  also reports as `"server_ok": false` (alert on either; both clear on the
  heal);
- tells the held players once, in place of "restarting; hold on": `GAME: The
  server is down and staff have been paged. You stay connected; play resumes
  by itself when it is back.` — input is still refused with the same words,
  and a new login is refused with `the server is down and staff have been
  paged; please try again later`.

The fix is the unit's: `systemctl status dev1mush-server` says why it stopped
(`journalctl -u dev1mush-server` has the boot that failed); `systemctl
reset-failed dev1mush-server && systemctl start dev1mush-server` brings it
back, and every held session is re-attached. A version-skewed server (the
`IPC-VERSION-SKEW` marker) is reachable, so it never trips this bound; it has
its own notice and its own fix (deploy the matching build).

Every shed, teardown, protocol violation, and write timeout logs and increments a counter
surfaced on `/metrics` (`mush_ipc_frames_shed_total`, `mush_ipc_write_timeouts_total`,
`mush_ipc_to_gw_overflow_total`, `mush_ipc_reannounce_protocol_violations_total`, and the
`mush_ipc_queue_high_water{dir="to_server"|"to_gw"}` gauge), so you can tell when the
boundary is shedding or tearing down. The shed/timeout/overflow/high-water
subset also appears on the wizard `@stats` `IPC boundary:` line; the new
ReAnnounce violation counter is currently `/metrics` plus its error log. These
are not in the minimal `/healthz` liveness JSON. In the split, the forked
`mush-server` serves no HTTP, so its `to_gw`/write-timeout counters reach an
operator through `@stats`; the gateway's `to_server` shed + write-timeout
counters also reach the gateway process `/metrics`.

A value that parses as a socket address is TCP; on Unix anything else is a
filesystem path for a Unix-domain socket. Startup probes an existing socket:
it removes only an inode that refuses connections, and refuses to unlink a live
listener, an ordinary file, or an inconclusive probe. **Prefer the Unix-socket
form on Linux prod** — the boundary is
unauthenticated (the server trusts whatever connects to assert authenticated
sessions), and a `127.0.0.1` TCP port is connectable by *any* local process,
which could impersonate the gateway. A socket in a mode-0750 directory restricts
that to the service user. Never expose the boundary off-box either way.

**systemd + the Unix socket — the gotcha:** the socket lives under `/run`, but a
hardened unit (`ProtectSystem=strict`) mounts `/run` **read-only in the service
namespace**, so the server cannot bind the socket (or unlink a stale one) — you
get `Read-only file system (os error 30)`, or `Address already in use` if a
stale file remains. The fix is **not** `ReadWritePaths` (which needs the dir to
pre-exist, and `/run` is tmpfs) — use **`RuntimeDirectory=rustmush`** (+
`RuntimeDirectoryMode=0750`): systemd creates `/run/rustmush` owned by the
service user, makes it writable in the sandbox, and removes it on stop (no stale
socket survives a restart). `dev1mush-gateway.service` does exactly this.
Changing `RuntimeDirectory` needs a full `systemctl restart` (not `reload`), as
the dir is set up at service start.

**Running the split (manual, M16b):**

```sh
# one config, two readers; start the server first, then the gateway dials it
mush-server --config /etc/rustmush/mushd.toml &
mush-gateway --config /etc/rustmush/mushd.toml
```

Both read `[ipc].listen` from the one file: the server binds it, the gateway
dials it, runs the `Hello` handshake, then accepts SSH connections. A gateway
started with no server answering boots into the restart gap — its listeners
come up, a player who connects is told the server is restarting, and the
gateway heals the gap when the server answers. `--ipc <addr>` overrides the
file for a standalone server under test.

**The command line is strict (WS22-S1).** All three binaries share one parser
(`mush_config::cli`) and refuse anything it does not recognise, with the
offending token on stderr and a non-zero exit:

| line | result |
|---|---|
| `mushd --confg prod.toml` | refused — "unrecognised argument" naming `--confg` |
| `mushd --config` | refused — "needs a value" |
| `mushd --config a --config b` | refused — "given more than once" |
| `mush-gateway --repl`, `mushd --ipc …` | refused — the flag belongs to another binary |
| `mushd --config /nope.toml` | refused — `config file not found: /nope.toml` |
| `mushd` (no `--config`) | the implicit `./mushd.toml`; **absent is fine**, it means the built-in defaults |

That last row is the one asymmetry: a config path you *named* must exist, and a
config path you did not name need not. Every deployed unit in `deploy/` passes
exactly `--config <path>` and is unaffected; a wrapper script that passed an
extra undocumented argument will now fail to start, loudly.

The all-in-one `mushd` service (`deploy/README.md`) remains the default deploy;
the split adds the **hot restart** below, and is proven by
`crates/mush-gateway/tests/split_halves/two_process_e2e.rs` +
`crates/mush-gateway/tests/split_halves/restart_survival.rs` (SSH), plus
`crates/mush-gateway/tests/split_halves/web_split_e2e.rs` +
`crates/mush-gateway/tests/split_halves/web_restart_survival.rs` (web).

## Hot-restart (split) deployment: restart the game, hold the connections

The **split deployment** (M16c/M16d; doc 33 GG.1) is what makes a zero-drop
deploy possible. Two units: `<name>mush-server` is the world, and
`<name>mush-gateway` owns the player SSH **and web** connections and the
session layer and **dials** the server over the `[ipc]` socket. Because the
gateway (not the game process) holds the sockets, the server can be torn down
and rebuilt underneath live players — on both transports:

- **A deploy is a server restart, not a gateway restart.** Build the new
  binaries, then `systemctl restart <name>mush-server`. The fresh server binds
  the same socket; the gateway, untouched, re-attaches every held session, so
  no SSH **or web** connection is dropped. Players see a
  `GAME: The server is restarting; hold on…` line, then
  a fresh room render of wherever they were and
  `GAME: Reconnected. Resuming where you left off.` — mid-scene, no reconnect,
  no re-login. (The replay render and notice are adjacent but clients must not
  depend on their presentation order.) The gateway keeps input in the restart
  gap until the new server has accepted the complete attachment snapshot and an
  exact world-loop `Barrier` has crossed any startup `CommitPending` receipt.
  Thus **Reconnected means commit-ready**, not merely "the IPC Hello arrived";
  a failed replay or barrier tears down that attempt and the gateway dials
  again, backing off. Module working state that shapes that render survives
  the restart (M17; see *Accepted losses across a restart*).
- **A server crash is systemd's to restart.** If the server dies on its own,
  its unit's `Restart=on-failure` (after `RestartSec=2`) brings it back and the
  gateway re-attaches every held session — the same hold-the-connection path
  as a deliberate restart. The **crash loop** is bounded by the unit's start
  limit, five starts in sixty seconds (Q-33-5): a server that keeps dying
  stays down after that until an operator clears it, and the gateway, once
  the gap has lasted that bound, tells players `GAME: The server is down and
  staff have been paged`, still without dropping them (input stays refused
  with a clear message) — see *When the server stays down*. The gateway
  never starts a server, so there is never a second authoritative world/store
  writer to worry about: one unit, one process.
- **During the gap, input is refused, not dropped.** While the server is down
  the gateway rejects commands with the "restarting" notice rather than hanging
  or disconnecting; in-flight service requests fail fast (they do not wait for a
  server that is gone). The connection itself is untouched.
- **The world survives because it was never in RAM to lose.** The new server
  reloads all world objects + durable module state from Redis on boot exactly as
  any boot does (M2 write-through); the gateway-resident session ring and
  per-session sequence numbers continue seamlessly, so no output is duplicated
  or gapped across the restart.

Set it up per instance with `deploy/<name>-split/` (the reference is
`deploy/dev1-split/`, which switches dev1 to the split on the same ports/Redis).
It runs **two** services: `<name>mush-server` (`Type=notify`, READY=1 once the
socket is bound; `Restart=on-failure`, `RestartSec=2`, `StartLimitBurst=5` in
`StartLimitIntervalSec=60`; the LLM key `EnvironmentFile`, the `[ipc]` socket's
`RuntimeDirectory`) and the gateway template `<name>mush-gateway@.service`,
run as two generations `@a` and `@b` of which one serves at a time (`Type=notify`;
`Wants=` + `After=` the server unit, never `Requires=`: a server that is down is
a gap the gateway serves, not a reason for the gateway to stop; a shared
`StateDirectory`; no `EnvironmentFile`, no `ExecReload`). The gateway's
`SIGHUP` is reserved (doc 33 §4.5): logged, ignored. Full walkthrough (first
switch, redeploy, the swap, switch back, adapting to another instance) is in
`deploy/dev1-split/README.md`.

**A wipe holds the world down** (doc 44 cut MW.1). Because a generation
`Wants=` the server, starting or restarting one starts the world, so "do not
start the server" is not something a deploy can say by leaving a `systemctl
start` out. The server unit instead asserts `AssertPathExists=!<instance
root>/server.hold`: while that root-owned file exists every start of the
server is refused, and the generations come up and hold the front door of a
world that is not there. `reset-instance.sh --no-start` and `SERVER_HOLD=1
deploy.sh` set it, and `deploy/instance/launch-bringup.py` lifts it once the
named launch is Active. Both halves also `Requires=` the instance's Redis, so a
Redis restart restarts them (connections drop once): `deploy.sh` refuses one
under a running instance unless `REDIS_RESTART=1`. The procedure, in order, is
[`deploy/README.md`, "Wipe and redeploy"](../deploy/README.md#wipe-and-redeploy).

**Stopping one half stops that half.** `systemctl stop <name>mush-gateway`
stops the gateway only; the server unit keeps running the world (doc 33 GG.2:
the gateway's link ending detaches that gateway's connections, which go
link-dead in the world and are reaped after `[game].linkdead_grace_s` by the
server itself; the gateway that comes back dials in as a new link and its
players log in again). `systemctl stop`
/ `restart <name>mush-server` SIGTERMs the server directly, which drains the
world (the world task, the store writer's flush) and exits zero; the gateway
sees EOF and holds. Before 2026-10-22 the gateway had no `SIGTERM` handler and
the unit's sweep SIGKILLed the server in the middle of its shutdown; on hosts
where systemd's control-group kill fails (`Failed to kill control group …
Invalid argument`, as on conclav.io) the next instance then started while the
old one was still exiting and holding the quarantine spool's lifetime lock —
`quarantine spool preflight failed: … operation would block`, a failed first
start, and a 35 s detour through `Restart=on-failure`. The server still
**waits up to 15 s** for that lock at boot (it prints that it is waiting)
before refusing, inside its unit's `TimeoutStartSec`; a second LIVE server on
the same data directory is still refused.

**The gateway moves by a swap, not a restart** (doc 33 GG.4, §4.4–§4.7). A
gateway change — the embedded web client, an ingress, the session layer, the
renderer, the wire types — is deployed by `deploy/<name>-split/gateway-swap.sh
<name>` (which `deploy.sh` runs when the built gateway binary differs from the
running one's, Q-33-6): the idle generation is started on the same public ports
(`SO_REUSEPORT`; `net.ipv4.tcp_migrate_req = 1` so queued connections move
rather than reset) and its own trusted socket `<stem>.<gen>.sock`; after
`READY=1` and a 5 s stay-up check the trusted symlink `<stem>.sock` the doorway
dials is re-pointed at it, it is enabled, the old generation is disabled and
sent `SIGUSR1`. The old generation **drains**: it closes its listeners, keeps
every session, warns them on the doorway's schedule (12h/6h/2h/1h/15m/1m
remaining) as `GAME:` lines on their own transport, closes at the 24 h
deadline or as soon as it is empty — SSH with the reason, web with a `1012`
close frame the client answers by reconnecting with its resume point onto the
new generation, showing the reason only if that fails — exits 0 and leaves
`draining-<gen>` in the `StateDirectory`. A generation that starts and finds
its own marker reports `READY=1` and exits 0 without binding anything, so a
`Restart=on-failure` restart of a drained generation never serves beside the
live one; only the swap script clears the marker. `SIGTERM` (`systemctl
stop`) is a **finish**: one warning, 30 s, close, exit 0, no marker. The swap
is refused while the idle generation is still draining from the last one
unless `--force` finishes it first; a server deploy that bumps `IPC_VERSION`
(both binaries print theirs with `--ipc-version`) is refused by `deploy.sh`
while a generation drains, for the same reason: its held players could not
re-attach to the new server. The Discord bridge runs in exactly one generation,
under an `flock` on the `StateDirectory`'s `discord.lock`; the draining one
stops its bot at `SIGUSR1` and writes its follows down, the new one takes the
lock and re-follows them.

**On Windows** there is no `SIGHUP`, `SIGTERM` or `SIGUSR1` handling; the
handlers are `cfg(unix)`-gated and compiled out. Restarts there are driven by
the test rig (`crates/mush-gateway/tests/split_halves/harness.rs`, which stands
in for the server unit and sends the generations' signals in-process).
Production is Linux, where `systemctl restart <name>mush-server` and
`gateway-swap.sh` are the deploy.

### Host isolation & production hardening

- **Root vs. service ownership boundary:** `deploy.sh` keeps
  `/opt/rustmush/<inst>`, `/opt/rustmush/<inst>/build`, `instance.env`, and
  `mushd.toml` owned `root:root` (`0755`/`0644`), and systemd units restrict
  `ReadWritePaths=` strictly to `/opt/rustmush/<inst>/data` (plus
  `-/run/rustmush-ssh` for gateways and `StateDirectory=`/`RuntimeDirectory=`).
  Root-executed deploy/swap/bring-up scripts never run service binaries or
  `mush`-writable helpers as `root` (preflight `--check-config`,
  `--ipc-version`, `check-web-bundle.sh`, and trusted-socket symlink updates
  drop privileges via `runuser -u mush`). Swap locks live in `0700 root:root`
  `/run/rustmush-locks/`, and `sshdoorway-logrotate.service` keeps its state
  file in root-owned `/var/lib/logrotate/sshdoorway.status`.
- **Secret `EnvironmentFile` permissions:** `/opt/rustmush/<inst>/<inst>.env`
  is owned `root:root` mode `0600`. Systemd PID 1 reads `EnvironmentFile=` as
  `root` before dropping privileges to the service `User=`, so
  `<inst>mush-server.service` receives its LLM/Discord keys in its process
  environment while `<inst>mush-gateway@.service` (which omits
  `EnvironmentFile=`) cannot read the secret file off disk.
- **Per-instance Unix-socket Redis:** `dev1` and `dev2` run dedicated Redis
  instances with `port 0`, `unixsocket /run/redis-dev{1,2}mush/redis.sock`,
  `unixsocketperm 660`, `User=redis`, `Group=mush`, `RuntimeDirectoryMode=0750`,
  and `StateDirectoryMode=0700` so co-located services (`ghrunner`,
  `sshdoorway`, `caddy`) cannot reach the stores.
- **Development vs. production OS user isolation (rollout requirement):**
  `dev1` and `dev2` intentionally continue sharing the single `mush` OS user on
  `conclav.io` because both are development games. **For production instances,
  isolate dedicated per-instance AND per-half OS users and groups** — separate
  gateway user (e.g. `mush-<inst>-gw`), server user (`mush-<inst>-srv`), and
  dedicated per-instance Redis/IPC access groups — so `/proc/<server-pid>/environ`
  (holding LLM/Discord secrets), IPC sockets, Redis sockets, and data
  directories are isolated at the kernel UID boundary across both instances and
  halves. **Production hosts must also NOT co-locate self-hosted CI runners
  (`ghrunner` / `redis-gate`)** — run CI runners on a separate host.

### Web client (M16d): served by the gateway + survives the hot restart

The gateway serves the **web client** itself — the axum web ingress is
wired into `mush-gateway::serve` on the SAME session layer, accounts, IP guard,
store, and boundary link as SSH. It reads the same `[web]` block from
`mushd.toml` the all-in-one uses. That block has two shapes, chosen per
instance by `WEB_BIND` / `WEB_TLS` / `WEB_TRUSTED_PROXIES` in `instance.env`
(`deploy/README.md` → *Behind Caddy*): **native TLS** — `listen` on the external
address, `tls = { cert, key }`, which needs the gateway **built with
`--features tls`**; or **behind a TLS-terminating reverse proxy on the same
box** — `listen` on loopback, no `tls` key (plain HTTP), and
`trusted_proxies = ["127.0.0.1"]` so bans and the auth rate limit key on the
proxy's `X-Forwarded-For` rather than on the proxy. dev1 and dev2 run the
second shape behind Caddy since 2026-10-31. Both `mush-gateway --check-config`
and `mushd --check-config` refuse a `[web]` table that does not deserialize
(the gateway would otherwise learn it at serve time, where a bad `[web]` is
non-fatal and simply leaves the box without a web client). A WS player
authenticates with a token and receives the SAME `hello` manifest the all-in-one
advertises (who / channels / mail / `<ruleset>.sheet`) — carried from the
server's boot `Hello` over the `[ipc]` boundary and cached in the gateway,
refreshed on every server restart.

**What a visit downloads** (doc 53 unit CL.15). The login page loads about 2.5 MB of script and styles, and
the studios, the trade desk and the mind workshop come when they are opened. CI fails when the login page
passes 5 MB (`web/README.md`, "What loads when"). The files are compressed in two places:

- **The gateway and `mushd`** gzip the web client's files for a browser that accepts it, so a box without a
  proxy is served well too. Their API answers are not compressed.
- **Caddy** (`encode zstd gzip` in `deploy/caddy/Caddyfile`) passes those files on as they are, and
  compresses the rest. The live file on the box changes only when somebody installs it
  (`deploy/README.md`, "Behind Caddy").

Files under `/assets/` have a hash in their name and are cached for a year. `index.html` is `no-cache`, so
a deploy is picked up on the next load. A hashed file that a deploy removed answers 404. A page that was
open since before the deploy then says that it must be reloaded.

To check a box: `curl -sk -o /dev/null -D - -H 'Accept-Encoding: gzip' https://<name>/` should show
`content-encoding: gzip` and `cache-control: no-cache`.

Because a WS session attaches as a structured connection into the same
transport-agnostic session manager an SSH session does, **the connection-holding
hot restart covers web players too**: a WS connection is never sent a Close frame
across a restart — it receives the "restarting" → "Reconnected" system lines and
a fresh room render as ordinary envelopes, with the world intact from Redis, and
keeps playing. Proven by `crates/mush-gateway/tests/split_halves/web_restart_survival.rs`.

A web **bind/serve failure is non-fatal**: the gateway logs it and keeps serving
SSH (and keeping the boundary), so a bad `[web]` config never takes the whole
front door down.

### Content pull requests

The Content Studio, in the web and the Unity client, changes files of this repository. **The game has no
part in that.** The server has no route to a checkout and holds no credential for one. A client gives out a
**set**: one file, `content-studio-pr-bundle.json`, with the edited files, a hash of the text that each edit
started from, and the name of the character that wrote it. A program of its own, `content-pr`
(`crates/mush-content-pr/`), applies the set to the checked-out text, commits it and opens the pull request.

**The steps of the program.** Each takes the set, or `-` for the standard input, and a checkout with its
**full history**:

```sh
cargo run -q -p mush-content-pr -- <step> content-studio-pr-bundle.json . > content-studio-answer.json
```

| Step | What it does |
|---|---|
| `preflight` | compares the set with the base branch, and lists the open studio branches |
| `dry-run` | shows the diff |
| `commit` | commits the set to a new branch of the checkout |
| `push` | commits, pushes the branch, and opens the pull request with `gh` |
| `apply` | writes the files into the checkout itself and runs no git; the scripts of "PR Waves" use it |

The answer goes to the standard output as JSON. What a person should read goes to the standard error. A set
that is refused changes nothing, and the program fails. "Copy PR Command" in the web client gives the line for
`push`. It is for Git Bash or another POSIX shell: Windows PowerShell 5.1 writes the answer as UTF-16.

**The answer goes back to the studio.** "Load Answer" in the web client reads the file, and "Read Answer" in
the Unity client reads the clipboard. The client then shows the comparison, the refusal, the diff or the
address of the pull request beside the staged files. After a refusal for a stale base it can go on from the
base branch's text, which the answer holds. It takes an answer only about the files that it has staged.

**Who runs it, and with which credentials.** There are two ways:
- **A staff member with a checkout of their own** runs the line above. It uses their own git and `gh` login.
  Nothing has to be set up.
- **A machine that takes sets from staff who have no checkout.** Nothing in `deploy/` sets it up, and it must
  not be the machine that serves the game.
  - Give the program a user of its own there, for example `studio-pr`, with no password. In that user's home are
    the built program and a full clone of the repository.
  - The user's only credential is a fine-grained GitHub token for this repository alone, with write access to
    contents and pull requests and to nothing else. Store it with `gh auth login`, then run
    `gh auth setup-git`. It stays in `~/.config/gh/hosts.yml`, which only that user may read (mode 600). It
    never goes into this repository, into the config of the game, or onto the machine that serves it. Protect
    `main` on GitHub, so that the token cannot push there.
  - Each staff member who may send sets gets one line in the user's `~/.ssh/authorized_keys`. The line lets the
    key run the program and nothing else. To take the right away, remove the line:

    ```text
    command="case $SSH_ORIGINAL_COMMAND in preflight|dry-run|push) exec ~/bin/content-pr $SSH_ORIGINAL_COMMAND - ~/rustmush ;; esac; exit 2",restrict ssh-ed25519 AAAA... a-staff-member
    ```

  - They send a set, and get the answer, with one command:

    ```sh
    ssh studio-pr@the-machine push < content-studio-pr-bundle.json > content-studio-answer.json
    ```

**The change names its author.** The commit and the pull request end with the line "Written in the Content
Studio by:" and the name of the character that was logged in. That is text from the set, and its sender can edit
it, so it proves nothing. The program keeps only letters, digits, spaces, `-`, `'` and `.` of it. The git author
is always "RustMUSH Content Studio". On a machine that takes sets, the log of `sshd` says whose key sent one.
A set without a name is refused.

**What it accepts.** A set can hold any number of files of up to 1 MiB each. The studios advise at most 32 files
and 4 MiB in one pull request, for its reader's sake. A file must be `.json` or `.rhai`, and be under
`crates/tacsim/content/` or `crates/mush-pixel/looks/`. Its path is taken in one plain spelling: no `//`, no `/./`,
and no other capitals of a file or folder that is there. A signed pack must verify. A commit is made in a temporary
worktree, so the checkout's own files are not touched, and on a new `content-studio/<name>-<random>` branch, so a
name can be used again. Each step first fetches the base branch and the studio branches from `origin`, if there is
one. When a run is stopped, its worktree stays behind. The next run removes the worktrees of this kind that belong
to the checkout and whose process is gone.

**A stale file is refused.** Each file says which text the author started from. When the base branch has
moved on since, or has deleted the file, nothing is committed, and the answer holds the base branch's
text so that the author can go on from it. A shallow clone cannot show whether a missing file was deleted,
so there the set is refused too; `git fetch --unshallow` mends the checkout.

**A base branch that could not be fetched is named.** The step goes on with the last commit that the checkout
knows, which may be old. The answer says so with the error of `git fetch`: preflight in `base_stale`, which both
clients show, and the other steps in `notes`, or at the end of `error` when they refuse. When the fetch only met
that of another run in the same checkout, the step fetches once more first.

**The studio branches** that preflight lists are those in the checkout and those on `origin`, without the ones
that are merged into the base branch.

**A pin on a version that is in no file is refused.** A pack loads only with the exact versions that it
pins. So each pin of a submitted pack must name the version of a pack in the same set, or else the
version on the base branch. Preflight marks the file `invalid`. Two more sets that the game would not load are
refused in the same way:
- A pack with a new version, while a pack of the base branch that is not in the set still pins the old one. The
  answer names that pack. Add it with the new pin.
- A new file with the id of a pack that another file holds. An old version that is kept beside its pack is no such
  file.

`apply` runs no git, so it does not check these three.

**The data file of the content.** `crates/tacsim/content/shipped.json` pins each pack file to a version and a
digest, and lists the packs that the game loads. The program writes it, so a set never holds it:
- A pack that changed gets its new version and digest, and the old ones go to its `retired` row. **Content that
  moves without its version is refused.** Both studios say so before the set leaves, and `Prepare PR` (in Unity
  `Prepare Pull Request`) raises the versions. Then sign with Check.
- A new unit, component, station, cast or quest pack also joins the list of its folder, so the next build loads it,
  behind the packs that it requires. In `atlas/` that is a pack whose id starts with `neighborhood.` or `region.`; the
  ground of an arena is there too, and is no station. Any other new pack is pinned only, and a new file that is no pack, such
  as an encounter table, is not in the data file. The `notes` of the answer say that a developer must name it in the
  code.
- An old version that the author keeps beside the pack takes no pin. It is one when the pack shipped with its version
  and digest before. A new pack may have a name such as `x_v1`, and is a pack like any other.

The tests hold the content folder to this file, so a studio pull request needs no change to the code for its pins.
A test that holds a number of the game's design still fails when a set changes that number. After an edit by hand,
raise the version and run `TACSIM_WRITE_CONTENT=1 cargo test -p tacsim --test domain_arena every_shipped_file`,
which signs the packs and moves the pins by the same rule.

**Only the edited lines move.** A studio client sends the values of a file and not its layout. The program applies
them to the text on the base branch, which keeps its key order, number spelling, indentation and line ends.
The `notes` of the answer say where that has an effect on the author:
- A file is written whole, as it was sent, when its text cannot be edited. The same happens when another file
  of the set holds the digest of its exact text, as a house mind's manifest does for its envelope. So send
  such a pair in one set.
- A browser reads `10.0` as `10`, and the digest of a pack is over the numbers as they are written. When a
  `10.0` stays in the file, the program checks the author's digest and then writes the one of the new text.

An old version that the author keeps (`-vN`) is a copy of the file on the base branch, byte for byte.

**A pack never goes back to an older version.** A text whose version is lower than that of the file on the base
branch is refused, also when the author has just compared it with the base branch.

**One warning at boot can be harmless.** An author tries out an edit in the running world, and the same edit is
then merged and built. The world keeps the digest over `10`, and the file has the one over `10.0`, under one
version. The boot then says that the world holds another text under the version of the shipped pack. The values
are the same. Only the lane pack has such numbers today. The warning ends with the next version of that pack.

**To keep both a stale edit and the newer work,** apply the set to the commit that the author's server was built
from, and merge.

"PR Waves" in the workspace drawer splits a large set over several branches. Its two scripts, one for bash and one
for Windows PowerShell 5.1, call `apply` once for each wave. A script first commits each wave to its
branch, and then pushes the branches and opens the pull requests. It stops at the first wave that is refused.
Nothing is pushed by then, so the script can be run again. When a push or a pull request fails, run the lines that
are left by hand, since a second run makes the commits again and their push is rejected.

`apply` runs no git, so two things differ from the other steps:
- It cannot tell a deleted file from one that was never merged. So it refuses the edit of a file that is not in
  the checkout. If the file was never merged, take its `baseline_sha256` out of the set. In a script of
  "PR Waves" the set is the JSON in the line above the program.
- It does not look for a pin on a version that is in no file. Such a pack fails later, when it is loaded.

**When a push works and the pull request fails,** the answer is still a success. `pushed` is true, `pr_error`
says what went wrong, and `next_command` is the `gh pr create` that is left to run. **Pushing has never been tried
against GitHub.** The tests push to a folder, and no test opens a pull request.

### Accepted losses across a restart

A hot restart reloads the world from Redis, so **world objects and durable
module state are never lost** (rooms, exits, sheets, mail, jobs, channels,
NPC memories, worldgen drafts — everything that write-through persists). The
**only** things that do not survive a server restart are the pieces of state
that live in the server's RAM by design and were always documented as transient:

- **In-progress input context** — anyone mid-`+chargen` **wizard**, mid-mail
  **compose**, or in any other multi-line editor when the restart hits. The
  input stack is per-actor world RAM; it is dropped and the player lands back at
  the normal command prompt after the fresh look. Submitted/approved sheets and
  sent mail are already persisted and survive — only the *unsubmitted, still-being-typed*
  buffer is lost. (Practically: after the reconnect notice, re-open the editor
  and continue.)
- **`@wait` / scheduler timers** — pending `@wait` entries and other in-RAM
  scheduled callbacks do not fire across the restart; they are not persisted.
  Module *ticks* (weather, etc.) simply resume their cadence on the new server.
- **In-flight LLM calls** — an `@gen`, NPC turn, or ST-adjudication that was
  off-loop when the server went down is abandoned (its budget spend, if the
  provider had already been billed, still counts). Re-issue it. The *results*
  that had already landed (accepted drafts, remembered NPC facts) are persisted
  and survive.
- **Module working state survives (M17).** A module's live in-RAM state slot can
  be mirrored to its own namespace (`mod:<module>:*`) on every mutation — the same
  atomic per-command write-through as object writes — and re-hydrated at boot
  **before** the first re-attached `look` renders. The two character rulesets
  that exercised this (cloaks, pending Storyteller rulings, extended rolls) were
  deleted in 16b cut R-b; the game sheet keeps no scene state of its own (a sheet
  is an object attribute), so today the path carries the built-in modules' own
  stores. Re-seeded/transient bits are accepted losses: the dice RNG re-seeds from
  the OS, and any open `+chargen` input is re-derived from the persisted sheet.
- **TacSim scenes + the per-`(scene, obj)` scene registry — future.** Open
  scenes, their `SceneId`s (they re-number from 0 on each boot), the per-`(scene,
  obj)` `RulesetStateStore` (e.g. per-mech combat `heat`), and per-scene map
  blobs are still transient world RAM, rebuilt empty by `World::from_objects` on
  every boot. This is the reserved TacSim seam (it purges stale scene
  documents on boot by design); scene-registry rehydration for actual tactics
  scenes lands **with TacSim**. Until then, a tactics scene in progress when a
  restart hits is not rehydrated — **re-open it afterward**. Everything
  persisted to durable object state (the sheet) survives regardless; only this per-scene combat working state resets.

Nothing else is silently lost. Announce a deploy anyway if players might be
mid-chargen, mid-compose, or mid-tactics-scene, so they know to expect the dropped
editor buffer or to re-open an active TacSim scene.
