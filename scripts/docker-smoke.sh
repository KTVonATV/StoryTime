#!/usr/bin/env bash
# Builds the production images from the code, starts the site with an empty database, checks it, and removes it again.
# Uses its own Compose project and throwaway passwords, and never reads .env. Needs ports 5080 and 8080 free.
# SMOKE_PUBLISHED may name a published tag, such as pre-main, to check those images instead of building.
# SMOKE_COMPOSE_EXTRA may name one more Compose file, for example for a proxy during the build.
set -euo pipefail
cd "$(dirname "$0")/.."

project=storytime-smoke
api=http://localhost:5080
web=http://localhost:8080
work=$(mktemp -d)
email=smoke@example.com
password="Aa1!$(openssl rand -hex 16)"
cat > "$work/env" <<ENV
POSTGRES_PASSWORD=$(openssl rand -hex 16)
JWT_SIGNING_KEY=$(openssl rand -hex 32)
ADMIN_EMAIL=$email
ADMIN_PASSWORD=$password
ENV

if [ -n "${SMOKE_PUBLISHED:-}" ]; then
  export STORYTIME_VERSION=$SMOKE_PUBLISHED
  build_file=
else
  build_file=docker-compose.build.yml
fi

compose() {
  docker compose -p "$project" --env-file "$work/env" -f docker-compose.yml -f docker-compose.prod.yml \
    ${build_file:+-f "$build_file"} ${SMOKE_COMPOSE_EXTRA:+-f "$SMOKE_COMPOSE_EXTRA"} "$@"
}
step() { printf '\n== %s\n' "$*"; }
fail() { printf 'FAILED: %s\n' "$*" >&2; exit 1; }
get() { curl -fsS --max-time 15 --noproxy localhost "$@"; }

finish() {
  status=$?
  if [ "$status" -ne 0 ]; then
    compose ps -a || true
    compose logs --tail 150 api web || true
  fi
  compose down -v --remove-orphans >/dev/null 2>&1 || true
  rm -rf "$work"
  exit "$status"
}
trap finish EXIT

wait_for() {
  for _ in $(seq 90); do
    if get "$1" >/dev/null 2>&1; then return; fi
    [ -z "$(compose ps -aq --status exited)" ] || fail "a container stopped while starting"
    sleep 1
  done
  fail "$1 did not answer within 90 seconds"
}

check_site() {
  wait_for "$api/health"
  wait_for "$web/"

  # Every migration in the code must be in the database, not only the ones Entity Framework noticed.
  grep -rhoP '\[Migration\("\K[^"]+' src/StoryTime.Infrastructure/Persistence/Migrations | sort > "$work/expected"
  compose exec -T postgres psql -U storytime -d storytime -Atc 'select "MigrationId" from "__EFMigrationsHistory"' \
    | sort > "$work/applied"
  [ -s "$work/expected" ] || fail "no migrations found in the code"
  diff "$work/expected" "$work/applied" || fail "the database does not have the same migrations as the code"
  echo "ok: $(wc -l < "$work/applied") migrations applied"

  for page in / /login /register /pricing /privacy /help; do
    get "$web$page" > "$work/page" || fail "$page"
  done
  get "$web/" > "$work/home"
  grep -oP '(?:src|href)="\K(?!https?:|/")[^"]+\.(?:js|css|png|ico|webmanifest)(?=")' "$work/home" | sort -u > "$work/assets"
  grep -q 'blazor\.web' "$work/assets" || fail "the home page does not load its scripts"
  while read -r asset; do get "$web/${asset#/}" -o /dev/null || fail "$asset"; done < "$work/assets"
  echo "ok: pages and $(wc -l < "$work/assets") scripts, styles and images"

  get "$web/demo" > "$work/demo"
  grep -q 'Ada Whitfield' "$work/demo" || fail "the website did not show data from the API"
  get -X POST "$web/_blazor/negotiate?negotiateVersion=1" | grep connectionToken >/dev/null || fail "live page connection"
  get "$api/api/auth/login" -H 'Content-Type: application/json' \
    -d "{\"email\":\"$email\",\"password\":\"$password\"}" | grep '"token":"' >/dev/null || fail "admin sign-in"
  echo "ok: website reaches the API, and the admin can sign in"
}

keys() { for s in api web; do compose exec -T "$s" sh -c 'cd /root/.aspnet/DataProtection-Keys && cat key-*.xml'; done; }

if [ -n "$build_file" ]; then
  step "Build"
  compose build
else
  step "Download $SMOKE_PUBLISHED"
  compose pull api web
fi

step "First start"
compose up -d
check_site

step "Deploy again: photos and keys must survive new containers"
compose exec -T api sh -c 'echo kept > /data/media/smoke.txt'
keys > "$work/keys"
[ -s "$work/keys" ] || fail "no keys were saved"
compose up -d --force-recreate api web
check_site
[ "$(compose exec -T api cat /data/media/smoke.txt)" = kept ] || fail "the photo folder was lost"
keys | cmp - "$work/keys" || fail "the keys were replaced"
echo "ok: photos and keys kept"

step "All checks passed"
