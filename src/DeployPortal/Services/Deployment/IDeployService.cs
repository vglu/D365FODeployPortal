using DeployPortal.Services.Deployment.Validation;

namespace DeployPortal.Services.Deployment;

/// <summary>
/// Deploys a Unified package to a Power Platform environment.
/// </summary>
public interface IDeployService
{
    /// <summary>
    /// Binds PAC to the environment (isolated auth profile, exclusive bind window), runs pre-deploy
    /// checks, runs <c>pac package deploy</c> and judges the result.
    /// </summary>
    /// <param name="environment">Target environment (with Service Principal or interactive auth)</param>
    /// <param name="unifiedPackageDir">Directory containing the Unified package (TemplatePackage.dll)</param>
    /// <param name="logFilePath">Path for the Package Deployer log file</param>
    /// <param name="isolatedAuthDir">Unique directory for the PAC auth profile; deleted when done</param>
    /// <param name="onLog">Optional callback for logging messages</param>
    /// <param name="onInstallStarting">
    /// Invoked once, right before the actual <c>pac package deploy</c> starts — i.e. after auth bind
    /// and all pre-deploy checks, which is the real "point of no return". Return <c>true</c> to proceed
    /// or <c>false</c> to abort (e.g. the user cancelled during the auth/bind window). When it returns
    /// <c>false</c> the install is not attempted and the result carries
    /// <see cref="DeploymentStatus.Cancelled"/>. Lets the caller keep the deployment cancellable through
    /// auth and flip it to Deploying only when installation truly begins.
    /// </param>
    /// <param name="onProcessStarted">
    /// Invoked once the pac process has actually launched (<c>Process.Start</c> succeeded). Distinct
    /// from <paramref name="onInstallStarting"/>, which fires just before the launch attempt: a failure
    /// between the two (missing pac binary or zip) means nothing was installed. Lets the caller treat a
    /// later loss of contact as NeedsReview while a pre-launch failure stays Failed.
    /// </param>
    /// <returns>
    /// The verdict after install: Success, Failed, NeedsReview — or Cancelled if
    /// <paramref name="onInstallStarting"/> returned false, with evidence.
    /// </returns>
    /// <exception cref="Exception">
    /// Anything that stops the deployment before installation starts (auth, pre-deploy checks,
    /// missing package files). Installation was not attempted.
    /// </exception>
    /// <param name="ct">
    /// Cancels the pre-install phase (auth bind and pre-deploy checks, including the FO host busy-wait)
    /// on app shutdown. The actual install is never cancelled once it has launched.
    /// </param>
    Task<DeploymentOutcome> DeployPackageAsync(
        Models.Environment environment,
        string unifiedPackageDir,
        string logFilePath,
        string isolatedAuthDir,
        Action<string>? onLog = null,
        Func<Task<bool>>? onInstallStarting = null,
        Action? onProcessStarted = null,
        CancellationToken ct = default);
}
