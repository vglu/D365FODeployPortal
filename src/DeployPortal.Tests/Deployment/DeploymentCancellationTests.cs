using System.Threading.Channels;
using DeployPortal.Data;
using DeployPortal.Hubs;
using DeployPortal.Models;
using DeployPortal.Services;
using Microsoft.AspNetCore.SignalR;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Moq;
using NUnit.Framework;

namespace DeployPortal.Tests.Deployment;

/// <summary>
/// Cancellation goes through <see cref="DeploymentOrchestrator.CancelAsync"/> only, and only before installation.
/// </summary>
[TestFixture]
public class DeploymentCancellationTests
{
    private string _dir = "";
    private ServiceProvider _services = null!;
    private DeploymentOrchestrator _orchestrator = null!;

    [SetUp]
    public void SetUp()
    {
        _dir = Path.Combine(Path.GetTempPath(), $"cancel-tests-{Guid.NewGuid():N}");
        Directory.CreateDirectory(_dir);

        var proxy = new Mock<IClientProxy>();
        var clients = new Mock<IHubClients>();
        clients.Setup(c => c.Group(It.IsAny<string>())).Returns(proxy.Object);
        var hub = new Mock<IHubContext<DeployLogHub>>();
        hub.Setup(h => h.Clients).Returns(clients.Object);

        _services = new ServiceCollection()
            .AddDbContextFactory<AppDbContext>(o => o.UseSqlite($"Data Source={Path.Combine(_dir, "t.db")};Pooling=False"))
            .AddSingleton(hub.Object)
            .BuildServiceProvider();

        using (var db = _services.GetRequiredService<IDbContextFactory<AppDbContext>>().CreateDbContext())
            db.Database.EnsureCreated();

        _orchestrator = new DeploymentOrchestrator(
            Channel.CreateUnbounded<DeploymentRequest>(),
            _services,
            new Mock<ILogger<DeploymentOrchestrator>>().Object,
            new Mock<ISettingsService>().Object);
    }

    [TearDown]
    public void TearDown()
    {
        _orchestrator.Dispose();
        _services.Dispose();
        try { Directory.Delete(_dir, true); } catch { }
    }

    private async Task<int> SeedAsync(DeploymentStatus status)
    {
        await using var db = await _services.GetRequiredService<IDbContextFactory<AppDbContext>>().CreateDbContextAsync();
        var pkg = new Package { Name = "p", OriginalFileName = "p.zip", StoredFilePath = "p.zip" };
        var env = new Models.Environment { Name = "e", Url = "e.crm.dynamics.com" };
        var d = new Models.Deployment { Package = pkg, Environment = env, Status = status };
        db.Deployments.Add(d);
        await db.SaveChangesAsync();
        return d.Id;
    }

    private async Task<Models.Deployment> LoadAsync(int id)
    {
        await using var db = await _services.GetRequiredService<IDbContextFactory<AppDbContext>>().CreateDbContextAsync();
        return await db.Deployments.AsNoTracking().SingleAsync(d => d.Id == id);
    }

    [TestCase(DeploymentStatus.Queued)]
    [TestCase(DeploymentStatus.Converting)]
    public async Task Cancels_BeforeInstallation(DeploymentStatus status)
    {
        var id = await SeedAsync(status);

        var result = await _orchestrator.CancelAsync(id);

        Assert.That(result.Outcome, Is.EqualTo(CancelDeploymentOutcome.Cancelled));
        var d = await LoadAsync(id);
        Assert.That(d.Status, Is.EqualTo(DeploymentStatus.Cancelled));
        Assert.That(d.CompletedAt, Is.Not.Null);
    }

    [Test]
    public async Task RefusesWhileInstalling_AndLeavesStatusAlone()
    {
        var id = await SeedAsync(DeploymentStatus.Deploying);

        var result = await _orchestrator.CancelAsync(id);

        Assert.That(result.Outcome, Is.EqualTo(CancelDeploymentOutcome.InstallInProgress));
        Assert.That(result.Message, Does.Contain("cannot be cancelled"));
        Assert.That((await LoadAsync(id)).Status, Is.EqualTo(DeploymentStatus.Deploying));
    }

    [TestCase(DeploymentStatus.Success)]
    [TestCase(DeploymentStatus.NeedsReview)]
    public async Task ReportsAlreadyFinished(DeploymentStatus status)
    {
        var id = await SeedAsync(status);

        var result = await _orchestrator.CancelAsync(id);

        Assert.That(result.Outcome, Is.EqualTo(CancelDeploymentOutcome.AlreadyFinished));
        Assert.That((await LoadAsync(id)).Status, Is.EqualTo(status));
    }

    [Test]
    public async Task ReportsNotFound()
    {
        var result = await _orchestrator.CancelAsync(424242);
        Assert.That(result.Outcome, Is.EqualTo(CancelDeploymentOutcome.NotFound));
    }
}
