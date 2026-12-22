# ADR-002 — Deployment outcome has three values; cancellation stops at installation

**Date:** 2026-12-11
**Status:** Accepted
**Area:** D365FODeployPortal — deployment lifecycle

## Context

Before v1.9.0 the portal had two outcomes, Success and Failed, and signalled Failed by throwing.
"No exception" meant Success, so every case without proof also became Success: log file missing,
log unreadable, no completion line. This was the open item of ADR-001 (direction 2).

The verdict was spread across three modules (stdout check in `PacDeploymentService`, log check in
`PostDeployLogValidator`, and "no exception = Success" in `DeploymentOrchestrator`). Deployment 119
(2026-12-10) showed the cost: a recovered `packageHistoryRecord` error marked a successful install as Failed.

Cancellation was a status write from four places (two pages, the API, and the orchestrator). Cancelling
a Deploying deployment set Cancelled while PAC kept installing, and the orchestrator later overwrote
the status with Success or Failed.

## Decision

1. **Three final outcomes after installation:** Success, Failed, **NeedsReview**. NeedsReview means
   "no proof either way": no completion result, target organization not confirmed, or the portal
   restarted during installation. One pure module, `DeploymentOutcomeJudge`, decides from the PAC
   exit code, PAC output and the Package Deployer log.
2. **Cancellation is possible only before installation** (Queued, Merging, Converting). Once
   Deploying, the environment installs the package itself; killing PAC would not stop it, so the
   portal refuses instead of pretending. All cancellation goes through `DeploymentOrchestrator.CancelAsync`,
   and status transitions are serialized with it.

## Contradiction → technique

**Contradiction:** the portal must give a definite answer (users need a status), and it must not claim
an answer it cannot prove.
**Technique:** separation by condition — a third value for the "no proof" condition instead of forcing
it into Success or Failed.

**Contradiction:** users want to stop a deployment at any time, and a deployment past the start of
installation cannot be stopped from the portal.
**Technique:** separation in time — cancellation is offered only in the phase where it is real.

## Alternatives

- **Kill PAC on cancel during Deploying.** Rejected: the installation continues inside the environment;
  the portal would show Cancelled for an installed (or half-installed) package.
- **Treat "no proof" as Failed.** Rejected: invites redeploying packages that are actually installed.
- **Poll the environment for installed module versions** (ADR-001 direction 3). Deferred: needs extra
  access and minutes per deployment; NeedsReview is the cheap honest step now.

## Consequences

- `DeploymentStatus.NeedsReview = 7` (stored as int, appended last).
- A deployment interrupted by a portal restart while Deploying becomes NeedsReview, not Failed.
- Deploy folders are kept for Failed and NeedsReview.
- API `POST /api/deployments/{id}/cancel` returns 400 for a Deploying deployment.
