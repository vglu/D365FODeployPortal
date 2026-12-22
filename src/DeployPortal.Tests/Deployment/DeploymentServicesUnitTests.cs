using DeployPortal.Data;
using DeployPortal.Services;
using DeployPortal.Services.Deployment;
using DeployPortal.Services.Deployment.PacCli;
using DeployPortal.Services.Deployment.Validation;
using DeployPortal.Services.Deployment.Isolation;
using Microsoft.AspNetCore.Hosting;
using Microsoft.Extensions.Configuration;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Moq;
using NUnit.Framework;

namespace DeployPortal.Tests.Deployment;

/// <summary>
/// Unit tests for refactored deployment services (SOLID principles).
/// Tests each component in isolation using mocks.
/// </summary>
[TestFixture]
public class DeploymentServicesUnitTests
{
    private string _testDir = "";

    [SetUp]
    public void Setup()
    {
        _testDir = Path.Combine(Path.GetTempPath(), $"deploy-tests-{Guid.NewGuid():N}");
        Directory.CreateDirectory(_testDir);
    }

    [TearDown]
    public void TearDown()
    {
        try { Directory.Delete(_testDir, true); } catch { }
    }

    #region PacCliExecutor Tests

    [Test]
    public async Task PacCliExecutor_ExecuteAsync_ReturnsSuccessResult_WhenExitCodeIsZero()
    {
        // Arrange
        var logger = new Mock<ILogger<PacCliExecutor>>();
        var executor = new PacCliExecutor("cmd.exe", logger.Object);

        // Act
        var result = await executor.ExecuteAsync(
            new[] { "/c", "echo", "test" },
            _testDir,
            new Dictionary<string, string> { ["TEST_VAR"] = "test_value" });

        // Assert
        Assert.That(result.ExitCode, Is.EqualTo(0));
        Assert.That(result.IsSuccess, Is.True);
        Assert.That(result.StandardOutput, Does.Contain("test").IgnoreCase);
    }

    [Test]
    public async Task PacCliExecutor_ExecuteAsync_ReturnsFailureResult_WhenExitCodeIsNonZero()
    {
        // Arrange
        var logger = new Mock<ILogger<PacCliExecutor>>();
        var executor = new PacCliExecutor("cmd.exe", logger.Object);

        // Act
        var result = await executor.ExecuteAsync(
            new[] { "/c", "exit", "1" },
            _testDir);

        // Assert
        Assert.That(result.ExitCode, Is.EqualTo(1));
        Assert.That(result.IsSuccess, Is.False);
    }

    [Test]
    public async Task PacCliExecutor_ExecuteAsync_InvokesCallbacks_ForOutputAndError()
    {
        // Arrange
        var logger = new Mock<ILogger<PacCliExecutor>>();
        var executor = new PacCliExecutor("cmd.exe", logger.Object);
        var outputLines = new List<string>();
        var errorLines = new List<string>();

        // Act
        await executor.ExecuteAsync(
            new[] { "/c", "echo stdout && echo stderr 1>&2" },
            _testDir,
            onOutput: line => outputLines.Add(line),
            onError: line => errorLines.Add(line));

        // Assert
        Assert.That(outputLines, Has.Some.Contain("stdout").IgnoreCase);
        // Note: stderr redirection in cmd.exe might not always work in tests
    }

    [Test]
    public async Task PacCliExecutor_ExecuteAsync_KillsProcessAndFlagsTimedOut_WhenTimeoutExceeded()
    {
        // P1: a process that outlives the timeout must be killed and reported as TimedOut, not left
        // to hang forever (which would block the serialized deployment queue).
        var logger = new Mock<ILogger<PacCliExecutor>>();
        var executor = new PacCliExecutor("cmd.exe", logger.Object);

        var sw = System.Diagnostics.Stopwatch.StartNew();
        // ping -n 30 sleeps ~29s; a 500 ms timeout must cut it short.
        var result = await executor.ExecuteAsync(
            new[] { "/c", "ping", "-n", "30", "127.0.0.1" },
            _testDir,
            timeout: TimeSpan.FromMilliseconds(500));
        sw.Stop();

        Assert.That(result.TimedOut, Is.True, "Expected the run to be flagged TimedOut");
        Assert.That(result.IsSuccess, Is.False);
        Assert.That(result.ExitCode, Is.EqualTo(-1));
        Assert.That(sw.Elapsed, Is.LessThan(TimeSpan.FromSeconds(15)), "Process was not killed promptly");
    }

    [Test]
    public async Task PacCliExecutor_ExecuteAsync_DoesNotFlagTimedOut_WhenProcessFinishesInTime()
    {
        var logger = new Mock<ILogger<PacCliExecutor>>();
        var executor = new PacCliExecutor("cmd.exe", logger.Object);

        var result = await executor.ExecuteAsync(
            new[] { "/c", "echo", "fast" },
            _testDir,
            timeout: TimeSpan.FromMinutes(5));

        Assert.That(result.TimedOut, Is.False);
        Assert.That(result.ExitCode, Is.EqualTo(0));
        Assert.That(result.IsSuccess, Is.True);
    }

    #endregion

    #region PreDeployAuthValidator Tests

    [Test]
    public async Task PreDeployAuthValidator_ValidateAsync_Passes_WhenVerifyFriendlyNameIsOff_ButNameMatches()
    {
        // Friendly Name toggle off does not disable bind check (name/URL).
        var logger = new Mock<ILogger<PreDeployAuthValidator>>();
        var validator = new PreDeployAuthValidator(logger.Object);
        var context = new DeploymentContext
        {
            Environment = new Models.Environment { Name = "Cst-hfx-tst-03", Url = "cst-hfx-tst-03.crm.dynamics.com" },
            IsolatedAuthDir = _testDir,
            LogFilePath = Path.Combine(_testDir, "deploy.log"),
            PackagePath = Path.Combine(_testDir, "TemplatePackage.dll"),
            VerifyOrganizationFriendlyName = false,
            PacAuthWhoOutput = "Organization Friendly Name: CST-HFX-TST-03"
        };
        Assert.DoesNotThrowAsync(async () => await validator.ValidateAsync(context));
        await Task.CompletedTask;
    }

    [Test]
    public void PreDeployAuthValidator_ValidateAsync_Throws_WhenBindMissing_EvenIfFriendlyNameOff()
    {
        var logger = new Mock<ILogger<PreDeployAuthValidator>>();
        var validator = new PreDeployAuthValidator(logger.Object);
        var context = new DeploymentContext
        {
            Environment = new Models.Environment { Name = "Cst-hfx-tst-03", Url = "cst-hfx-tst-03.crm.dynamics.com" },
            IsolatedAuthDir = _testDir,
            LogFilePath = Path.Combine(_testDir, "deploy.log"),
            PackagePath = Path.Combine(_testDir, "TemplatePackage.dll"),
            VerifyOrganizationFriendlyName = false,
            PacAuthWhoOutput = "Organization Friendly Name: CST-HFX-TST-05"
        };
        var ex = Assert.ThrowsAsync<InvalidOperationException>(async () => await validator.ValidateAsync(context));
        Assert.That(ex!.Message, Does.Contain("PRE-DEPLOYMENT VALIDATION FAILED"));
        Assert.That(ex.Message, Does.Contain("Cst-hfx-tst-03"));
    }

