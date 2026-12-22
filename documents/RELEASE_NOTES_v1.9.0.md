# D365FO Deploy Portal — Release Notes v1.9.0

**Release Date:** December 2026
**Type:** Deployment outcome and lifecycle — new **Needs review** status, honest cancellation, false FAILED fix

---

## New: Needs review status

A deployment now ends in one of three outcomes after installation:

- **Success** — Package Deployer reported `Result:SUCCESS` on the expected environment.
- **Failed** — install failure markers (`RaiseFailEvent`, `Installation failed for Finance and Operations`, `Result:FAILED`, …), wrong target environment, or Package Deployer never reached the organization.
- **Needs review** — no proof either way: no completion result, target organization not confirmed, or the portal restarted while the package was installing. Check the package status in the environment.

Previously such cases were shown as Success. See `documents/decisions/ADR-002-deployment-outcome-and-cancellation.md`.

## Bug Fixes

### False FAILED on a recovered Package Deployer error (deployment 119)

A dropped connection while Package Deployer updated its own `packageHistoryRecord` produced a `PackageDeployVerb Error` line, and the portal marked the deployment Failed although Package Deployer finished with `Result:SUCCESS`. Generic error lines now count only when there is no SUCCESS result; errors about the package history record are ignored. Explicit install failure markers still fail the deployment.

### Cancelling a running deployment

Cancel used to mark a Deploying deployment Cancelled while PAC kept installing, then the status was overwritten with Success/Failed. Now:

- Cancel is available only before installation (Queued, Merging, Converting).
- A Deploying deployment cannot be cancelled; UI and API say so (`POST /api/deployments/{id}/cancel` returns 400).
- Cancellation and worker status changes are serialized; a cancel during conversion stops the deployment before installation.

### Environment “Test connection” / “Refresh name” no longer bypass the PAC auth/bind window

They now take the same exclusive auth/bind window as deployments.

### Drag-and-drop upload stored type “Auto”

Uploads with “Auto-detect” through drag-and-drop stored `Auto` as the package type. The type is now detected. Existing packages with type `Auto` keep it and deploy as before (converted as LCS).

### Release Pipeline history record

If the “Release Pipeline” placeholder environment was deleted, the history record fell back to environment Id 1. The placeholder is now recreated instead.

### Deployment log writes

Log lines from PAC output no longer write to the deployment's database context concurrently.

## Internals

- `DeploymentOutcomeJudge` — one pure module decides the outcome from PAC exit code, PAC output and the Package Deployer log. `PostDeployLogValidator` removed; pre-deploy validators unchanged.
- `IPacAuthService.BindAsync` returns a session that holds the auth/bind window; the required call order is no longer the caller's job.
- `PackageTypes` — package type values and rules in one place.
- `GLOSSARY.md` — domain terms (Unified package vs Universal Package, deployment statuses).

---

## Installation & Upgrade

### Docker (GitHub Container Registry)
```powershell
docker pull ghcr.io/vglu/d365fo-deploy-portal:v1.9.0
```

### Docker Hub
```powershell
docker pull vglu/d365fo-deploy-portal:v1.9.0
```

### Local publish
```powershell
.\scripts\publish.ps1
.\publish\start.cmd
```

Open http://localhost:5000

---

## Notes

- No database migration needed: the new status is stored as a new integer value.
- Deployment 119 (2026-12-10) is stored as Failed; it was a successful install. Change it manually if needed.
