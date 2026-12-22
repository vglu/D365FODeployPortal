using DeployPortal.Models;
using DeployPortal.Services.Deployment.Validation;
using NUnit.Framework;

namespace DeployPortal.Tests.Deployment;

/// <summary>
/// Verdict on a finished <c>pac package deploy</c> run (ADR-001: exit code 0 is not success).
/// </summary>
[TestFixture]
public class DeploymentOutcomeJudgeTests
{
    private const string ExpectedUrl = "test-env.crm.dynamics.com";

    private const string TargetLine =
        "PackageDeployVerb Information: 8 : Message: Deployment Target Organization Uri: https://test-env.crm.dynamics.com/XRMServices/2011/Organization.svc/web";

    private const string WrongTargetLine =
        "PackageDeployVerb Information: 8 : Message: Deployment Target Organization Uri: https://WRONG-env.crm.dynamics.com/XRMServices/2011/Organization.svc/web";

    private const string SuccessLine =
        "PackageDeployVerb Information: 8 : Message: ****** PACKAGE DEPLOYMENT PROCESS COMPLETED. Result:SUCCESS  Duration:00:31:31.840 ******";

    private const string FailedLine =
        "PackageDeployVerb Information: 8 : Message: ****** PACKAGE DEPLOYMENT PROCESS COMPLETED. Result:FAILED  Duration:03:04:40.461 ******";

    private const string TransientHistoryError =
        "PackageDeployVerb Error: 2 : Message: Exception caught while attempting to update the packageHistoryRecord " +
        "2a331d13-a2f4-f111-a5eb-e4fade562333 with state Active and status InProcess. Exception: " +
        "System.ServiceModel.CommunicationException: The underlying connection was closed";

    private static DeploymentOutcome Judge(string? output, string? log = null, int exitCode = 0, string url = ExpectedUrl) =>
        DeploymentOutcomeJudge.Judge(exitCode, output, log, url);

    [Test]
    public void Success_WhenResultSuccessAndExpectedTarget()
    {
        var outcome = Judge($"{TargetLine}\n{SuccessLine}");
        Assert.That(outcome.Status, Is.EqualTo(DeploymentStatus.Success));
        Assert.That(outcome.Evidence, Does.Contain("Result:SUCCESS"));
    }

    [Test]
    public void Success_WhenEvidenceIsOnlyInLogFile()
    {
        var outcome = Judge("PAC finished", $"{TargetLine}\n{SuccessLine}");
        Assert.That(outcome.Status, Is.EqualTo(DeploymentStatus.Success));
    }

    [Test]
    public void Success_Deployment119_TransientPackageHistoryErrorThenSuccess()
    {
        var outcome = Judge($"{TargetLine}\n{TransientHistoryError}\nPost-import process complete.\n{SuccessLine}");
        Assert.That(outcome.Status, Is.EqualTo(DeploymentStatus.Success));
    }

    [Test]
    public void Success_WhenEnvironmentUrlHasSchemeAndTrailingSlash()
    {
        var outcome = Judge($"{TargetLine}\n{SuccessLine}", url: "https://test-env.crm.dynamics.com/");
        Assert.That(outcome.Status, Is.EqualTo(DeploymentStatus.Success));
    }

    [Test]
    public void Failed_WhenExitCodeNonZero()
    {
        var outcome = Judge($"{TargetLine}\n{SuccessLine}", exitCode: 1);
        Assert.That(outcome.Status, Is.EqualTo(DeploymentStatus.Failed));
        Assert.That(outcome.Summary, Does.Contain("exit code 1"));
    }

    [Test]
    public void Failed_WhenRaiseFailEventInLog()
    {
        var outcome = Judge("", $"PackageDeployVerb Information: 8 : Message: RaiseFailEvent - update progress with fail event\n{TargetLine}");
        Assert.That(outcome.Status, Is.EqualTo(DeploymentStatus.Failed));
        Assert.That(outcome.Evidence, Does.Contain("RaiseFailEvent"));
    }