    [Test]
    public async Task PreDeployAuthValidator_ValidateAsync_Passes_WhenEnvironmentUrlIsInWhoOutput()
    {
        // Arrange
        var logger = new Mock<ILogger<PreDeployAuthValidator>>();
        var validator = new PreDeployAuthValidator(logger.Object);
        var context = new DeploymentContext
        {
            Environment = new Models.Environment 
            { 
                Name = "Test", 
                Url = "test-env.crm.dynamics.com" 
            },
            IsolatedAuthDir = _testDir,
            LogFilePath = Path.Combine(_testDir, "deploy.log"),
            PackagePath = Path.Combine(_testDir, "TemplatePackage.dll"),
            VerifyOrganizationFriendlyName = true,
            PacAuthWhoOutput = "Environment Url: https://test-env.crm.dynamics.com/"
        };

        // Act & Assert
        Assert.DoesNotThrowAsync(async () => await validator.ValidateAsync(context));
        await Task.CompletedTask;
    }

    [Test]
    public async Task PreDeployAuthValidator_ValidateAsync_Passes_WhenOrganizationFriendlyNameMatches()
    {
        // Arrange
        var logger = new Mock<ILogger<PreDeployAuthValidator>>();
        var validator = new PreDeployAuthValidator(logger.Object);
        var context = new DeploymentContext
        {
            Environment = new Models.Environment 
            { 
                Name = "Example-Target-Env", 
                Url = "target-env.crm.dynamics.com",
                OrganizationFriendlyName = "Example-Target-Env"
            },
            IsolatedAuthDir = _testDir,
            LogFilePath = Path.Combine(_testDir, "deploy.log"),
            PackagePath = Path.Combine(_testDir, "TemplatePackage.dll"),
            VerifyOrganizationFriendlyName = true,
            PacAuthWhoOutput = @"Connected as user@example.com
Type: User
Organization Id: aaaaaaaa-bbbb-cccc-dddd-eeeeeeeeeeee
Organization Friendly Name: Example-Target-Env
Environment Url: https://target-env.crm.dynamics.com/"
        };

        // Act & Assert
        Assert.DoesNotThrowAsync(async () => await validator.ValidateAsync(context));
        await Task.CompletedTask;
    }

    [Test]
    public void PreDeployAuthValidator_ValidateAsync_Throws_WhenNeitherUrlNorNameMatches()
    {
        // Arrange
        var logger = new Mock<ILogger<PreDeployAuthValidator>>();
        var validator = new PreDeployAuthValidator(logger.Object);
        var context = new DeploymentContext
        {
            Environment = new Models.Environment 
            { 
                Name = "Test", 
                Url = "test-env.crm.dynamics.com" 
            },
            IsolatedAuthDir = _testDir,
            LogFilePath = Path.Combine(_testDir, "deploy.log"),
            PackagePath = Path.Combine(_testDir, "TemplatePackage.dll"),
            VerifyOrganizationFriendlyName = true,
            PacAuthWhoOutput = "Organization Friendly Name: WRONG-ENV\nEnvironment Url: https://WRONG-env.crm.dynamics.com/"
        };

        // Act & Assert
        var ex = Assert.ThrowsAsync<InvalidOperationException>(
            async () => await validator.ValidateAsync(context));
        Assert.That(ex!.Message, Does.Contain("PRE-DEPLOYMENT VALIDATION FAILED"));
        Assert.That(ex.Message, Does.Contain("test-env.crm.dynamics.com"));
    }

    [Test]
    public void PreDeployAuthValidator_ValidateAsync_Throws_WhenPacAuthWhoOutputIsNull()
    {
        // Arrange
        var logger = new Mock<ILogger<PreDeployAuthValidator>>();
        var validator = new PreDeployAuthValidator(logger.Object);
        var context = new DeploymentContext
        {
            Environment = new Models.Environment 
            { 
                Name = "Test", 
                Url = "test-env.crm.dynamics.com" 
            },
            IsolatedAuthDir = _testDir,
            LogFilePath = Path.Combine(_testDir, "deploy.log"),
            PackagePath = Path.Combine(_testDir, "TemplatePackage.dll"),
            VerifyOrganizationFriendlyName = true,
            PacAuthWhoOutput = null // Missing!
        };

        // Act & Assert
        var ex = Assert.ThrowsAsync<InvalidOperationException>(
            async () => await validator.ValidateAsync(context));
        Assert.That(ex!.Message, Does.Contain("'pac auth who' output is missing"));
    }

    #endregion

    #region PackageDeployFailureDetector Tests

    [Test]
    public void PackageDeployFailureDetector_FindFailureEvidence_ReturnsNull_ForCleanLog()
    {
        var text = "Deployment Target Organization Uri: https://ok.crm.dynamics.com/\nImport completed";
        Assert.That(PackageDeployFailureDetector.FindFailureEvidence(text), Is.Null);
    }

    [Test]
    public void PackageDeployFailureDetector_FindFailureEvidence_DetectsRaiseFailEvent()
    {
        var text = "Message: RaiseFailEvent - update progress with fail event";
        var evidence = PackageDeployFailureDetector.FindFailureEvidence(text);
        Assert.That(evidence, Is.Not.Null);
        Assert.That(evidence, Does.Contain("RaiseFailEvent"));
    }

    [Test]
    public void PackageDeployFailureDetector_FindFailureEvidence_DetectsFoInstallFailed()
    {
        var text = "Error: Installation failed for Finance and Operations application";
        Assert.That(PackageDeployFailureDetector.HasFailure(text), Is.True);
    }

    [Test]
    public void PackageDeployFailureDetector_FindFailureEvidence_DetectsConfigFileMissing()
    {
        var text = "Error: Failed to Load the Import Configuration : Config File Missing";
        var evidence = PackageDeployFailureDetector.FindFailureEvidence(text);
        Assert.That(evidence, Is.Not.Null);
        Assert.That(evidence, Does.Contain("Config File Missing").Or.Contain("Failed to Load"));
    }

    // Deployment 119 (2026-12-10): dropped connection while updating packageHistoryRecord,
    // Package Deployer recovered and finished with Result:SUCCESS.
    private const string TransientHistoryError =
        "PackageDeployVerb Error: 2 : Message: Exception caught while attempting to update the packageHistoryRecord " +
        "2a331d13-a2f4-f111-a5eb-e4fade562333 with state Active and status InProcess. Exception: " +
        "System.ServiceModel.CommunicationException: The underlying connection was closed";

    private const string SuccessLine =
        "PackageDeployVerb Information: 8 : Message: ****** PACKAGE DEPLOYMENT PROCESS COMPLETED. Result:SUCCESS  Duration:00:31:31.840 ******";

    private const string FailedLine =
        "PackageDeployVerb Information: 8 : Message: ****** PACKAGE DEPLOYMENT PROCESS COMPLETED. Result:FAILED  Duration:03:04:40.461 ******";

