# Continuous integration

`.github/workflows/unity.yml` runs on GitHub Actions with [GameCI](https://game.ci) (Unity in Docker on an Ubuntu runner).

| Job | When | What |
|---|---|---|
| Play-mode tests | Every push to `main` and every pull request into it, unless it only touches Markdown, `docs/` or `Research/`; also by hand | Compiles the project and runs the `Fragsurf.ReplayHarness` play-mode tests, the same as "Running the tests" in the README. Results appear as a "Play-mode test results" check, in the run's summary, and as the `play-mode-test-results` artifact (the results XML and Unity's log) |
| Linux dedicated server build | Only by hand: **Actions > Unity > Run workflow** | Runs `DedicatedServerBuild.BuildBatch` for Linux and uploads the server as the `Server-Linux` artifact (kept 7 days) |

Pull requests from forks are skipped: they get no secrets, so they cannot activate Unity.

## One-time setup

Unity needs a license to run, even in a container. With a Personal license:

1. On any machine with Unity Hub, sign in, then **Preferences > Licenses > Add > Get a free personal license**. Hub can show a license without having written the file, so go through **Add** even if one is listed.
2. Open the license file in a text editor and copy all of it:
   - Windows: `C:\ProgramData\Unity\Unity_lic.ulf`
   - macOS: `/Library/Application Support/Unity/Unity_lic.ulf`
   - Linux: `~/.local/share/unity3d/Unity/Unity_lic.ulf`
   (`ProgramData` is hidden in Explorer; type the path into the address bar.)
3. On GitHub, open the repository's **Settings > Secrets and variables > Actions > New repository secret** and add three secrets:
   - `UNITY_LICENSE`: the whole contents of the `.ulf` file
   - `UNITY_EMAIL`: the Unity account's email
   - `UNITY_PASSWORD`: the Unity account's password
4. Sign out of Unity Hub on that machine if you do not use Unity there, so the seat is free.

With a Pro or Plus license, add `UNITY_SERIAL` (the serial key), `UNITY_EMAIL` and `UNITY_PASSWORD` instead of `UNITY_LICENSE`.

Nothing else is needed: the workflow asks for the `checks: write` permission it uses itself.

GameCI signs in with the email and password, so an account that only signs in through Google, Apple or SSO needs a Unity password set first.

## What a run costs

- **Minutes**: the repository is public, so GitHub-hosted runner minutes are free. The first run imports the whole project (expect 20 to 40 minutes); later runs restore `Library/` from the cache and are much faster.
- **Git LFS bandwidth**: the music under `Assets/Audio/Music/` is in LFS (about 20 MB) and the NetworkManager prefab references it, so the runner fetches it rather than leaving pointer files that Unity fails to import. The LFS objects are cached under a key made from the list of LFS files, so the quota is spent again only when the music changes or the cache goes unused for 7 days.
- **Caches**: `Library/` (one per job, keyed on `Assets/`, `Packages/` and `ProjectSettings/`) and `.git/lfs`. GitHub keeps 10 GB of caches per repository and evicts the oldest first.

## When it fails

- **"Activation failed" or a license error** in the first step that runs Unity: a secret is missing or wrong, or the `.ulf` came from a different account than `UNITY_EMAIL`.
- **No results file** in the summary: Unity stopped before running tests, usually a compile error. Open the `play-mode-test-results` artifact and read `playmode.log` (search for `error CS`).
- **A test fails** only on CI: the summary lists it by name, and the check run shows the message and stack. The tests use loopback UDP sockets and resolve `localhost`; both work in the GameCI container.
- **The image cannot be pulled**: GameCI publishes Unity 6000.3.x Ubuntu images only at image version 4, which the workflow sets with `GAMECI_IMAGE_VERSION`. After upgrading Unity, check that `unityci/editor:ubuntu-<version>-linux-il2cpp-4` exists on Docker Hub.

## Later

The same builder can make the Windows tester client (`ClientBuild.BuildBatch`, `targetPlatform: StandaloneWindows64`, on a `windows-mono` image) and deploy the Linux server (`Tools/Server/`); see "Automating it" in `docs/GAME_DIRECTION.md`.
