# Glossary — D365FO Deploy Portal

Language of the domain: what users, the portal and Microsoft's tools mean by each word.

## Packages

**Package**
A file the portal stores and can deploy: one zip with D365 Finance and Operations models.
_Avoid_: artifact, build (those are Azure DevOps words).

**Package type**
What layout a Package has: LCS, Merged, Unified or Other. Decides whether it must be converted before deployment.

**LCS package**
A deployable package in the Lifecycle Services layout (AOSService folder, hotfix info). Must be converted to a Unified package before deployment.

**Merged package**
An LCS package the portal built by combining several LCS packages. Behaves as an LCS package.

**Unified package**
A package in the Power Platform layout (TemplatePackage.dll plus PackageAssets) that the Package Deployer installs as is.
_Avoid_: Universal package (a different thing, see below).

**Other**
A package whose layout was not recognized. Treated as LCS for merge and conversion; conversion may fail.

**Auto-detect**
A choice at upload, not a Package type: the portal recognizes the type from the file. Never stored on a Package.

**Universal Package**
An Azure Artifacts feed item that the Release Pipeline consumes. Only exists in Azure DevOps; the portal uploads a Package as a Universal Package when deploying through the Release Pipeline.
_Avoid_: using it for Unified packages.

**Conversion**
Turning an LCS (or Merged/Other) package into a Unified package.

## Deployments

**Environment**
One Power Platform environment with Finance and Operations, the target of a Deployment.

**Deployment**
One attempt to install one Package into one Environment, from queueing to a final status.

**Deployment status**
Where a Deployment is in its lifecycle: Queued → (Merging) → Converting → Deploying → one final status.

**Installation**
The part of a Deployment where the Environment installs the Package. Starts at Deploying and runs inside the Environment, not the portal.

**Success**
The Package Deployer reported a completed result on the expected Environment. The portal does not separately inspect installed modules.

**Failed**
The Deployment stopped before installation, or the Package Deployer reported a failure or targeted the wrong Environment.

**Needs review**
The portal has no proof either way: the Package Deployer gave no completion result, the target Environment could not be confirmed, or the portal stopped during installation. A person checks the Environment.

**Cancelled**
A user stopped the Deployment before installation started. A Deployment that is Deploying cannot be cancelled.

**Release Pipeline deployment**
A Deployment handed to an Azure DevOps release instead of the portal's own worker. Recorded in history against the placeholder environment "Release Pipeline"; its outcome lives in Azure DevOps.

## Tools and the Environment side

**Package Deployer**
Microsoft's installer that runs inside `pac package deploy` and reports the result of an installation. Its report is the evidence for Success or Failed.

**PAC**
Power Platform CLI. Transport that starts the Package Deployer; its own exit code is not evidence of success.

**FO Application Host**
The Finance and Operations side of an Environment that applies packages. Can be busy (for example, another installation) and refuse new packages.

**Package history record**
The Package Deployer's own bookkeeping row about an installation in the Environment. Errors updating it are not installation failures.