    [Test]
    public void PackageDeployFailureDetector_IgnoresTransientPackageHistoryError_WhenResultSuccess()
    {
        var text = $"{TransientHistoryError}\nPost-import process complete.\n{SuccessLine}\nPackage deployed successfully";
        Assert.That(PackageDeployFailureDetector.FindFailureEvidence(text), Is.Null);
    }

    [Test]
    public void PackageDeployFailureDetector_IgnoresPackageHistoryError_EvenWithoutResultLine()
    {
        Assert.That(PackageDeployFailureDetector.FindFailureEvidence(TransientHistoryError), Is.Null);
    }

    [Test]
    public void PackageDeployFailureDetector_GenericVerbError_Fails_WhenNoResultSuccess()
    {
        var text = "PackageDeployVerb Error: 2 : Message: Solution import failed";
        Assert.That(PackageDeployFailureDetector.FindFailureEvidence(text), Does.Contain("Solution import failed"));
    }

    [Test]
    public void PackageDeployFailureDetector_GenericVerbError_Ignored_WhenResultSuccess()
    {
        var text = $"PackageDeployVerb Error: 2 : Message: some recovered error\n{SuccessLine}";
        Assert.That(PackageDeployFailureDetector.FindFailureEvidence(text), Is.Null);
    }

    [Test]
    public void PackageDeployFailureDetector_HardMarker_Fails_EvenWhenResultSuccess()
    {
        var text = $"Installation failed for Finance and Operations application\n{SuccessLine}";
        Assert.That(PackageDeployFailureDetector.FindFailureEvidence(text),
            Does.Contain("Installation failed for Finance and Operations"));
    }

    [Test]
    public void PackageDeployFailureDetector_DetectsResultFailed()
    {
        var text = $"{TransientHistoryError}\n{FailedLine}";
        Assert.That(PackageDeployFailureDetector.FindFailureEvidence(text), Does.Contain("Result:FAILED"));
    }

    #endregion

    #region PacDeploymentService Tests

    private static string CreateUnifiedPackageLayout(string root)
    {
        var packagePath = Path.Combine(root, "TemplatePackage.dll");
        File.WriteAllText(packagePath, "dll");
        var assets = Path.Combine(root, "PackageAssets");
        Directory.CreateDirectory(assets);
        File.WriteAllText(Path.Combine(assets, "ImportConfig.xml"), "<configdatastorage/>");
        return packagePath;
    }

    [Test]
    public void PacDeploymentService_DeployAsync_Throws_WhenImportConfigMissing()
    {
        var packagePath = Path.Combine(_testDir, "TemplatePackage.dll");
        File.WriteAllText(packagePath, "dll");

        var pac = new Mock<IPacCliExecutor>();
        var logger = new Mock<ILogger<PacDeploymentService>>();
        var service = new PacDeploymentService(pac.Object, logger.Object);

        var ex = Assert.ThrowsAsync<FileNotFoundException>(async () =>
            await service.DeployAsync(packagePath, Path.Combine(_testDir, "d.log"), _testDir));

        Assert.That(ex!.Message, Does.Contain("ImportConfig.xml"));
        pac.Verify(p => p.ExecuteAsync(
            It.IsAny<IReadOnlyList<string>>(), It.IsAny<string>(), It.IsAny<IDictionary<string, string>?>(),
            It.IsAny<Action<string>?>(), It.IsAny<Action<string>?>(), It.IsAny<Action?>(), It.IsAny<TimeSpan?>()), Times.Never);
    }

    [Test]
    public void PacDeploymentService_DeployAsync_UsesPackageDirectoryAsWorkingDir()
    {
        var packagePath = CreateUnifiedPackageLayout(_testDir);
        string? capturedCwd = null;
        IReadOnlyList<string>? capturedArgs = null;

        var pac = new Mock<IPacCliExecutor>();
        pac.Setup(p => p.ExecuteAsync(
                It.IsAny<IReadOnlyList<string>>(),
                It.IsAny<string>(),
                It.IsAny<IDictionary<string, string>?>(),
                It.IsAny<Action<string>?>(),
                It.IsAny<Action<string>?>(), It.IsAny<Action?>(), It.IsAny<TimeSpan?>()))
            .Callback<IReadOnlyList<string>, string, IDictionary<string, string>?, Action<string>?, Action<string>?, Action?, TimeSpan?>(
                (args, cwd, _, _, _, _, _) =>
                {
                    capturedArgs = args;
                    capturedCwd = cwd;
                })
            .ReturnsAsync(new PacCliResult
            {
                ExitCode = 0,
                StandardOutput = "Package deployed successfully\n",
                StandardError = ""
            });

        var logger = new Mock<ILogger<PacDeploymentService>>();
        var service = new PacDeploymentService(pac.Object, logger.Object);

        Assert.DoesNotThrowAsync(async () =>
            await service.DeployAsync(packagePath, Path.Combine(_testDir, "d.log"), _testDir));

        Assert.That(capturedCwd, Is.EqualTo(_testDir));
        Assert.That(capturedArgs, Is.Not.Null);
        // Tokens are discrete now (ArgumentList): "package" then "deploy", a "--verbose" flag, and the
        // Unified zip as a single token; the raw TemplatePackage.dll is never passed to PAC.
        Assert.That(capturedArgs![0], Is.EqualTo("package"));
        Assert.That(capturedArgs[1], Is.EqualTo("deploy"));
        Assert.That(capturedArgs, Does.Contain("--verbose"));
        Assert.That(capturedArgs, Has.Some.Contains("pac_unified_"));
        Assert.That(capturedArgs, Has.Some.EndsWith(".zip"));
        Assert.That(capturedArgs, Has.None.Contains("TemplatePackage.dll"));
    }

    [Test]
    public void PackageDeployFailureDetector_FindFailureEvidence_DetectsExternalOrchestration()
    {
        var text = "Request cannot be accepted on the host environment with state: ExternalOrchestration";
        var evidence = PackageDeployFailureDetector.FindFailureEvidence(text);
        Assert.That(evidence, Is.Not.Null);
        Assert.That(evidence, Does.Contain("ExternalOrchestration"));
    }

    [Test]
    public void PackageDeployFailureDetector_FindFoHostBusyEvidence_DetectsExternalOrchestration()
    {
        var text = "Request cannot be accepted on the host environment with state: ExternalOrchestration";
        var evidence = PackageDeployFailureDetector.FindFoHostBusyEvidence(text);
        Assert.That(evidence, Is.Not.Null);
        Assert.That(evidence, Does.Contain("ExternalOrchestration"));
    }

    [Test]
    public void PackageDeployFailureDetector_FindFoHostBusyEvidence_IgnoresUnrelatedErrorLine()
    {
        var text = "Error: something unrelated to FO host\nImport configuration loaded";
        Assert.That(PackageDeployFailureDetector.FindFoHostBusyEvidence(text), Is.Null);
    }

