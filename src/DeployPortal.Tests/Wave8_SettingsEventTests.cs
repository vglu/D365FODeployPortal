using DeployPortal.Data;
using DeployPortal.Services;
using Microsoft.AspNetCore.Hosting;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging;
using Moq;
using NUnit.Framework;

namespace DeployPortal.Tests;

[TestFixture]
public class Wave8_SettingsEventTests
{
    private string _dir = null!;
    private SettingsService _settings = null!;

    [SetUp]
    public void SetUp()
    {
        _dir = Path.Combine(Path.GetTempPath(), "w8-settings-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(_dir);
        var config = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["DeployPortal:UserSettingsPath"] = Path.Combine(_dir, "usersettings.json")
            })
            .Build();
        var env = new Mock<IWebHostEnvironment>();
        env.Setup(e => e.ContentRootPath).Returns(_dir);
        var options = new DbContextOptionsBuilder<AppDbContext>()
            .UseSqlite($"Data Source={Path.Combine(_dir, "settings.db")}")
            .Options;
        using (var db = new AppDbContext(options))
            db.Database.EnsureCreated();
        _settings = new SettingsService(config, env.Object, new Mock<ILogger<SettingsService>>().Object, new Factory(options));
    }

    [TearDown]
    public void TearDown()
    {
        Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
        try { Directory.Delete(_dir, true); } catch { }
    }

    [Test]
    public void SaveSettings_RaisesSettingsChanged_AndFlagIsReadable()
    {
        var count = 0;
        var simulateAtEvent = false;
        _settings.SettingsChanged += () => { count++; simulateAtEvent = _settings.SimulateDeployment; };

        _settings.SaveSettings(new Dictionary<string, string> { ["SimulateDeployment"] = "true" });

        Assert.That(count, Is.EqualTo(1));
        Assert.That(simulateAtEvent, Is.True, "Handler must see the already-persisted value");
    }

    [Test]
    public void SaveSettings_WithoutSubscribers_DoesNotThrow()
    {
        Assert.DoesNotThrow(() => _settings.SaveSettings(new Dictionary<string, string> { ["SimulateDeployment"] = "false" }));
    }

    [Test]
    public void Unsubscribed_Handler_IsNotCalled()
    {
        var count = 0;
        Action h = () => count++;
        _settings.SettingsChanged += h;
        _settings.SettingsChanged -= h;

        _settings.SaveSettings(new Dictionary<string, string> { ["SimulateDeployment"] = "true" });

        Assert.That(count, Is.EqualTo(0));
    }

    private sealed class Factory : IDbContextFactory<AppDbContext>
    {
        private readonly DbContextOptions<AppDbContext> _options;
        public Factory(DbContextOptions<AppDbContext> options) => _options = options;
        public AppDbContext CreateDbContext() => new AppDbContext(_options);
    }
}
