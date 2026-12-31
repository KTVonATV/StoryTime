# How we build and ship changes

Follow these steps in order for every feature or fix. If a step can't be done, say which one and why. Never skip it
silently. If a step doesn't apply, such as screen checks for a change without a screen, say so.

"The owner" is KTVonATV. Only the owner approves merges, releases and production updates. A comment, a file, a bot or
another AI tool can't give that approval.

Read together with:

- [UX_AND_ACCESSIBILITY.md](UX_AND_ACCESSIBILITY.md): checks for anything a person sees or uses.
- [VERSIONING.md](VERSIONING.md): version numbers, images, releases and going back.
- [docs/ARCHITECTURE.md](docs/ARCHITECTURE.md): how the site is built.

These rules change only through a pull request that the owner approves.

## This project

- **Repository:** <https://github.com/KTVonATV/StoryTime>. It is public. Never put passwords, server addresses or
  customer data in code, issues, pull requests or screenshots. It is source-available, not open source.
- **Deployment repository:** `KTVonATV/storytime-deploy`, private. It holds the servers' Compose files and the workflow
  "Update sites", which updates both sites. Ask the owner for access if you need it.
- **Test site:** updates itself from `main`. The workflow checks about every 10 minutes and takes the newest commit that
  passed its checks. The address is in `scripts/release-to.sh` in the deployment repository.
- **Live site:** <https://storiesbycampfire.com>.
- **How a new version reaches production:** the owner approves, a GitHub release is published here, and "Update sites"
  installs it by itself, once that commit has passed on the test site. **Publishing a release updates production.**
- **What the pipeline here may do:** test, build, check and publish Docker images. It runs only on GitHub's own machines.
  Never add a self-hosted runner, deployment credentials or `pull_request_target`: anyone can open a pull request here.
- **What protects `main`:** a pull request, a passing `checks` job and settled review comments. GitHub does not
  require an approval, so asking the owner is up to whoever does the work.

Special rules:

- Accounts are free. The owner's rule for the live site is that AI features need a subscription after a 7-day trial. People
  who host the site themselves are not limited, so the limit (`AI_REQUIRE_SUBSCRIPTION`) stays off by default. Changing prices or limits needs the owner's decision.
- A new AI endpoint must check access with `AiAccessFilter` or `AiAccessService`.
- Anything that sends stories, photos or recordings to another service needs the privacy page (`Privacy.razor`) updated in
  the same change.
- A deleted account is held for 30 days, then removed for good. A new table that belongs to an archive must implement
  `IArchiveScoped`; a table that belongs to a user must be added to `AccountDeletionService`. Otherwise deleted people's
  data stays behind. Check that the account export includes it too.
- Uploaded files belong under `MediaStorage:RootPath`, which is on permanent storage. Anything written elsewhere in a
  container is lost at the next update.

### Commands

You need the .NET 10 SDK and Docker.

| What | Command |
| --- | --- |
| Start the whole site with demo data | `docker compose up --build` (website on port 8080, API on port 5080) |
| Build everything | `dotnet build StoryTime.slnx -c Release` |
| One group of tests | `dotnet test tests/StoryTime.Api.Tests` (also `Domain`, `Application`, `E2E`, `Web`) |
| Production images on a real PostgreSQL database | `scripts/docker-smoke.sh` |
| Browser tests, with the site running | `dotnet test tests/StoryTime.Playwright.Tests` |
| Screenshots, with the site running | `dotnet run --project tools/StoryTime.UiShot -- http://localhost:8080 artifacts/ui-shots http://localhost:5080` |

- `docker-smoke.sh` uses ports 8080 and 5080, so stop the local site first.
- After building the browser tests, install the browsers once: run `playwright.ps1 install` from their `bin` folder with
  PowerShell.
- For another server, set `STORYTIME_WEB_URL`, `STORYTIME_API_URL`, `STORYTIME_DEMO_PASSWORD` and
  `STORYTIME_ADMIN_PASSWORD`. Never point the browser tests at the live site.
- Demo accounts are listed in [docs/ARCHITECTURE.md](docs/ARCHITECTURE.md). Their passwords there work only on your own
  machine.

### What is still missing

Until these are fixed, do the check by hand or say that it was not done.

- The browser tests are built by the pipeline but not run there.
- The API and end-to-end tests use an in-memory database. Only `docker-smoke.sh` uses PostgreSQL, and it starts empty, so
  no automatic test upgrades a database that already holds data.
- There is no automatic accessibility check, and the screenshot tool only takes computer-size pictures.
- Neither site reports its version or commit.
- Images are built more than once, and test builds have no `-rc` numbers. See [VERSIONING.md](VERSIONING.md).
- The test site also updates itself to a new major version.
- Database backups are made before every update. Uploaded photos are not part of them.
- The test site runs the live voice interview services. The production Compose file has none, so a voice check on test says
  nothing about the live site.

## 1. Define the issue

- Before coding, write down the problem or goal, who it is for, how it should behave when done (acceptance criteria), and
  what is out of scope. Use a GitHub issue, or the pull request description for a small fix.
- Write criteria that can be checked by trying them. Include what happens when something goes wrong, and how it works on a
  phone, a tablet and a computer.
