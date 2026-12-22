using DeployPortal.Data;
using DeployPortal.Models.Api;
using DeployPortal.Services.Deployment.PacCli;
using DeployPortal.Services.Deployment.Isolation;
using Microsoft.EntityFrameworkCore;

namespace DeployPortal.Services;

public class EnvironmentService
{
    private readonly IDbContextFactory<AppDbContext> _dbFactory;
    private readonly ISecretProtectionService _secretService;
    private readonly IPacAuthService _pacAuthService;
    private readonly IIsolatedDirectoryManager _directoryManager;
    private readonly ILogger<EnvironmentService> _logger;

    public EnvironmentService(
        IDbContextFactory<AppDbContext> dbFactory,
        ISecretProtectionService secretService,
        IPacAuthService pacAuthService,
        IIsolatedDirectoryManager directoryManager,
        ILogger<EnvironmentService> logger)
    {
        _dbFactory = dbFactory;
        _secretService = secretService;
        _pacAuthService = pacAuthService ?? throw new ArgumentNullException(nameof(pacAuthService));
        _directoryManager = directoryManager ?? throw new ArgumentNullException(nameof(directoryManager));
        _logger = logger;
    }

    public async Task<List<Models.Environment>> GetAllAsync()
    {
        await using var db = await _dbFactory.CreateDbContextAsync();
        return await db.Environments.OrderBy(e => e.Name).ToListAsync();
    }

    public async Task<List<Models.Environment>> GetActiveAsync()
    {
        await using var db = await _dbFactory.CreateDbContextAsync();
        return await db.Environments.Where(e => e.IsActive).OrderBy(e => e.Name).ToListAsync();
    }

    public async Task<Models.Environment?> GetByIdAsync(int id)
    {
        await using var db = await _dbFactory.CreateDbContextAsync();
        return await db.Environments.FindAsync(id);
    }

    public async Task<Models.Environment> CreateAsync(string name, string url, string tenantId, string applicationId, string clientSecret, Models.EnvironmentType type = Models.EnvironmentType.Unknown)
    {
        var env = new Models.Environment
        {
            Name = name,
            Url = url,
            TenantId = tenantId ?? string.Empty,
            ApplicationId = applicationId ?? string.Empty,
            ClientSecretEncrypted = string.IsNullOrEmpty(clientSecret) ? string.Empty : _secretService.Encrypt(clientSecret),
            IsActive = true,
            Type = type,
            CreatedAt = DateTime.UtcNow
        };

        await using var db = await _dbFactory.CreateDbContextAsync();
        db.Environments.Add(env);
        await db.SaveChangesAsync();

        _logger.LogInformation("Environment created: {Name} ({Url}), SP={HasSp}", env.Name, env.Url, env.HasServicePrincipal);
        return env;
    }

    public async Task UpdateAsync(int id, string name, string url, string tenantId, string applicationId, string? newClientSecret, string? organizationFriendlyName = null, Models.EnvironmentType? type = null)
    {
        await using var db = await _dbFactory.CreateDbContextAsync();
        var env = await db.Environments.FindAsync(id);
        if (env == null) return;

        env.Name = name;
        env.Url = url;
        env.TenantId = tenantId ?? string.Empty;
        env.ApplicationId = applicationId ?? string.Empty;
        if (type.HasValue)
            env.Type = type.Value;
        if (organizationFriendlyName != null)
            env.OrganizationFriendlyName = string.IsNullOrWhiteSpace(organizationFriendlyName) ? null : organizationFriendlyName.Trim();

        if (!string.IsNullOrEmpty(newClientSecret))
            env.ClientSecretEncrypted = _secretService.Encrypt(newClientSecret);
        else if (string.IsNullOrEmpty(applicationId))
            env.ClientSecretEncrypted = string.Empty; // switching to interactive mode

        await db.SaveChangesAsync();
        _logger.LogInformation("Environment updated: {Name}, SP={HasSp}", env.Name, env.HasServicePrincipal);
    }

    /// <summary>Updates only Organization Friendly Name for an environment.</summary>
    public async Task UpdateOrganizationFriendlyNameAsync(int id, string? organizationFriendlyName)
    {
        await using var db = await _dbFactory.CreateDbContextAsync();
        var env = await db.Environments.FindAsync(id);
        if (env == null) return;

        env.OrganizationFriendlyName = string.IsNullOrWhiteSpace(organizationFriendlyName) ? null : organizationFriendlyName.Trim();
        await db.SaveChangesAsync();
        _logger.LogDebug("Updated Organization Friendly Name for environment {Id}: {Name}", id, env.OrganizationFriendlyName);
    }