    [Test]
    public void Failed_WhenFoInstallFailed_EvenIfExitCodeZero()
    {
        var outcome = Judge($"Error: Installation failed for Finance and Operations application\n{TargetLine}");
        Assert.That(outcome.Status, Is.EqualTo(DeploymentStatus.Failed));
        Assert.That(outcome.Evidence, Does.Contain("Installation failed for Finance and Operations"));
    }

    [Test]
    public void Failed_WhenResultFailed()
    {
        var outcome = Judge($"{TargetLine}\n{FailedLine}");
        Assert.That(outcome.Status, Is.EqualTo(DeploymentStatus.Failed));
        Assert.That(outcome.Evidence, Does.Contain("Result:FAILED"));
    }

    [Test]
    public void Failed_WhenConfigFileMissing()
    {
        var outcome = Judge("", "Failed to Load the Import Configuration : Config File Missing\nPackageDeployVerb Error: 2 : Message: Selected Plugin is null");
        Assert.That(outcome.Status, Is.EqualTo(DeploymentStatus.Failed));
    }

    [Test]
    public void Failed_WhenWrongEnvironmentTargeted_EvenWithSuccessResult()
    {
        var outcome = Judge($"{WrongTargetLine}\n{SuccessLine}");
        Assert.That(outcome.Status, Is.EqualTo(DeploymentStatus.Failed));
        Assert.That(outcome.Summary, Does.Contain("WRONG environment"));
        Assert.That(outcome.Summary, Does.Contain("WRONG-env.crm.dynamics.com"));
    }

    [Test]
    public void Failed_WhenNoTargetAndNoResult()
    {
        var outcome = Judge("Some output without Organization Uri line", "");
        Assert.That(outcome.Status, Is.EqualTo(DeploymentStatus.Failed));
        Assert.That(outcome.Summary, Does.Contain("did not reach the target organization"));
    }

    [Test]
    public void Failed_WhenGenericVerbErrorAndNoSuccessResult()
    {
        var outcome = Judge($"{TargetLine}\nPackageDeployVerb Error: 2 : Message: Solution import failed");
        Assert.That(outcome.Status, Is.EqualTo(DeploymentStatus.Failed));
    }

    [Test]
    public void NeedsReview_WhenTargetedButNoResultLine()
    {
        var outcome = Judge(TargetLine, log: null);
        Assert.That(outcome.Status, Is.EqualTo(DeploymentStatus.NeedsReview));
    }

    [Test]
    public void NeedsReview_WhenSuccessButTargetUnknown()
    {
        var outcome = Judge(SuccessLine, log: null);
        Assert.That(outcome.Status, Is.EqualTo(DeploymentStatus.NeedsReview));
        Assert.That(outcome.Summary, Does.Contain("target organization could not be confirmed"));
    }

    // E4: the old `targetUri.Contains(expected)` check let a shorter expected host pass inside a
    // longer actual host — a deploy to the WRONG org judged as Success. Host comparison catches it.
    [Test]
    public void Failed_WhenExpectedHostIsSubstringOfActualHost()
    {
        var line = "PackageDeployVerb Information: 8 : Message: Deployment Target Organization Uri: " +
                   "https://myenv.crm.dynamics.com/XRMServices/2011/Organization.svc/web";
        var outcome = Judge($"{line}\n{SuccessLine}", url: "env.crm.dynamics.com");
        Assert.That(outcome.Status, Is.EqualTo(DeploymentStatus.Failed));
        Assert.That(outcome.Summary, Does.Contain("WRONG environment"));
    }

    // E11: no result + no target, with no readable Package Deployer log, is "no proof either way"
    // (NeedsReview), not Failed. A readable log that shows nothing stays Failed (see below / line above).
    [Test]
    public void NeedsReview_WhenNoResultNoTargetAndLogUnreadable()
    {
        var outcome = Judge("Some output without an Organization Uri line", log: null);
        Assert.That(outcome.Status, Is.EqualTo(DeploymentStatus.NeedsReview));
        Assert.That(outcome.Summary, Does.Contain("no Package Deployer log"));
    }