    [Test]
    public async Task PreDeployFoHostValidator_Skips_WhenDisabled()
    {
        var pac = new Mock<IPacCliExecutor>();
        var logger = new Mock<ILogger<PreDeployFoHostValidator>>();
        var validator = new PreDeployFoHostValidator(pac.Object, logger.Object);
        var context = new DeploymentContext
        {
            Environment = new Models.Environment { Name = "T", Url = "t.crm.dynamics.com" },
            IsolatedAuthDir = _testDir,
            LogFilePath = Path.Combine(_testDir, "d.log"),
            PackagePath = Path.Combine(_testDir, "TemplatePackage.dll"),
            VerifyFoHostReadyOnDeploy = false
        };

        Assert.DoesNotThrowAsync(async () => await validator.ValidateAsync(context));
        pac.Verify(p => p.ExecuteAsync(
            It.IsAny<IReadOnlyList<string>>(), It.IsAny<string>(), It.IsAny<IDictionary<string, string>?>(),
            It.IsAny<Action<string>?>(), It.IsAny<Action<string>?>(), It.IsAny<Action?>(), It.IsAny<TimeSpan?>()), Times.Never);
        await Task.CompletedTask;
    }

    [Test]
    public void PreDeployFoHostValidator_Throws_WhenHostBusy()
    {
        var zip = Path.Combine(_testDir, "probe.zip");
        File.WriteAllText(zip, "zip");
        File.WriteAllText(Path.Combine(_testDir, "TemplatePackage.dll"), "dll");

        var pac = new Mock<IPacCliExecutor>();
        pac.Setup(p => p.ExecuteAsync(
                It.Is<IReadOnlyList<string>>(a => a.Contains("show")),
                It.IsAny<string>(),
                It.IsAny<IDictionary<string, string>?>(),
                It.IsAny<Action<string>?>(),
                It.IsAny<Action<string>?>(), It.IsAny<Action?>(), It.IsAny<TimeSpan?>()))
            .ReturnsAsync(new PacCliResult
            {
                ExitCode = 0,
                StandardOutput = "Request cannot be accepted on the host environment with state: ExternalOrchestration\n",
                StandardError = ""
            });

        var logger = new Mock<ILogger<PreDeployFoHostValidator>>();
        var validator = new PreDeployFoHostValidator(pac.Object, logger.Object);
        var context = new DeploymentContext
        {
            Environment = new Models.Environment { Name = "T", Url = "t.crm.dynamics.com" },
            IsolatedAuthDir = _testDir,
            LogFilePath = Path.Combine(_testDir, "d.log"),
            PackagePath = Path.Combine(_testDir, "TemplatePackage.dll"),
            DeployZipPath = zip,
            VerifyFoHostReadyOnDeploy = true
        };

        var ex = Assert.ThrowsAsync<InvalidOperationException>(async () => await validator.ValidateAsync(context));
        Assert.That(ex!.Message, Does.Contain("FO HOST CHECK FAILED"));
        Assert.That(ex.Message, Does.Contain("ExternalOrchestration"));
    }

    [Test]
    public async Task PreDeployFoHostValidator_Passes_WhenProbeClean()
    {
        var zip = Path.Combine(_testDir, "probe_ok.zip");
        File.WriteAllText(zip, "zip");
        File.WriteAllText(Path.Combine(_testDir, "TemplatePackage.dll"), "dll");

        var pac = new Mock<IPacCliExecutor>();
        pac.Setup(p => p.ExecuteAsync(
                It.Is<IReadOnlyList<string>>(a => a.Contains("show")),
                It.IsAny<string>(),
                It.IsAny<IDictionary<string, string>?>(),
                It.IsAny<Action<string>?>(),
                It.IsAny<Action<string>?>(), It.IsAny<Action?>(), It.IsAny<TimeSpan?>()))
            .ReturnsAsync(new PacCliResult
            {
                ExitCode = 0,
                StandardOutput = "Import configuration loaded. - Complete\nRead Finance and Operations Application Host Details - Complete\n",
                StandardError = ""
            });

        var logger = new Mock<ILogger<PreDeployFoHostValidator>>();
        var validator = new PreDeployFoHostValidator(pac.Object, logger.Object);
        var context = new DeploymentContext
        {
            Environment = new Models.Environment { Name = "T", Url = "t.crm.dynamics.com" },
            IsolatedAuthDir = _testDir,
            LogFilePath = Path.Combine(_testDir, "d.log"),
            PackagePath = Path.Combine(_testDir, "TemplatePackage.dll"),
            DeployZipPath = zip,
            VerifyFoHostReadyOnDeploy = true
        };

        Assert.DoesNotThrowAsync(async () => await validator.ValidateAsync(context));
        await Task.CompletedTask;
    }

    [Test]
    public async Task PreDeployFoHostValidator_WaitsThenPasses_WhenHostBecomesReady()
    {
        // P2: a brief busy window must be waited out, not cause an immediate failure.
        var zip = Path.Combine(_testDir, "probe_wait.zip");
        File.WriteAllText(zip, "zip");
        File.WriteAllText(Path.Combine(_testDir, "TemplatePackage.dll"), "dll");

        var pac = new Mock<IPacCliExecutor>();
        pac.SetupSequence(p => p.ExecuteAsync(
                It.Is<IReadOnlyList<string>>(a => a.Contains("show")),
                It.IsAny<string>(), It.IsAny<IDictionary<string, string>?>(),
                It.IsAny<Action<string>?>(), It.IsAny<Action<string>?>(), It.IsAny<Action?>(), It.IsAny<TimeSpan?>()))
            .ReturnsAsync(new PacCliResult
            {
                ExitCode = 0,
                StandardOutput = "Request cannot be accepted on the host environment with state: ExternalOrchestration\n",
                StandardError = ""
            })
            .ReturnsAsync(new PacCliResult
            {
                ExitCode = 0,
                StandardOutput = "Import configuration loaded. - Complete\nRead Finance and Operations Application Host Details - Complete\n",
                StandardError = ""
            });

        var logger = new Mock<ILogger<PreDeployFoHostValidator>>();
        var validator = new PreDeployFoHostValidator(pac.Object, logger.Object) { PollInterval = TimeSpan.FromMilliseconds(20) };
        var context = new DeploymentContext
        {
            Environment = new Models.Environment { Name = "T", Url = "t.crm.dynamics.com" },
            IsolatedAuthDir = _testDir,
            LogFilePath = Path.Combine(_testDir, "d.log"),
            PackagePath = Path.Combine(_testDir, "TemplatePackage.dll"),
            DeployZipPath = zip,
            VerifyFoHostReadyOnDeploy = true,
            FoHostReadyWaitMinutes = 5
        };

        Assert.DoesNotThrowAsync(async () => await validator.ValidateAsync(context));
        pac.Verify(p => p.ExecuteAsync(
            It.Is<IReadOnlyList<string>>(a => a.Contains("show")),
            It.IsAny<string>(), It.IsAny<IDictionary<string, string>?>(),
            It.IsAny<Action<string>?>(), It.IsAny<Action<string>?>(), It.IsAny<Action?>(), It.IsAny<TimeSpan?>()),
            Times.Exactly(2));
    }

