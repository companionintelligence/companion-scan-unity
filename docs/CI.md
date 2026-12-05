# Running CI for this repo

Automatic workflow triggers in this repository are **gated**, except for Unity
Tests' pull request runs, which use the self-hosted runner, and the workflows
under [Still automatic](#still-automatic). Other checks run on local hardware,
and the workflows that remain are started deliberately.

Why: GitHub Actions was costing the org $563/month, almost all of it hosted
compute for checks that run just as well on hardware we already own. The spec
check runs on pull requests and on pushes to `main` because it costs nothing:
this repository is public, and GitHub does not bill standard GitHub-hosted
runners for public repositories.

Starting a gated workflow needs the [`gh` CLI](https://cli.github.com) and push
access. `--ref` matters - the workflow file is read from that branch, so a
workflow that only exists on your feature branch must be dispatched against it.

Full cross-repo runbook: `CI-Local-CICD/RUNBOOK.md` (regenerate with
`ci-local docs`). This file is generated - do not hand-edit.

---

Default branch: `main`

### Test locally

```bash
ci-local run --repo CI-Spatial-Unity
```

### Spec checks

From `.agent-configs/specs.toml`. Run only these with `ci-local run --repo CI-Spatial-Unity --only spec`. A required check fails the run; an advisory one is reported as a warning.

- `spec:consent` (advisory): `agentctl spec verify --only consent`
- `spec:permission` (advisory): `agentctl spec verify --only permission`

### Run a check workflow on GitHub

**Spec check** — `spec-check.yml`

```bash
gh workflow run spec-check.yml --repo companionintelligence/CI-XR-Scan-Web-Unity --ref main
```

**Unity Tests** — `unity-tests.yml`

```bash
gh workflow run unity-tests.yml --repo companionintelligence/CI-XR-Scan-Web-Unity --ref main
```

**Web Tests** — `web-tests.yml`

```bash
gh workflow run web-tests.yml --repo companionintelligence/CI-XR-Scan-Web-Unity --ref main
```

### Still automatic

These run without being asked - no action needed:

- `quest-build.yml` on push
- `spec-check.yml` on pull_request, push
