using System.Text.Json;
using CxShell.Models;
using CxShell.Services;

namespace CxShell.Tests;

public sealed class SessionDefaultsServiceTests
{
    [Fact]
    public void Apply_CopiesSettingsButNeverIdentityOrCredentials()
    {
        var defaults = new SessionInfo
        {
            Name = "template-name",
            Host = "template-host",
            Port = 2222,
            Username = "template-user",
            Password = "cxaes:whatever",
            PrivateKeyPath = "/key",
            Protocol = SessionProtocol.RDP,
            AuthMethod = AuthMethod.PrivateKey,
            TerminalScrollbackSize = 4096,
            AppearanceFontSize = 18,
            AutoReconnect = false,
            ReconnectIntervalSeconds = 99
        };

        var session = new SessionInfo { Name = "real", Host = "real-host", Port = 22, Username = "root" };
        SessionDefaultsService.Apply(session, defaults);

        // Settings were materialized.
        Assert.Equal(4096, session.TerminalScrollbackSize);
        Assert.Equal(18, session.AppearanceFontSize);
        Assert.False(session.AutoReconnect);
        Assert.Equal(99, session.ReconnectIntervalSeconds);

        // Identity and credentials stay untouched.
        Assert.Equal("real", session.Name);
        Assert.Equal("real-host", session.Host);
        Assert.Equal(22, session.Port);
        Assert.Equal("root", session.Username);
        Assert.Equal(SessionProtocol.SSH, session.Protocol);
        Assert.Equal(AuthMethod.Password, session.AuthMethod);
        Assert.Equal(string.Empty, session.Password);
        Assert.Null(session.PrivateKeyPath);
    }

    [Fact]
    public void Apply_WithNullDefaults_LeavesTargetUntouched()
    {
        var session = new SessionInfo { TerminalScrollbackSize = 512, AutoReconnect = false };

        SessionDefaultsService.Apply(session, null);

        Assert.Equal(512, session.TerminalScrollbackSize);
        Assert.False(session.AutoReconnect);
    }

    [Fact]
    public void SanitizeForStorage_StripsTunnelEndpointsAndCredentials()
    {
        var edited = new SessionInfo
        {
            TerminalEncoding = "gbk",
            RdpUseSshTunnel = true,
            RdpSshHost = "bastion",
            RdpSshUsername = "ops",
            RdpSshPassword = "cxaes:whatever",
            RdpDrivePath = "C:\\temp",
            VncUseSshTunnel = true,
            VncSshRemoteHost = "10.0.0.5",
            VncSshPassword = "cxaes:whatever",
            SshTunnelRules = { new SshTunnelRule { DestinationHost = "x" } },
            LoginScriptRules = { new LoginScriptRule { Expect = "y" } }
        };

        var sanitized = SessionDefaultsService.SanitizeForStorage(edited);

        Assert.Equal("gbk", sanitized.TerminalEncoding);
        Assert.False(sanitized.RdpUseSshTunnel);
        Assert.Equal(string.Empty, sanitized.RdpSshHost);
        Assert.Equal(string.Empty, sanitized.RdpSshUsername);
        Assert.Equal(string.Empty, sanitized.RdpSshPassword);
        Assert.Equal(string.Empty, sanitized.RdpDrivePath);
        Assert.False(sanitized.VncUseSshTunnel);
        // Excluded properties keep their built-in defaults ("127.0.0.1").
        Assert.Equal("127.0.0.1", sanitized.VncSshRemoteHost);
        Assert.Equal(string.Empty, sanitized.VncSshPassword);
        Assert.Empty(sanitized.SshTunnelRules);
        Assert.Empty(sanitized.LoginScriptRules);
        // A sanitized template never carries identity.
        Assert.Equal(string.Empty, sanitized.Name);
        Assert.Equal(string.Empty, sanitized.Host);
    }

    [Fact]
    public void ApplyCategory_OnlyTouchesTheSelectedCategories()
    {
        var defaults = new SessionInfo
        {
            TerminalScrollbackSize = 8192,
            AppearanceFontSize = 20,
            RdpColorQuality = "16"
        };
        var session = new SessionInfo { TerminalScrollbackSize = 100, AppearanceFontSize = 14, RdpColorQuality = "32" };

        SessionDefaultsService.ApplyCategory(session, defaults, SessionDefaultsCategory.Terminal);

        Assert.Equal(8192, session.TerminalScrollbackSize);
        Assert.Equal(14, session.AppearanceFontSize);
        Assert.Equal("32", session.RdpColorQuality);
    }

    [Fact]
    public void ApplyCategory_ComposesMultipleCategories()
    {
        var defaults = new SessionInfo
        {
            TerminalScrollbackSize = 2048,
            AppearanceFontSize = 16,
            RdpColorQuality = "16",
            VncScalePercent = 50
        };
        var session = new SessionInfo();

        SessionDefaultsService.ApplyCategory(
            session,
            defaults,
            SessionDefaultsCategory.Terminal | SessionDefaultsCategory.Appearance | SessionDefaultsCategory.Rdp);

        Assert.Equal(2048, session.TerminalScrollbackSize);
        Assert.Equal(16, session.AppearanceFontSize);
        Assert.Equal("16", session.RdpColorQuality);
        Assert.Equal(SessionInfo.DefaultVncScalePercent, session.VncScalePercent);
    }

