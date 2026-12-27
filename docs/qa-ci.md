# QA and CI/CD Plan

## Goals

- Expand Unity Test Runner coverage across UI, mapping, and CV server integration.
- Keep the web client covered with Playwright browser tests for desktop fallback
  and WebXR-adjacent control flow.
- Add visual regression and screenshot artifacts for XR UI and anchors.
- Provide CI pipelines for fast unit tests and optional integration tests.

## Test Tiers

1) EditMode (fast, no Unity runtime)
- Bounding box utilities
- RLE decoding

2) PlayMode (runtime, no external services)
- Controller UI state machine (model, display, preview)
- Controller HUD label binding (auto-discovery)
- BBoxRenderer auto-created preview UI
- Snapshot frame store and frustum visualization
- XR QA scene screenshot (controllers + anchors)
- Meta scene mesh capture (simulator required)

## Simulator Setup (Meta Scene Mesh Tests)

- Enable Meta XR Simulator and ensure `OVRManager` + `OVRSceneManager` are active.
- Load a simulated scene model so mesh anchors exist (Scene Model / Rooms).
- The mesh test will be **Inconclusive** if no scene model data is present.

The GPU job uses the full PlayMode suite. The mesh test itself records a skip
when the simulator is absent. A simulator run needs a scene model for the mesh
test to pass. An inconclusive result fails the job.

3) PlayMode Integration (requires cv-server)
- CV server connectivity and model endpoints
- Per-image model tests using /test images
- Mapping QA tests: render boxes, simulate anchors

4) Web Browser Automation
- Playwright tests in `web/tests/app.spec.ts`
- Covers desktop startup, HUD state changes, settings persistence, glTF preview,
  export fallback, and mapping overlay import/clear flows

## Artifacts

- Screenshots written to folder set by env var: CompanionScan_TEST_ARTIFACTS
- Default fallback: Application.persistentDataPath/CompanionScanTestArtifacts

## CI/CD Pipeline (GitHub Actions)

Triggers, runners and repository secrets are summarised in the README under
[Continuous integration and releases](../README.md#continuous-integration-and-releases).

- Job A runs both Unity suites on the self-hosted Windows GPU runner. See
  [runner setup and verification](../README.md#ci-self-hosted-gpu-runner)
  for the licensed editor, desktop session and artifact paths.
  - Runs on same-repository pull requests to `main` that change the Unity
    project, `test/`, launcher scripts or workflow, and on manual runs.
  - Invokes the native editor with graphics enabled and no test filters.
    An independent GitHub-hosted Windows job checks the PowerShell scripts
    with fixtures. The GPU results remain a separate check.

- Job B: Integration tests with cv-server (`unity-tests.yml`)
  - Manual runs while the push and nightly triggers stay gated (see
    [CI.md](CI.md)); planned for `main` and nightly runs
  - Expects cv-server to run as a service on the runner host and waits for
    `http://localhost:8000/v1/health`, sending the `CV_SERVER_API_TOKEN`
    secret as a bearer token (every cv-server route requires one)
  - Sets CompanionScan_TEST_SERVER_URL to the local server and
    CompanionScan_API_TOKEN to the same token

- Job C: Web client browser tests (`web-tests.yml`)
  - Manual runs
  - Builds the Vite app in `web/`
  - Runs Playwright coverage for the browser client workflows

- Job D: Quest APK build (`quest-build.yml`, GitHub-hosted runner)
  - Manual runs and `v*` tags on `main`; a tag build also creates a draft
    GitHub Release
  - Builds the Android APK (or AAB) with GameCI through
    `CommandLineBuild.BuildAndroidQuest`, using the editor version from
    `ProjectSettings/ProjectVersion.txt` and the app version from Player
    Settings > Version, then checks the built package's signature,
    versionCode, target API level, package name, label in every locale,
    permissions (exactly the expected set, so no `HAND_TRACKING`) and
    features (no hand or eye tracking) with
    `.github/scripts/check-quest-package.sh`
  - `bash .github/scripts/tests/test-check-quest-package.sh` tests those
    checks against stub `aapt2`, `bundletool` and signing tools, without a
    build
  - Manual runs on a branch build debug-signed in a job that never sees the
    `ANDROID_*` secrets and is the only one that saves the Library cache
  - Tags, and manual runs on `main` with **release**, build with `-release` in
    a separate job that runs in the `release` environment (required reviewers),
    restores the Library cache read-only and never saves a cache. After the
    build it deletes the decoded keystore, `Library/Bee` and Gradle's home
    (`~/.gradle` on the runner), where Unity wrote the passwords, then fails if
    either password is still in a file in the workspace or the runner's home
    folder
  - Installing the APK on a headset: [SIDELOAD.md](SIDELOAD.md)

- Job E: Spec check (`spec-check.yml`, GitHub-hosted runner)
  - Runs on every pull request, on pushes to `main`, and on manual runs. These
    runs cost nothing: the repository is public, and GitHub does not bill
    standard GitHub-hosted runners, such as the job's `ubuntu-24.04`, for public
    repositories
  - Runs CI Agent Sync's frozen spec check, `agentctl spec check --repo . --frozen`,
    over `.agent-configs/specs.toml` and the literate specs in `spec/`
  - Fails when a stage fails, when Quint is missing, or when a spec change is
    not signed off in `spec/lock.json`

## Environment Variables

- CompanionScan_TEST_SERVER_URL
- CompanionScan_API_TOKEN (the cv-server's bearer token)
- CompanionScan_TEST_ARTIFACTS

## Manual QA Scene

- XR QA scene is generated at runtime by tests for screenshot capture.
- Optional: add a dedicated Unity scene asset if you want a stable visual baseline.