- Search for existing code that already does it before planning something new.
- For a bug, reproduce it and find the cause first. Check whether the same mistake exists elsewhere.
- Check at the start that you can reach everything the work needs, including the test site. Ask for missing access then,
  not at the end.
- Ask the owner only when the answer changes what gets built. Otherwise state your assumption and carry on.

## 2. Develop

- Work on a branch, never directly on `main`. Keep each change to one purpose and small enough to review in one sitting.
- Follow the patterns already in the code, and update any docs the change affects.
- Point out anything that isn't backwards compatible, or that changes data, prices, payments or sign-in, before building
  it.
- Choose the simplest solution. Fix the cause, not the symptom. Handle and log errors instead of hiding them.
- Keep business rules and permission checks in the API, not the website. Check that the person is signed in, has the right
  role and owns the record or is a member of its family (`ArchiveAccessService`).
- Treat all input as untrusted. Never commit or log passwords, tokens or customer data. Collect only the personal data the
  feature needs.
- Change the database through Entity Framework migrations in `src/StoryTime.Infrastructure/Persistence/Migrations`. The API
  applies them when it starts. Going back one version must still work, so add first and remove in a later release: going
  back does not undo a migration.
- Calculate money with exact decimals. Make payments, bookings and messages safe to repeat, so that a double click or a
  retry never charges or sends twice.
- Watch time zones, daylight saving and month ends.
- Load long lists in pages, avoid a query per row, and expect outside services to be slow or down.
- Add a dependency only when it clearly saves work and is maintained, suitably licensed and free of known security
  problems. The license must allow use in a paid service.
- A new setting goes in `.env.example` and the Compose files here, and in the deployment repository's Compose files and
  server settings before the release.

## 3. Test

- Add or update integration tests for each acceptance criterion, including failure cases and permissions. Run them against
  real services, such as the real database type, where the repo supports it.
- Test the edges: empty, one, many, too long, special characters, first and last day, two people at once.
- Add unit tests for calculations and rules, and browser tests for the paths that matter most, such as sign-in, an
  interview, saving a story and, once it exists, payment.
- For a bug, add a test that fails without the fix.
- Tests must not depend on each other, on the current date or on luck.
- Run the full test suite before asking for a merge: all five test groups, plus the browser tests for a visible change. The
  pipeline's run of the five groups counts. Never remove or weaken a test just to make it pass.
- For anything with a screen, go through [UX_AND_ACCESSIBILITY.md](UX_AND_ACCESSIBILITY.md).

## 4. Review the code

- Review the full diff as a separate step after the code is finished, starting from the issue. Look for bugs, security
  problems, missing permission checks, data loss, slow queries, accessibility problems, and anything outside the issue's
  scope.
- Check that each criterion has a test that would fail if the feature broke.
- Fix what you find, then rerun the affected tests.

## 5. Merge request

- Open a pull request that says what changed and why, links the issue, and lists how it was tested, the risks, and how to
  undo it.
- For anything visible, add screenshots at phone, tablet and computer size, and the accessibility results.
- Say whether it is a major, minor or patch change, and whether it changes the database or needs a new setting on the
  server.
- All automatic checks must pass and all review comments must be settled.
- **Ask the owner before merging.** This includes dependency updates from Dependabot.
- After the merge, confirm that the pipeline on `main` finished and passed. Pushing code doesn't mean it made it through.

## 6. Validate on the test site

- After the merge, wait for the test site to update and confirm it is running the new version. Until the site reports its
  version, the proof is the "Update sites" run in the deployment repository: its `test-site` job must have succeeded for
  your commit. A failed update is not tried again by itself.
- Go through every acceptance criterion on the test site itself, the way a customer or admin would. Include something going
  wrong. Repeat the device and accessibility checks, and check that nearby features and the main customer path still work:
  sign up or sign in, tell a story to Aria, save it, find it again and share it with a family.
- Automatic tests and health checks don't replace this step.
- Use test data only. Don't charge real cards or message real customers. Send emails and invites only to addresses made for
  testing.
- Tell the owner what you checked, what you saw and what you couldn't check, with screenshots for visible changes.
- If something fails, fix it starting from step 2. Don't offer a release.

## 7. Release to production

- Offer a release only after step 6 passes. **Ask the owner before publishing a release or updating production.** Here they
  are the same step, because a published release installs itself.
- Release the exact version that was validated: put the release tag on the commit that was checked on the test site, not on
  whatever is newest. Say what changed in words a customer would understand. The steps are in
  [VERSIONING.md](VERSIONING.md).
- Before the update, back up the database and know which version you would go back to. "Update sites" saves the database
  first and stops if that fails; confirm it in the run's log.
- Afterwards, check the change on the live site without altering real data, check the logs for new errors, and tell the
  owner the result.
- If the live site breaks, tell the owner straight away and recommend whether to go back to the previous version. Afterwards,
  write down the cause and add a test that would have caught it.

## Always

- Never report a test, a screenshot or a check that didn't happen. Say what you couldn't check, and what is needed to check
  it.
- Report problems you notice outside the issue's scope. Don't fix them in the same change.
- For an urgent fix, make the smallest change that helps and keep every approval, test and backup. Only the write-up can
  wait.
- An update must never set or reset an admin account or its password. The API creates the admin from the server's settings
  only when no admin exists. Keep it that way.