    // E4 fail-safe: a target org is reported but the configured URL can't be parsed to a host — we
    // must not silently pass (which could hide a wrong-org deploy); send it for review.
    [Test]
    public void NeedsReview_WhenTargetPresentButExpectedUrlUnparseable()
    {
        var outcome = Judge($"{TargetLine}\n{SuccessLine}", url: "https://bad host");
        Assert.That(outcome.Status, Is.EqualTo(DeploymentStatus.NeedsReview));
        Assert.That(outcome.Summary, Does.Contain("Could not confirm the target organization"));
    }

    // E11 boundary: with the log present (even empty) and nothing in it, keep the Failed verdict.
    [Test]
    public void Failed_WhenNoResultNoTargetButLogWasReadable()
    {
        var outcome = Judge("Some output without an Organization Uri line", log: "");
        Assert.That(outcome.Status, Is.EqualTo(DeploymentStatus.Failed));
        Assert.That(outcome.Summary, Does.Contain("did not reach the target organization"));
    }
}

[TestFixture]
public class DeploymentStatusRulesTests
{
    [TestCase(DeploymentStatus.Queued, true)]
    [TestCase(DeploymentStatus.Merging, true)]
    [TestCase(DeploymentStatus.Converting, true)]
    [TestCase(DeploymentStatus.Deploying, false)]
    [TestCase(DeploymentStatus.Success, false)]
    [TestCase(DeploymentStatus.Failed, false)]
    [TestCase(DeploymentStatus.Cancelled, false)]
    [TestCase(DeploymentStatus.NeedsReview, false)]
    public void CanCancel_OnlyBeforeInstallation(DeploymentStatus status, bool expected) =>
        Assert.That(DeploymentStatusRules.CanCancel(status), Is.EqualTo(expected));

    [TestCase(DeploymentStatus.Success, true)]
    [TestCase(DeploymentStatus.Failed, true)]
    [TestCase(DeploymentStatus.Cancelled, true)]
    [TestCase(DeploymentStatus.NeedsReview, true)]
    [TestCase(DeploymentStatus.Deploying, false)]
    [TestCase(DeploymentStatus.Queued, false)]
    public void IsTerminal(DeploymentStatus status, bool expected) =>
        Assert.That(DeploymentStatusRules.IsTerminal(status), Is.EqualTo(expected));

    [Test]
    public void NeedsReview_IsAppendedLast_SoStoredIntsDoNotShift()
    {
        Assert.That((int)DeploymentStatus.Success, Is.EqualTo(4));
        Assert.That((int)DeploymentStatus.Failed, Is.EqualTo(5));
        Assert.That((int)DeploymentStatus.Cancelled, Is.EqualTo(6));
        Assert.That((int)DeploymentStatus.NeedsReview, Is.EqualTo(7));
    }
}

[TestFixture]
public class PackageTypesTests
{
    [TestCase("Auto", null)]
    [TestCase("", null)]
    [TestCase(null, null)]
    [TestCase("whatever", null)]
    [TestCase("lcs", "LCS")]
    [TestCase("Unified", "Unified")]
    [TestCase(" merged ", "Merged")]
    [TestCase("Other", "Other")]
    public void NormalizeRequested_MapsAutoAndUnknownToDetection(string? requested, string? expected) =>
        Assert.That(PackageTypes.NormalizeRequested(requested), Is.EqualTo(expected));

    [TestCase("Unified", false)]
    [TestCase("LCS", true)]
    [TestCase("Merged", true)]
    [TestCase("Other", true)]
    [TestCase("Auto", true)]
    public void RequiresConversion_EverythingButUnified(string type, bool expected) =>
        Assert.That(PackageTypes.RequiresConversion(type), Is.EqualTo(expected));
}
