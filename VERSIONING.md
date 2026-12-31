# Versions, images and releases

Part of [DEVELOPMENT_WORKFLOW.md](DEVELOPMENT_WORKFLOW.md). A released version is a Git tag and GitHub release such as
`v1.2.3`. There is no version number in the code.

## Choosing the number

Number releases MAJOR.MINOR.PATCH, and never reuse a number, even if the release failed or was withdrawn.

| Part | When | Example |
| --- | --- | --- |
| Patch | Fixes, with nothing new to learn | `1.0.0` → `1.0.1` |
| Minor | Something new that works with everything existing | `1.0.1` → `1.1.0` |
| Major | Not backwards compatible | `1.1.0` → `2.0.0` |

For this project, "not backwards compatible" includes: going back one version would no longer work with the database, a
server needs a new required setting, or a self-hosted site must do something by hand before updating.

A release takes the highest level of the changes in it.

## Where images come from

Two sets of images are built from the same code.

**Public images**, for people who host the site themselves. The pipeline here builds them, starts the site with them, and
publishes the ones it checked as `ghcr.io/ktvonatv/storytime-api`, `storytime-web` and `storytime-voice`. Every tag that
starts with `pre-` is a prerelease. The full list of tags is in [docs/DEPLOY.md](docs/DEPLOY.md).

**Images for the test and live sites.** The private repository `KTVonATV/storytime-deploy` builds them once per commit,
names them `pre-` with the full commit, and installs them on the test site. After that site passes a short automatic check,
they are labeled `tested-` with the commit. Production gets those same images, not a rebuild.

## Prereleases

The test site runs prereleases, identified by their commit. Production runs releases only.

The rule is that every tested build gets a prerelease number, such as `1.2.0-rc.3`, and a tag with its commit. Today it only
has the commit. The pipeline here can already publish a numbered one, by publishing a GitHub release named
`v1.2.0-rc.3` and marked as a pre-release, which gives the images the tag `pre-1.2.0-rc.3`. Neither site installs those.

## Publishing a release

Publishing updates the live site, so **ask the owner first**.

1. Finish step 6 of the workflow, and note the commit that was checked on the test site.
2. Tell the owner the new number, what changed in customers' words, any database change or new setting, and the version to
   go back to.
3. After the owner approves, publish a GitHub release with the tag on that commit, not simply on `main`. Mark it as the
   latest release; production ignores drafts, pre-releases and anything that isn't the latest.
4. Wait for the pipeline here to pass, and for the `production-site` job of "Update sites" in the deployment repository to
   succeed. If the commit never passed on the test site, nothing is installed. A failed update is not tried again by
   itself.
5. Check the live site and its logs, and report the result.

## Going back

- If a new version doesn't start, "Update sites" puts the previous one back by itself.
- To go back by hand, ask the owner. Then run "Update sites" in the deployment repository with the earlier version, such as
  `v1.0.0`.
- Neither one undoes database changes. That is why every release must work with the database of the next one.
- Before each update the database is saved on the server, and the last 10 copies are kept. Restoring one loses everything
  people added since, so it always needs the owner's decision. Uploaded photos are not in these copies.

## Not in place yet

- **Built once:** the public images and the images for the two sites are separate builds, and publishing a release
  builds the public ones again. So the public release images are checked, but are not the ones that ran on the test
  site.
- **Prerelease numbers:** see above.
- **Reporting the version:** neither site shows its version or commit. The images carry the commit in the label
  `org.opencontainers.image.revision`.
- **Major versions:** the test site installs them by itself, like any other change. It should wait for approval.
