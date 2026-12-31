# Deploying without losing data

This guide is for a site you host yourself. The owner's test site and storiesbycampfire.com update themselves; see
[VERSIONING.md](../VERSIONING.md).

Two things on the server must survive a deploy: the database and the uploaded photos.
Both now live in Docker volumes, `storytime_pg` and `storytime_media`.
Two small volumes, `storytime_api_keys` and `storytime_web_keys`, hold the keys that keep emailed links and
open pages working across a deploy. They fill themselves. The first deploy that adds them still breaks
confirmation and password links that were already sent, so those people need to ask for a new one.

Releases before 2026-12-28 kept photos **inside the API container**. The first deploy from one of those
needs the steps below, in order. After that, only step 6 is needed.

Run every command in the folder the site was started from. They work in a Linux or macOS shell and in PowerShell.
Until step 4 is done, do not run `docker compose up`, `down` or `docker system prune`: each can erase the photos.

## 1. Check where the photos are

```
docker compose ps
docker inspect --format '{{json .Mounts}}' $(docker compose ps -q api)
docker compose exec api printenv MediaStorage__RootPath
docker compose exec api sh -c 'find /app/data/media /data/media -type f | wc -l'
```

- The first command must list `api` and `postgres`. If it doesn't, this is the wrong folder.
  `docker compose ls` shows the right one.
- The second shows permanent storage. `[]` means there is none, and the photos are only inside the container.
- The third shows the photo folder. No output means the default, `/app/data/media`.
- The fourth is the number of photo files. Write it down. A "No such file" line for one folder is fine.

If the second command shows a `Destination` that is the photo folder, or a parent of it, photos are already on
permanent storage. Still make the backup, but **stop after step 3** and compare that storage with
`storytime_media` in `docker-compose.yml` first. Otherwise the new release will start with an empty photo folder.

## 2. Stop the site

```
docker compose stop web api
```

`stop` keeps the container and the photos in it. `down` does not.

## 3. Back up

If step 1 printed a photo folder, use it in place of `/app/data/media`.

```
mkdir ../story-backup
docker compose cp api:/app/data/media ../story-backup/media
docker compose exec postgres pg_dump -U storytime -d storytime -Fc -f /tmp/storytime.dump
docker compose exec postgres pg_restore -f /dev/null /tmp/storytime.dump
docker compose cp postgres:/tmp/storytime.dump ../story-backup/storytime.dump
cp .env ../story-backup/env-backup
```

The `pg_restore` line only checks that the backup can be read; no output means it is good.
Check that `../story-backup/media` holds as many files as you wrote down. **Do not go on until it does.**
The backup holds private stories and passwords, so keep it somewhere safe.

## 4. Get the new version and put the photos back

```
git pull
docker compose -f docker-compose.yml -f docker-compose.prod.yml up --no-start
docker compose cp ../story-backup/media/. api:/data/media
```

## 5. Start and confirm

```
docker compose -f docker-compose.yml -f docker-compose.prod.yml up -d
docker compose exec api sh -c 'find /data/media -type f | wc -l'
docker inspect --format '{{json .Mounts}}' $(docker compose ps -q api)
```

The number must match step 1, and the last command must show `"Destination":"/data/media"`.
Then sign in and open a few photos. Keep the backup until you have.

## 6. Every later deploy

```
git pull
docker compose -f docker-compose.yml -f docker-compose.prod.yml up -d
```

This downloads the published images; the server builds nothing. By default it runs `latest`, the newest
release. To stay on one release, put its number in `.env`, such as `STORYTIME_VERSION=1.2.3`. For a test site, use
`STORYTIME_VERSION=pre-main`, the newest code on `main`, and wait until the pipeline has finished for the change you
want. From 1.0.0 on, releases are meant to let you go back one release; an older one may
not work with the newer database. Going back does not undo database changes.

The images are for 64-bit Intel and AMD servers. On an ARM server, or to run your own changes, build from the code
by adding `-f docker-compose.build.yml` after `-f docker-compose.prod.yml`, here and in steps 4 and 5.

The pipeline on GitHub builds these images from the code, starts the site with an empty database and
checks it. To run that check yourself, on a computer that is not already running the site: `scripts/docker-smoke.sh`.

When every check passes, the pipeline also pushes the images it checked to GitHub's container registry, as
`ghcr.io/ktvonatv/storytime-api`, `storytime-web` and `storytime-voice`:

| What happened | Tags |
| --- | --- |
| Release `v1.2.3` published on GitHub | `1.2.3`, and `latest` if GitHub marks it as the latest release |
| Release marked as a pre-release, or named like `v1.2.3-beta.1` | `pre-1.2.3`, `pre-1.2.3-beta.1` |
| Change merged to `main` | `pre-main`, and `pre-` with the first 7 characters of the commit |
| Pull request from this repository | `pre-pr-` with its number |

Every tag that starts with `pre-` is a prerelease.

Never add `-v` to `docker compose down`: it deletes the database and the photos.

## If the site was already rebuilt

The stories and photo details are in the database, which the rebuild keeps. Photo files that were only in the old
container are gone, unless one of these still has them:

1. The old container. `docker ps -a` lists stopped ones. If one is there, do not remove it. Copy from it with
   `docker cp CONTAINER_NAME:/app/data/media ../story-backup/media`.
2. A snapshot or backup of the server's disk from before the rebuild.

Otherwise, deploy with the steps above, which also save any photos added since, and then upload the original
photo files again. A file identical to the lost one goes back onto its existing photo, with its stories and tags.
