namespace DeployPortal.Services.Deployment.PacCli;

/// <summary>
/// Binds PAC CLI to a Power Platform environment.
/// </summary>
public interface IPacAuthService
{
    /// <summary>
    /// Takes the process-wide exclusive auth/bind window, authenticates (Service Principal if the
    /// environment has one, otherwise device code), selects the environment's profile and reads
    /// <c>pac auth who</c>.
    /// <para>
    /// The window stays held until the session is released: run pre-deploy probes while holding it,
    /// then call <see cref="PacAuthSession.ReleaseForDeployAsync"/> (re-selects the profile, then
    /// releases) so a long <c>package deploy</c> can run in parallel with other deployments.
    /// Disposing without releasing just frees the window.
    /// </para>
    /// </summary>
    /// <param name="useAuthBindGate">
    /// When true (deployments), take the process-wide exclusive auth/bind window. Pass false for a UI
    /// "Test connection", which runs in its own isolated auth directory and unique profile: it then
    /// cannot block queued deployments by holding the gate while a probe against an unreachable URL
    /// hangs (V2-4). The isolation is the same one that already lets deployments run in parallel once
    /// the gate is released.
    /// </param>
    /// <exception cref="InvalidOperationException">Authentication or <c>auth who</c> failed.</exception>
    Task<PacAuthSession> BindAsync(
        Models.Environment environment,
        string isolatedAuthDir,
        Action<string>? onLog = null,
        bool useAuthBindGate = true);
}

/// <summary>
/// PAC bound to one environment while holding the exclusive auth/bind window.
/// </summary>
public sealed class PacAuthSession : IDisposable
{
    private readonly Func<Task> _reselectProfile;
    private readonly IDisposable _gate;

    internal PacAuthSession(string whoOutput, Func<Task> reselectProfile, IDisposable gate)
    {
        WhoOutput = whoOutput;
        _reselectProfile = reselectProfile;
        _gate = gate;
    }

    /// <summary>Raw <c>pac auth who</c> output for the bound profile.</summary>
    public string WhoOutput { get; }

    /// <summary>Re-selects the bound profile, then releases the exclusive window.</summary>
    public async Task ReleaseForDeployAsync()
    {
        try
        {
            await _reselectProfile();
        }
        finally
        {
            _gate.Dispose();
        }
    }

    public void Dispose() => _gate.Dispose();
}
