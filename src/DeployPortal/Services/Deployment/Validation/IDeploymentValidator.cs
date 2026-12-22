namespace DeployPortal.Services.Deployment.Validation;

/// <summary>
/// Check that runs before <c>pac package deploy</c>, while PAC is bound to the target environment.
/// The outcome after deploy is decided by <see cref="DeploymentOutcomeJudge"/>, not by validators.
/// </summary>
public interface IDeploymentValidator
{
    /// <summary>
    /// Throws InvalidOperationException if the deployment must not start.
    /// <paramref name="ct"/> cancels any pre-deploy waiting (e.g. the FO host busy-wait) on app shutdown.
    /// </summary>
    Task ValidateAsync(DeploymentContext context, Action<string>? onLog = null, CancellationToken ct = default);
}