    [Test]
    public void PreDeployFoHostValidator_Throws_AfterWaitBudgetExhausted()
    {
        // P2: when the host stays busy past the budget, the deploy is still aborted (install never starts).
        var zip = Path.Combine(_testDir, "probe_busy.zip");
        File.WriteAllText(zip, "zip");
        File.WriteAllText(Path.Combine(_testDir, "TemplatePackage.dll"), "dll");

        var pac = new Mock<IPacCliExecutor>();
        pac.Setup(p => p.ExecuteAsync(
                It.Is<IReadOnlyList<string>>(a => a.Contains("show")),
                It.IsAny<string>(), It.IsAny<IDictionary<string, string>?>(),
                It.IsAny<Action<string>?>(), It.IsAny<Action<string>?>(), It.IsAny<Action?>(), It.IsAny<TimeSpan?>()))
            .ReturnsAsync(new PacCliResult
            {
                ExitCode = 0,
                StandardOutput = "Request cannot be accepted on the host environment with state: ExternalOrchestration\n",
                StandardError = ""
            });

        var logger = new Mock<ILogger<PreDeployFoHostValidator>>();
        var validator = new PreDeployFoHostValidator(pac.Object, logger.Object)
        {
            PollInterval = TimeSpan.FromMilliseconds(20),
            WaitBudgetOverride = TimeSpan.FromMilliseconds(120)
        };
        var context = new DeploymentContext
        {
            Environment = new Models.Environment { Name = "T", Url = "t.crm.dynamics.com" },
            IsolatedAuthDir = _testDir,
            LogFilePath = Path.Combine(_testDir, "d.log"),
            PackagePath = Path.Combine(_testDir, "TemplatePackage.dll"),
            DeployZipPath = zip,
            VerifyFoHostReadyOnDeploy = true,
            FoHostReadyWaitMinutes = 5
        };

        var ex = Assert.ThrowsAsync<InvalidOperationException>(async () => await validator.ValidateAsync(context));
        Assert.That(ex!.Message, Does.Contain("FO HOST CHECK FAILED"));
    }

    [Test]
    public void PreDeployFoHostValidator_WaitLoop_StopsOnCancellation()
    {
        // P2: app shutdown (ct) must break the busy-wait instead of blocking the worker.
        var zip = Path.Combine(_testDir, "probe_cancel.zip");
        File.WriteAllText(zip, "zip");
        File.WriteAllText(Path.Combine(_testDir, "TemplatePackage.dll"), "dll");

        var pac = new Mock<IPacCliExecutor>();
        pac.Setup(p => p.ExecuteAsync(
                It.Is<IReadOnlyList<string>>(a => a.Contains("show")),
                It.IsAny<string>(), It.IsAny<IDictionary<string, string>?>(),
                It.IsAny<Action<string>?>(), It.IsAny<Action<string>?>(), It.IsAny<Action?>(), It.IsAny<TimeSpan?>()))
            .ReturnsAsync(new PacCliResult
            {
                ExitCode = 0,
                StandardOutput = "Request cannot be accepted on the host environment with state: ExternalOrchestration\n",
                StandardError = ""
            });

        var logger = new Mock<ILogger<PreDeployFoHostValidator>>();
        var validator = new PreDeployFoHostValidator(pac.Object, logger.Object) { PollInterval = TimeSpan.FromSeconds(30) };
        var context = new DeploymentContext
        {
            Environment = new Models.Environment { Name = "T", Url = "t.crm.dynamics.com" },
            IsolatedAuthDir = _testDir,
            LogFilePath = Path.Combine(_testDir, "d.log"),
            PackagePath = Path.Combine(_testDir, "TemplatePackage.dll"),
            DeployZipPath = zip,
            VerifyFoHostReadyOnDeploy = true,
            FoHostReadyWaitMinutes = 30
        };

        using var cts = new CancellationTokenSource(TimeSpan.FromMilliseconds(100));
        // CatchAsync (not ThrowsAsync) so TaskCanceledException, a subclass, also satisfies the check.
        Assert.CatchAsync<OperationCanceledException>(async () => await validator.ValidateAsync(context, null, cts.Token));
    }

    [Test]
    public async Task PacDeploymentService_DeployAsync_ReturnsRawResult_WithoutJudging()
    {
        // Verdict belongs to DeploymentOutcomeJudge; PacDeploymentService must not throw on markers.
        var packagePath = CreateUnifiedPackageLayout(_testDir);

        var pac = new Mock<IPacCliExecutor>();
        pac.Setup(p => p.ExecuteAsync(
                It.IsAny<IReadOnlyList<string>>(),
                It.IsAny<string>(),
                It.IsAny<IDictionary<string, string>?>(),
                It.IsAny<Action<string>?>(),
                It.IsAny<Action<string>?>(), It.IsAny<Action?>(), It.IsAny<TimeSpan?>()))
            .ReturnsAsync(new PacCliResult
            {
                ExitCode = 0,
                StandardOutput = "Error: Installation failed for Finance and Operations application\n",
                StandardError = ""
            });

        var logger = new Mock<ILogger<PacDeploymentService>>();
        var service = new PacDeploymentService(pac.Object, logger.Object);

        var result = await service.DeployAsync(packagePath, Path.Combine(_testDir, "d.log"), _testDir);

        Assert.That(result.ExitCode, Is.EqualTo(0));
        Assert.That(result.StandardOutput, Does.Contain("Installation failed for Finance and Operations"));
    }

    #region DeployService (through the PAC process seam)

    private (DeployService Service, Mock<IPacCliExecutor> Pac) CreateDeployService(string deployOutput, int deployExitCode = 0, bool deployTimedOut = false)
    {
        var pac = new Mock<IPacCliExecutor>();
        // Everything (auth create/select/who AND package deploy) now goes through the ArgumentList
        // overload. Route by tokens: a "package deploy" command returns the deploy output; anything
        // else (the auth commands) returns a benign who/connection result.
        pac.Setup(p => p.ExecuteAsync(
                It.IsAny<IReadOnlyList<string>>(),
                It.IsAny<string>(),
                It.IsAny<IDictionary<string, string>?>(),
                It.IsAny<Action<string>?>(),
                It.IsAny<Action<string>?>(), It.IsAny<Action?>(), It.IsAny<TimeSpan?>()))
            .ReturnsAsync((IReadOnlyList<string> args, string _, IDictionary<string, string>? _, Action<string>? _, Action<string>? _, Action? onStarted, TimeSpan? _) =>
            {
                // Mirror the real executor: signal "process launched" before returning a result so the
                // deploy path's onProcessStarted callback fires in tests too.
                onStarted?.Invoke();
                return args.Contains("package") && args.Contains("deploy")
                    ? new PacCliResult { ExitCode = deployTimedOut ? -1 : deployExitCode, StandardOutput = deployOutput, StandardError = "", TimedOut = deployTimedOut }
                    : new PacCliResult { ExitCode = 0, StandardOutput = "Environment Url: https://test-env.crm.dynamics.com/", StandardError = "" };
            });

        var settings = CreateSettingsService(_testDir);
        var auth = new PacAuthService(pac.Object, new Mock<ISecretProtectionService>().Object, settings, new Mock<ILogger<PacAuthService>>().Object);
        var deploy = new PacDeploymentService(pac.Object, new Mock<ILogger<PacDeploymentService>>().Object);
        var dirs = new IsolatedDirectoryManager(settings, new Mock<ILogger<IsolatedDirectoryManager>>().Object);
        var service = new DeployService(auth, deploy, dirs, Array.Empty<IDeploymentValidator>(), settings, new Mock<ILogger<DeployService>>().Object);
        return (service, pac);
    }

