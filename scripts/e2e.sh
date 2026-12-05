#!/usr/bin/env bash
# End-to-end tests: builds and starts the whole system from scratch, runs the Postman collection with Newman
# and always tears everything down, volumes included. Needs only Docker.
#
# It uses its own compose project and the values of .env.example, so it does not touch the development stack
# or depend on a local .env. E2E_API_PORT changes the port published on this machine (default 18080).

set -euo pipefail

cd "$(dirname "$0")/.."

readonly project="firmadocs-e2e"
readonly newman_image="postman/newman:6.1.3-alpine"
export API_PORT="${E2E_API_PORT:-18080}"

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

# Newman runs in the project's network and reaches the API by its service name.
docker run --rm \
    --network "${project}_default" \
    --volume "$PWD/postman:/etc/newman:ro" \
    "$newman_image" run firmadocs.postman_collection.json \
    --environment local.postman_environment.json \
    --env-var baseUrl=http://api:8080
