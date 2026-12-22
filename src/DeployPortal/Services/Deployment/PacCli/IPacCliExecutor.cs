namespace DeployPortal.Services.Deployment.PacCli;

/// <summary>
/// Result of PAC CLI command execution.
/// </summary>
public record PacCliResult
{
    public required int ExitCode { get; init; }
    public required string StandardOutput { get; init; }
    public required string StandardError { get; init; }

    /// <summary>
    /// True when the process did not finish within the caller-supplied timeout and was killed.
    /// The exit code is then not a real exit code (set to -1) and the outcome is unknown: the
    /// install may still be running on the environment, so callers treat this as NeedsReview,
    /// never as a plain Failed.
    /// </summary>
    public bool TimedOut { get; init; }

    public bool IsSuccess => ExitCode == 0 && !TimedOut;
}

/// <summary>
/// Abstraction over Process execution for PAC CLI commands.
/// Enables testability and mocking.
/// </summary>
public interface IPacCliExecutor
{
    /// <summary>
    /// Executes a PAC CLI command, passing each argument as a separate token via
    /// <see cref="System.Diagnostics.ProcessStartInfo.ArgumentList"/>. The OS receives the tokens
    /// verbatim, so spaces/quotes in a value can never be reinterpreted as extra arguments
    /// (argument-injection safe — E13/E18). This is the only execution path; there is deliberately
    /// no single-command-string overload.
    /// </summary>
    /// <param name="arguments">PAC CLI argument tokens (e.g., ["auth", "who"])</param>
    /// <param name="workingDirectory">Working directory for the process</param>
    /// <param name="environmentVariables">Custom environment variables (e.g., PAC_AUTH_PROFILE_DIRECTORY)</param>
    /// <param name="onOutput">Optional callback for real-time stdout</param>
    /// <param name="onError">Optional callback for real-time stderr</param>
    /// <param name="onProcessStarted">
    /// Optional callback invoked exactly once immediately after the OS process has actually been
    /// launched (<c>Process.Start</c> succeeded). Lets a caller distinguish "the pac process never
    /// ran" (e.g. the pac path is wrong → Win32Exception) from "it ran and then something went
    /// wrong". Not called if the process fails to start.
    /// </param>
    /// <param name="timeout">
    /// Optional wall-clock limit. When set to a positive value and the process has not exited by
    /// then, its whole process tree is killed and the result is marked <see cref="PacCliResult.TimedOut"/>.
    /// Null or non-positive means wait indefinitely (the historical behaviour). Only the long
    /// <c>pac package deploy</c> passes a timeout; short/interactive commands (auth create/who,
    /// device-code sign-in, package show) are left unbounded on purpose.
    /// </param>
    /// <returns>Command execution result</returns>
    Task<PacCliResult> ExecuteAsync(
        IReadOnlyList<string> arguments,
        string workingDirectory,
        IDictionary<string, string>? environmentVariables = null,
        Action<string>? onOutput = null,
        Action<string>? onError = null,
        Action? onProcessStarted = null,
        TimeSpan? timeout = null);
}