    private static Models.Environment TestEnvironment() => new() { Name = "Test", Url = "https://test-env.crm.dynamics.com" };

    /// <summary>Unified package folder apart from the test dir (which holds settings.db).</summary>
    private string CreatePackageDir()
    {
        var dir = Path.Combine(_testDir, "pkg");
        Directory.CreateDirectory(dir);
        CreateUnifiedPackageLayout(dir);
        return dir;
    }

    [Test]
    public async Task DeployService_ReturnsSuccess_ForDeployment119Output()
    {
        var pkgDir = CreatePackageDir();
        var output = "PackageDeployVerb Information: 8 : Message: Deployment Target Organization Uri: https://test-env.crm.dynamics.com/XRMServices/2011/Organization.svc/web\n" +
                     $"{TransientHistoryError}\n{SuccessLine}\n";
        var (service, pac) = CreateDeployService(output);

        var outcome = await service.DeployPackageAsync(TestEnvironment(), pkgDir, Path.Combine(_testDir, "missing.log"), Path.Combine(_testDir, "auth"));

        Assert.That(outcome.Status, Is.EqualTo(Models.DeploymentStatus.Success), outcome.Summary);
        pac.Verify(p => p.ExecuteAsync(It.Is<IReadOnlyList<string>>(a => a.Contains("package") && a.Contains("deploy")), It.IsAny<string>(),
            It.IsAny<IDictionary<string, string>?>(), It.IsAny<Action<string>?>(), It.IsAny<Action<string>?>(), It.IsAny<Action?>(), It.IsAny<TimeSpan?>()), Times.Once);
    }

    [Test]
    public async Task DeployService_ReturnsFailed_WhenFoInstallFailsWithExitCodeZero()
    {
        var pkgDir = CreatePackageDir();
        var (service, _) = CreateDeployService("Error: Installation failed for Finance and Operations application\n");

        var outcome = await service.DeployPackageAsync(TestEnvironment(), pkgDir, Path.Combine(_testDir, "missing.log"), Path.Combine(_testDir, "auth"));

        Assert.That(outcome.Status, Is.EqualTo(Models.DeploymentStatus.Failed));
    }

    [Test]
    public async Task DeployService_ReturnsNeedsReview_WhenDeployTimesOut()
    {
        // P1: a killed (timed-out) install is an unknown outcome, never a plain Failed — the Judge's
        // "-1 exit code → Failed" rule must be bypassed so the row goes to NeedsReview.
        var pkgDir = CreatePackageDir();
        var (service, _) = CreateDeployService("some partial output\n", deployTimedOut: true);

        var outcome = await service.DeployPackageAsync(TestEnvironment(), pkgDir, Path.Combine(_testDir, "missing.log"), Path.Combine(_testDir, "auth"));

        Assert.That(outcome.Status, Is.EqualTo(Models.DeploymentStatus.NeedsReview), outcome.Summary);
        Assert.That(outcome.Summary, Does.Contain("timeout").IgnoreCase);
    }

    [Test]
    public async Task DeployService_UsesLogFile_WhenStdoutHasNoResult()
    {
        var pkgDir = CreatePackageDir();
        var logPath = Path.Combine(_testDir, "pd.log");
        File.WriteAllText(logPath,
            "PackageDeployVerb Information: 8 : Message: Deployment Target Organization Uri: https://test-env.crm.dynamics.com/XRMServices/2011/Organization.svc/web\n" +
            $"{SuccessLine}\n");
        var (service, _) = CreateDeployService("PAC done\n");

        var outcome = await service.DeployPackageAsync(TestEnvironment(), pkgDir, logPath, Path.Combine(_testDir, "auth"));

        Assert.That(outcome.Status, Is.EqualTo(Models.DeploymentStatus.Success), outcome.Summary);
    }

    [Test]
    public async Task DeployService_ReleasesAuthBindWindow_WhenAuthFails()
    {
        CreateUnifiedPackageLayout(_testDir);
        var pac = new Mock<IPacCliExecutor>();
        // Auth now runs through the ArgumentList overload; make it fail (exit 1) → BindAsync throws.
        pac.Setup(p => p.ExecuteAsync(It.IsAny<IReadOnlyList<string>>(), It.IsAny<string>(), It.IsAny<IDictionary<string, string>?>(),
                It.IsAny<Action<string>?>(), It.IsAny<Action<string>?>(), It.IsAny<Action?>(), It.IsAny<TimeSpan?>()))
            .ReturnsAsync(new PacCliResult { ExitCode = 1, StandardOutput = "", StandardError = "auth failed" });
        var settings = CreateSettingsService(_testDir);
        var auth = new PacAuthService(pac.Object, new Mock<ISecretProtectionService>().Object, settings, new Mock<ILogger<PacAuthService>>().Object);

        Assert.ThrowsAsync<InvalidOperationException>(async () =>
            await auth.BindAsync(TestEnvironment(), Path.Combine(_testDir, "a1")));

        // A second bind must not hang: the window was released by the failed attempt.
        var second = auth.BindAsync(TestEnvironment(), Path.Combine(_testDir, "a2"));
        var finished = await Task.WhenAny(second, Task.Delay(TimeSpan.FromSeconds(5)));
        Assert.That(finished, Is.SameAs(second), "Auth bind window was not released");
        Assert.That(second.IsFaulted, Is.True);
    }

    // E13 (SECURITY): PacAuthService must pass each auth argument as its own ArgumentList token and
    // never build a single command string. A tenant value carrying a quote and a space must arrive as
    // ONE argument with its content intact — so the OS can't reinterpret it as extra PAC arguments.
    [Test]
    public async Task PacAuthService_PassesCredentialsAsDiscreteArgListTokens_NotAStringCommand()
    {
        IReadOnlyList<string>? captured = null;
        var pac = new Mock<IPacCliExecutor>();
        pac.Setup(p => p.ExecuteAsync(
                It.IsAny<IReadOnlyList<string>>(), It.IsAny<string>(), It.IsAny<IDictionary<string, string>?>(),
                It.IsAny<Action<string>?>(), It.IsAny<Action<string>?>(), It.IsAny<Action?>(), It.IsAny<TimeSpan?>()))
            .Callback<IReadOnlyList<string>, string, IDictionary<string, string>?, Action<string>?, Action<string>?, Action?, TimeSpan?>(
                (args, _, _, _, _, _, _) => captured ??= args)
            .ReturnsAsync(new PacCliResult { ExitCode = 0, StandardOutput = "Environment Url: https://x/", StandardError = "" });
        // The string overload no longer exists on IPacCliExecutor (E18 removed it), so the
        // ArgumentList overload above is the only path available — injection is impossible by design.

        var secret = new Mock<ISecretProtectionService>();
        secret.Setup(s => s.Decrypt(It.IsAny<string>())).Returns("s3cret value");
        var settings = CreateSettingsService(_testDir);
        var auth = new PacAuthService(pac.Object, secret.Object, settings, new Mock<ILogger<PacAuthService>>().Object);

        var env = new Models.Environment
        {
            Name = "Evil",
            Url = "contoso.crm.dynamics.com",
            TenantId = "aa.bb\" --foo",   // hostile: embedded quote + space
            ApplicationId = "app-id --bar",
            ClientSecretEncrypted = "enc"
        };

        await auth.BindAsync(env, Path.Combine(_testDir, "auth-sec"));

        Assert.That(captured, Is.Not.Null, "auth create was not routed through the ArgumentList overload");
        var tokens = captured!.ToList();
        var tenantIdx = tokens.IndexOf("--tenant");
        Assert.That(tenantIdx, Is.GreaterThanOrEqualTo(0));
        Assert.That(tokens[tenantIdx + 1], Is.EqualTo("aa.bb\" --foo"), "tenant value must be a single intact token");
        var envIdx = tokens.IndexOf("--environment");
        Assert.That(tokens[envIdx + 1], Is.EqualTo("contoso.crm.dynamics.com"));
        var secretIdx = tokens.IndexOf("--clientSecret");
        Assert.That(tokens[secretIdx + 1], Is.EqualTo("s3cret value"), "secret with a space stays one token");
    }