    /// <summary>If environment has no Organization Friendly Name and has Service Principal, runs pac auth + who and saves the value.</summary>
    public async Task FillOrganizationFriendlyNameIfEmptyAsync(int envId)
    {
        Models.Environment? env;
        await using (var db = await _dbFactory.CreateDbContextAsync())
        {
            env = await db.Environments.FindAsync(envId);
        }
        if (env == null || !string.IsNullOrWhiteSpace(env.OrganizationFriendlyName) || !env.HasServicePrincipal)
            return;

        var isolatedAuthDir = _directoryManager.CreateIsolatedDirectory(envId);
        try
        {
            string whoOutput;
            using (var session = await _pacAuthService.BindAsync(env, isolatedAuthDir, onLog: null))
                whoOutput = session.WhoOutput;
            var friendlyName = PacAuthWhoParser.ParseOrganizationFriendlyName(whoOutput);
            if (!string.IsNullOrWhiteSpace(friendlyName))
            {
                await UpdateOrganizationFriendlyNameAsync(envId, friendlyName);
                _logger.LogInformation("Filled Organization Friendly Name for {Url}: {FriendlyName}", env.Url, friendlyName);
            }
        }
        finally
        {
            _directoryManager.DeleteIsolatedDirectory(isolatedAuthDir);
        }
    }

    /// <summary>Runs pac auth + who for the environment and updates Organization Friendly Name (overwrites existing). Requires Service Principal.</summary>
    public async Task RefreshOrganizationFriendlyNameAsync(int envId)
    {
        Models.Environment? env;
        await using (var db = await _dbFactory.CreateDbContextAsync())
        {
            env = await db.Environments.FindAsync(envId);
        }
        if (env == null || !env.HasServicePrincipal)
            return;

        var isolatedAuthDir = _directoryManager.CreateIsolatedDirectory(envId);
        try
        {
            string whoOutput;
            using (var session = await _pacAuthService.BindAsync(env, isolatedAuthDir, onLog: null))
                whoOutput = session.WhoOutput;
            var friendlyName = PacAuthWhoParser.ParseOrganizationFriendlyName(whoOutput);
            await UpdateOrganizationFriendlyNameAsync(envId, friendlyName);
            _logger.LogInformation("Refreshed Organization Friendly Name for {Url}: {FriendlyName}", env.Url, friendlyName ?? "(empty)");
        }
        finally
        {
            _directoryManager.DeleteIsolatedDirectory(isolatedAuthDir);
        }
    }

    /// <summary>
    /// Runs pac auth + who against the given credentials WITHOUT persisting anything (isolated temp dir, deleted afterwards).
    /// For a saved environment pass <paramref name="envId"/>; a blank <paramref name="clientSecret"/> then falls back to the stored secret.
    /// Service Principal only (interactive device-code sign-in cannot run unattended).
    /// </summary>
    public async Task<(bool ok, string message)> TestConnectionAsync(
        int? envId, string name, string url, string tenantId, string applicationId, string? clientSecret)
    {
        if (string.IsNullOrWhiteSpace(url))
            return (false, "URL is required.");
        if (string.IsNullOrWhiteSpace(applicationId) || string.IsNullOrWhiteSpace(tenantId))
            return (false, "Test connection requires a Service Principal (Tenant ID, Application ID and secret). Interactive sign-in cannot be tested unattended.");

        string encrypted;
        if (!string.IsNullOrEmpty(clientSecret))
            encrypted = _secretService.Encrypt(clientSecret);
        else if (envId.HasValue)
        {
            var stored = await GetByIdAsync(envId.Value);
            encrypted = stored?.ClientSecretEncrypted ?? string.Empty;
        }
        else
            encrypted = string.Empty;
        if (string.IsNullOrEmpty(encrypted))
            return (false, "Client Secret is required to test the connection.");

        var transient = new Models.Environment
        {
            Id = envId ?? 0,
            Name = string.IsNullOrWhiteSpace(name) ? "ConnectionTest" : name,
            Url = url.Trim(),
            TenantId = tenantId.Trim(),
            ApplicationId = applicationId.Trim(),
            ClientSecretEncrypted = encrypted
        };

        string? isolatedAuthDir = null;
        try
        {
            isolatedAuthDir = _directoryManager.CreateIsolatedDirectory(envId ?? 0);
            string whoOutput;
            // V2-4: do NOT take the shared auth/bind gate for a UI connection test — a hang here must not
            // stall queued deployments. Its isolated auth dir + unique profile keep it independent.
            using (var session = await _pacAuthService.BindAsync(transient, isolatedAuthDir, onLog: null, useAuthBindGate: false))
                whoOutput = session.WhoOutput;
            var friendly = PacAuthWhoParser.ParseOrganizationFriendlyName(whoOutput);
            return (true, string.IsNullOrWhiteSpace(friendly)
                ? "Connection OK."
                : $"Connection OK. Organization: {friendly}");
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Test connection failed for {Url}", url);
            return (false, ExceptionHelper.GetDisplayMessage(ex));
        }
        finally
        {
            if (isolatedAuthDir != null)
                _directoryManager.DeleteIsolatedDirectory(isolatedAuthDir);
        }
    }

