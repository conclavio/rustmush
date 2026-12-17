#!/usr/bin/env bash
# Pull one container image for a CI job, trying again when the registry
# refuses for a moment.
#
#   bash scripts/ci-docker-pull.sh redis:8
#
# Why: a hosted runner pulls from Docker Hub without an account, and now and
# then the Hub's token endpoint answers "429 Too Many Requests" (main's run
# 49904905429, 2026-12-16: the Redis fault job failed in its first step, with
# no test run). A `docker run` of an image that is not on the runner makes
# that pull itself and fails with it. Pulled here first, the same refusal
# costs a wait and not the job. The step that follows runs the image as
# before.
#
# Five tries, 15 s longer each time (15, 30, 45, 60: two and a half minutes
# of waiting at most). A refusal that outlasts that fails the step with the
# registry's own message, which is the last thing printed.
set -euo pipefail

image="${1:?usage: ci-docker-pull.sh <image>}"
tries=5

for try in $(seq 1 "$tries"); do
  if docker pull "$image"; then
    exit 0
  fi
  if [ "$try" -lt "$tries" ]; then
    wait=$((try * 15))
    echo "::warning::docker pull $image failed (try $try of $tries); trying again in ${wait}s"
    sleep "$wait"
  fi
done

echo "::error::docker pull $image failed $tries times"
exit 1