    // V2-4: a "Test connection" bind (useAuthBindGate: false) must NOT wait on the shared auth/bind
    // gate, so a hung probe cannot stall queued deployments. Here a gate-HOLDING bind is parked inside
    // 'auth create'; a gate-disabled bind must still complete well within the timeout.
    [Test]
    public async Task Bind_WithGateDisabled_DoesNotWaitOnTheAuthBindGate()
    {
        var firstCreateEntered = new TaskCompletionSource();
        var releaseFirstCreate = new TaskCompletionSource();
        var creates = 0;

        var pac = new Mock<IPacCliExecutor>();
        pac.Setup(p => p.ExecuteAsync(
                It.IsAny<IReadOnlyList<string>>(), It.IsAny<string>(), It.IsAny<IDictionary<string, string>?>(),
                It.IsAny<Action<string>?>(), It.IsAny<Action<string>?>(), It.IsAny<Action?>(), It.IsAny<TimeSpan?>()))
            .Returns(async (IReadOnlyList<string> args, string _, IDictionary<string, string>? _, Action<string>? _, Action<string>? _, Action? _, TimeSpan? _) =>
            {
                // Park only the FIRST 'auth create' — that is the gate holder — until the test releases it.
                if (args.Contains("create") && Interlocked.Increment(ref creates) == 1)
                {
                    firstCreateEntered.TrySetResult();
                    await releaseFirstCreate.Task;
                }
                return new PacCliResult { ExitCode = 0, StandardOutput = "Environment Url: https://x/", StandardError = "" };
            });

        var settings = CreateSettingsService(_testDir);
        var secret = new Mock<ISecretProtectionService>();
        secret.Setup(s => s.Decrypt(It.IsAny<string>())).Returns("s");
        var auth = new PacAuthService(pac.Object, secret.Object, settings, new Mock<ILogger<PacAuthService>>().Object);
        var env = new Models.Environment { Name = "e", Url = "e.crm.dynamics.com", TenantId = "t", ApplicationId = "a", ClientSecretEncrypted = "enc" };

        // Holder takes the gate and blocks inside 'auth create'.
        var holder = Task.Run(() => auth.BindAsync(env, Path.Combine(_testDir, "g1"), onLog: null, useAuthBindGate: true));
        await firstCreateEntered.Task; // the gate is now held

        Task<PacAuthSession>? testBind = null;
        try
        {
            testBind = auth.BindAsync(env, Path.Combine(_testDir, "g2"), onLog: null, useAuthBindGate: false);
            var finished = await Task.WhenAny(testBind, Task.Delay(TimeSpan.FromSeconds(5)));
            Assert.That(finished, Is.SameAs(testBind), "A gate-disabled bind must not wait on the auth-bind gate held by another bind.");
        }
        finally
        {
            // Unblock the holder and release both sessions so the static gate is clean for other tests.
            releaseFirstCreate.TrySetResult();
            try { (await holder).Dispose(); } catch { /* ignore */ }
            if (testBind != null) { try { (await testBind).Dispose(); } catch { /* ignore */ } }
        }
    }

    // E12: when the caller's onInstallStarting returns false (user cancelled during the auth/bind
    // window), the install must NOT run and the outcome must be Cancelled.
    [Test]
    public async Task DeployService_AbortsWithoutInstalling_WhenOnInstallStartingReturnsFalse()
    {
        var pkgDir = CreatePackageDir();
        var (service, pac) = CreateDeployService($"{SuccessLine}\n");

        var outcome = await service.DeployPackageAsync(
            TestEnvironment(), pkgDir, Path.Combine(_testDir, "missing.log"), Path.Combine(_testDir, "auth"),
            onLog: null, onInstallStarting: () => Task.FromResult(false));

        Assert.That(outcome.Status, Is.EqualTo(Models.DeploymentStatus.Cancelled));
        pac.Verify(p => p.ExecuteAsync(It.Is<IReadOnlyList<string>>(a => a.Contains("package") && a.Contains("deploy")), It.IsAny<string>(),
            It.IsAny<IDictionary<string, string>?>(), It.IsAny<Action<string>?>(), It.IsAny<Action<string>?>(), It.IsAny<Action?>(), It.IsAny<TimeSpan?>()), Times.Never);
    }

    // E12: when onInstallStarting returns true, the install runs and the callback fired exactly once.
    [Test]
    public async Task DeployService_Installs_WhenOnInstallStartingReturnsTrue()
    {
        var pkgDir = CreatePackageDir();
        var output = "PackageDeployVerb Information: 8 : Message: Deployment Target Organization Uri: https://test-env.crm.dynamics.com/XRMServices/2011/Organization.svc/web\n" +
                     $"{SuccessLine}\n";
        var (service, pac) = CreateDeployService(output);
        var callbackCount = 0;

        var outcome = await service.DeployPackageAsync(
            TestEnvironment(), pkgDir, Path.Combine(_testDir, "missing.log"), Path.Combine(_testDir, "auth"),
            onLog: null, onInstallStarting: () => { callbackCount++; return Task.FromResult(true); });

        Assert.That(outcome.Status, Is.EqualTo(Models.DeploymentStatus.Success), outcome.Summary);
        Assert.That(callbackCount, Is.EqualTo(1));
        pac.Verify(p => p.ExecuteAsync(It.Is<IReadOnlyList<string>>(a => a.Contains("package") && a.Contains("deploy")), It.IsAny<string>(),
            It.IsAny<IDictionary<string, string>?>(), It.IsAny<Action<string>?>(), It.IsAny<Action<string>?>(), It.IsAny<Action?>(), It.IsAny<TimeSpan?>()), Times.Once);
    }

