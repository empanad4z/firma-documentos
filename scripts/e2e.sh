#!/usr/bin/env bash
# End-to-end tests: builds and starts the whole system from scratch, runs the Postman collection with Newman
# and always tears everything down, volumes included. Needs only Docker.
#
# It uses its own compose project and the values of .env.example, so it does not touch the development stack
# or depend on a local .env. E2E_API_PORT and E2E_WEBHOOK_RECEIVER_PORT change the ports published on this machine
# (default 18080 and 18081).
# The signing provider answers fast and never fails, so the flows finish in seconds; the integration tests cover
# its failures (ADR 0017).

set -euo pipefail

cd "$(dirname "$0")/.."

readonly project="firmadocs-e2e"
readonly newman_image="postman/newman:6.1.3-alpine"
export API_PORT="${E2E_API_PORT:-18080}"
export WEBHOOK_RECEIVER_PORT="${E2E_WEBHOOK_RECEIVER_PORT:-18081}"

# The shell's variables take precedence over --env-file.
export SIGNING_PROVIDER_MIN_DELAY=00:00:00.100
export SIGNING_PROVIDER_MAX_DELAY=00:00:00.500
export SIGNING_PROVIDER_FAILURE_RATE=0
# The expiration check runs every second, so a document turns EXPIRED right after its date.
export EXPIRATION_INTERVAL=00:00:01
# The batch finish check too, so batch.finished arrives right after the last document of a batch settles.
export BATCH_FINISH_INTERVAL=00:00:01

compose() {
    docker compose --project-name "$project" --env-file .env.example "$@"
}

cleanup() {
    local status=$?
    if [ "$status" -ne 0 ]; then
        echo "End-to-end tests failed; service logs follow." >&2
        compose logs --no-color >&2 || true
    fi
    compose down --volumes --remove-orphans
    exit "$status"
}
trap cleanup EXIT

compose up --build --wait --wait-timeout 300

# Newman runs in the project's network and reaches the API and the notice receiver by their service names.
docker run --rm \
    --network "${project}_default" \
    --volume "$PWD/postman:/etc/newman:ro" \
    "$newman_image" run firmadocs.postman_collection.json \
    --environment local.postman_environment.json \
    --env-var baseUrl=http://api:8080 \
    --env-var receiverUrl=http://webhook-receiver:8080