    public async Task ToggleActiveAsync(int id)
    {
        await using var db = await _dbFactory.CreateDbContextAsync();
        var env = await db.Environments.FindAsync(id);
        if (env == null) return;

        env.IsActive = !env.IsActive;
        await db.SaveChangesAsync();
    }

    public async Task DeleteAsync(int id)
    {
        await using var db = await _dbFactory.CreateDbContextAsync();
        var env = await db.Environments.FindAsync(id);
        if (env == null) return;

        var deploymentCount = await db.Deployments.CountAsync(d => d.EnvironmentId == id);
        if (deploymentCount > 0)
        {
            throw new InvalidOperationException(
                $"Cannot delete environment '{env.Name}' because it has {deploymentCount} deployment record(s). " +
                "Remove or archive the deployments first, or leave the environment and deactivate it instead.");
        }

        db.Environments.Remove(env);
        await db.SaveChangesAsync();

        _logger.LogInformation("Environment deleted: {Name}", env.Name);
    }

    /// <summary>Returns all environments as export DTOs (for backup; includes encrypted secret for same-machine restore).</summary>
    public async Task<List<Models.Api.EnvironmentExportDto>> GetExportDataAsync()
    {
        await using var db = await _dbFactory.CreateDbContextAsync();
        var list = await db.Environments.OrderBy(e => e.Name).ToListAsync();
        return list.Select(e => new EnvironmentExportDto
        {
            Name = e.Name,
            Url = e.Url,
            TenantId = e.TenantId,
            ApplicationId = e.ApplicationId,
            ClientSecretEncrypted = e.ClientSecretEncrypted,
            OrganizationFriendlyName = e.OrganizationFriendlyName,
            IsActive = e.IsActive,
            Type = e.Type
        }).ToList();
    }

    /// <summary>Creates environments from export data (restore backup; same machine so encrypted secrets are used as-is).</summary>
    public async Task<int> ImportFromExportAsync(IEnumerable<EnvironmentExportDto> data)
    {
        var created = 0;
        await using var db = await _dbFactory.CreateDbContextAsync();
        foreach (var dto in data)
        {
            if (string.IsNullOrWhiteSpace(dto.Name) || string.IsNullOrWhiteSpace(dto.Url)) continue;
            var env = new Models.Environment
            {
                Name = dto.Name.Trim(),
                Url = dto.Url.Trim(),
                TenantId = dto.TenantId ?? string.Empty,
                ApplicationId = dto.ApplicationId ?? string.Empty,
                ClientSecretEncrypted = dto.ClientSecretEncrypted ?? string.Empty,
                OrganizationFriendlyName = string.IsNullOrWhiteSpace(dto.OrganizationFriendlyName) ? null : dto.OrganizationFriendlyName.Trim(),
                IsActive = dto.IsActive,
                Type = dto.Type,
                CreatedAt = DateTime.UtcNow
            };
            db.Environments.Add(env);
            created++;
        }
        await db.SaveChangesAsync();
        _logger.LogInformation("Imported {Count} environment(s) from backup", created);
        return created;
    }

    public string GetDecryptedSecret(Models.Environment env)
    {
        if (string.IsNullOrEmpty(env.ClientSecretEncrypted)) return string.Empty;
        return _secretService.Decrypt(env.ClientSecretEncrypted);
    }

    public string GetMaskedSecret(Models.Environment env)
    {
        if (string.IsNullOrEmpty(env.ClientSecretEncrypted)) return "(Interactive sign-in)";
        try
        {
            var decrypted = _secretService.Decrypt(env.ClientSecretEncrypted);
            return _secretService.MaskSecret(decrypted);
        }
        catch
        {
            return "****";
        }
    }

}