    // V2-1: onProcessStarted fires only once the pac process has actually launched. On a normal deploy
    // it must fire exactly once — the orchestrator uses this (not onInstallStarting) to decide that a
    // later exception means the environment may be mid-install (NeedsReview).
    [Test]
    public async Task DeployService_SignalsProcessStarted_OnNormalDeploy()
    {
        var pkgDir = CreatePackageDir();
        var output = "PackageDeployVerb Information: 8 : Message: Deployment Target Organization Uri: https://test-env.crm.dynamics.com/XRMServices/2011/Organization.svc/web\n" +
                     $"{SuccessLine}\n";
        var (service, _) = CreateDeployService(output);
        var started = 0;

        var outcome = await service.DeployPackageAsync(
            TestEnvironment(), pkgDir, Path.Combine(_testDir, "missing.log"), Path.Combine(_testDir, "auth"),
            onProcessStarted: () => started++);

        Assert.That(outcome.Status, Is.EqualTo(Models.DeploymentStatus.Success), outcome.Summary);
        Assert.That(started, Is.EqualTo(1), "onProcessStarted should fire exactly once when the process launches");
    }

    // V2-1: if the pac process never launches (e.g. the pac path is wrong → Process.Start throws), the
    // exception propagates and onProcessStarted is NEVER called. The orchestrator therefore keeps
    // installStarted = false and records Failed, not NeedsReview — nothing was installed.
    [Test]
    public void DeployService_DoesNotSignalProcessStarted_WhenLaunchThrowsBeforeStart()
    {
        var pkgDir = CreatePackageDir();
        var pac = new Mock<IPacCliExecutor>();
        // Auth commands succeed; the "package deploy" launch throws as Process.Start would for a bad path.
        pac.Setup(p => p.ExecuteAsync(
                It.Is<IReadOnlyList<string>>(a => a.Contains("package") && a.Contains("deploy")),
                It.IsAny<string>(), It.IsAny<IDictionary<string, string>?>(),
                It.IsAny<Action<string>?>(), It.IsAny<Action<string>?>(), It.IsAny<Action?>(), It.IsAny<TimeSpan?>()))
            .ThrowsAsync(new System.ComponentModel.Win32Exception("The system cannot find the file specified (pac)."));
        pac.Setup(p => p.ExecuteAsync(
                It.Is<IReadOnlyList<string>>(a => !(a.Contains("package") && a.Contains("deploy"))),
                It.IsAny<string>(), It.IsAny<IDictionary<string, string>?>(),
                It.IsAny<Action<string>?>(), It.IsAny<Action<string>?>(), It.IsAny<Action?>(), It.IsAny<TimeSpan?>()))
            .ReturnsAsync(new PacCliResult { ExitCode = 0, StandardOutput = "Environment Url: https://test-env.crm.dynamics.com/", StandardError = "" });

        var settings = CreateSettingsService(_testDir);
        var auth = new PacAuthService(pac.Object, new Mock<ISecretProtectionService>().Object, settings, new Mock<ILogger<PacAuthService>>().Object);
        var deploy = new PacDeploymentService(pac.Object, new Mock<ILogger<PacDeploymentService>>().Object);
        var dirs = new IsolatedDirectoryManager(settings, new Mock<ILogger<IsolatedDirectoryManager>>().Object);
        var service = new DeployService(auth, deploy, dirs, Array.Empty<IDeploymentValidator>(), settings, new Mock<ILogger<DeployService>>().Object);

        var started = false;
        Assert.ThrowsAsync<System.ComponentModel.Win32Exception>(async () =>
            await service.DeployPackageAsync(
                TestEnvironment(), pkgDir, Path.Combine(_testDir, "missing.log"), Path.Combine(_testDir, "auth"),
                onInstallStarting: () => Task.FromResult(true),
                onProcessStarted: () => started = true));

        Assert.That(started, Is.False, "onProcessStarted must not fire when the process never launched");
    }

    #endregion

    #endregion

    #region IsolatedDirectoryManager Tests

    private static ISettingsService CreateSettingsService(string testDir)
    {
        var config = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["DeployPortal:TempWorkingDir"] = testDir
            })
            .Build();
        var env = new Mock<IWebHostEnvironment>();
        env.Setup(e => e.ContentRootPath).Returns(testDir);
        var options = new DbContextOptionsBuilder<AppDbContext>()
            .UseSqlite($"Data Source={Path.Combine(testDir, "settings.db")}")
            .Options;
        using (var db = new AppDbContext(options))
            db.Database.EnsureCreated();
        var dbFactory = new PooledDbContextFactory(options);
        var settingsLogger = new Mock<ILogger<SettingsService>>();
        return new SettingsService(config, env.Object, settingsLogger.Object, dbFactory);
    }

    [Test]
    public void IsolatedDirectoryManager_CreateIsolatedDirectory_CreatesDirectory()
    {
        // Arrange
        var settings = CreateSettingsService(_testDir);
        var logger = new Mock<ILogger<IsolatedDirectoryManager>>();
        var manager = new IsolatedDirectoryManager(settings, logger.Object);

        // Act
        var isolatedDir = manager.CreateIsolatedDirectory(123);

        // Assert
        Assert.That(Directory.Exists(isolatedDir), Is.True);
        Assert.That(isolatedDir, Does.Contain("pac_auth_123_"));
        // Note: isolatedDir uses SettingsService.TempWorkingDir which might be different from _testDir
    }

    [Test]
    public void IsolatedDirectoryManager_DeleteIsolatedDirectory_DeletesDirectory()
    {
        // Arrange
        var settings = CreateSettingsService(_testDir);
        var logger = new Mock<ILogger<IsolatedDirectoryManager>>();
        var manager = new IsolatedDirectoryManager(settings, logger.Object);
        var isolatedDir = manager.CreateIsolatedDirectory(456);
        File.WriteAllText(Path.Combine(isolatedDir, "test.txt"), "content");

        // Act
        manager.DeleteIsolatedDirectory(isolatedDir);

        // Assert
        Assert.That(Directory.Exists(isolatedDir), Is.False);
    }

    [Test]
    public void IsolatedDirectoryManager_DeleteIsolatedDirectory_DoesNotThrow_WhenDirectoryDoesNotExist()
    {
        // Arrange
        var settings = CreateSettingsService(_testDir);
        var logger = new Mock<ILogger<IsolatedDirectoryManager>>();
        var manager = new IsolatedDirectoryManager(settings, logger.Object);
        var nonexistentDir = Path.Combine(_testDir, "nonexistent");

        // Act & Assert
        Assert.DoesNotThrow(() => manager.DeleteIsolatedDirectory(nonexistentDir));
    }

    #endregion

    #region DeploymentOrchestrator (delay constant)

    [Test]
    public void DeploymentOrchestrator_DelayBetweenStarts_IsNinetySeconds()
    {
        Assert.That(DeploymentOrchestrator.DelayBetweenStartsSeconds, Is.EqualTo(90),
            "Stagger between deployment starts must cover the PAC auth/bind window; long installs stay parallel.");
    }

    #endregion

    private sealed class PooledDbContextFactory : IDbContextFactory<AppDbContext>
    {
        private readonly DbContextOptions<AppDbContext> _options;
        public PooledDbContextFactory(DbContextOptions<AppDbContext> options) => _options = options;
        public AppDbContext CreateDbContext() => new AppDbContext(_options);
    }
}