    [Fact]
    public void ApplicationSettings_SessionDefaults_RoundTripsThroughJson()
    {
        var settings = new ApplicationSettings
        {
            SessionDefaults = SessionDefaultsService.SanitizeForStorage(new SessionInfo
            {
                TerminalEncoding = "gbk",
                AppearanceFontSize = 17
            })
        };

        var json = JsonSerializer.Serialize(settings);
        var restored = JsonSerializer.Deserialize<ApplicationSettings>(json);

        Assert.NotNull(restored);
        Assert.NotNull(restored.SessionDefaults);
        Assert.Equal("gbk", restored.SessionDefaults.TerminalEncoding);
        Assert.Equal(17, restored.SessionDefaults.AppearanceFontSize);
    }

    [Fact]
    public void ApplicationSettings_LegacyPayload_KeepsNullSessionDefaults()
    {
        // Settings stored before the defaults layer existed have no
        // SessionDefaults key; loading them must not invent a template.
        var legacy = JsonSerializer.Deserialize<ApplicationSettings>("""{"UiLanguage":"zh-CN"}""");

        Assert.NotNull(legacy);
        Assert.Null(legacy.SessionDefaults);
    }

    [Fact]
    public void Categorize_CoversEveryDefaultableProperty()
    {
        // Every property that Apply would copy must map to a concrete
        // category, otherwise the batch tool would silently skip it.
        var excluded = new HashSet<string>(StringComparer.Ordinal)
        {
            nameof(SessionInfo.Id),
            nameof(SessionInfo.Name),
            nameof(SessionInfo.GroupId),
            nameof(SessionInfo.Host),
            nameof(SessionInfo.Port),
            nameof(SessionInfo.Username),
            nameof(SessionInfo.Protocol),
            nameof(SessionInfo.LocalTerminalProfile),
            nameof(SessionInfo.AuthMethod),
            nameof(SessionInfo.Password),
            nameof(SessionInfo.PrivateKeyPath),
            nameof(SessionInfo.PrivateKeyPassphrase),
            nameof(SessionInfo.RuntimePrivateKeyPassphrase),
            nameof(SessionInfo.Proxy),
            nameof(SessionInfo.ProxyServers),
            nameof(SessionInfo.SelectedProxyId),
            nameof(SessionInfo.RdpUseSshTunnel),
            nameof(SessionInfo.RdpSshHost),
            nameof(SessionInfo.RdpSshPort),
            nameof(SessionInfo.RdpSshUsername),
            nameof(SessionInfo.RdpSshPassword),
            nameof(SessionInfo.RdpSshUsePrivateKey),
            nameof(SessionInfo.RdpSshPrivateKeyPath),
            nameof(SessionInfo.RdpDrivePath),
            nameof(SessionInfo.VncUseSshTunnel),
            nameof(SessionInfo.VncSshHost),
            nameof(SessionInfo.VncSshPort),
            nameof(SessionInfo.VncSshUsername),
            nameof(SessionInfo.VncSshPassword),
            nameof(SessionInfo.VncSshUsePrivateKey),
            nameof(SessionInfo.VncSshPrivateKeyPath),
            nameof(SessionInfo.VncSshRemoteHost),
            nameof(SessionInfo.VncSshRemotePort),
            nameof(SessionInfo.SshTunnelRules),
            nameof(SessionInfo.LoginScriptRules),
            nameof(SessionInfo.AppearanceHighlightSets),
            nameof(SessionInfo.SortOrder),
            nameof(SessionInfo.CreatedAt)
        };

        var propertyNames = typeof(SessionInfo)
            .GetProperties()
            .Where(property => property.CanRead && property.CanWrite && !excluded.Contains(property.Name))
            .Select(property => property.Name)
            .ToList();

        Assert.NotEmpty(propertyNames);
        foreach (var name in propertyNames)
        {
            var category = SessionDefaultsService.Categorize(name);
            Assert.NotEqual(SessionDefaultsCategory.None, category);
            Assert.True((SessionDefaultsCategory.All & category) == category,
                $"Category of {name} ({category}) is not part of All");
        }
    }

    [Fact]
    public void SanitizeThenApply_RoundTripsSettingsIntoNewSessions()
    {
        var edited = new SessionInfo
        {
            TerminalScrollbackSize = 5000,
            AppearanceFontFamily = "Cascadia Mono",
            FileTransferDuplicateAction = "Overwrite"
        };

        var stored = SessionDefaultsService.SanitizeForStorage(edited);
        var created = new SessionInfo();
        SessionDefaultsService.Apply(created, stored);

        Assert.Equal(5000, created.TerminalScrollbackSize);
        Assert.Equal("Cascadia Mono", created.AppearanceFontFamily);
        Assert.Equal("Overwrite", created.FileTransferDuplicateAction);
    }
}
