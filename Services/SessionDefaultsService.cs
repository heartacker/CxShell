using System;
using System.Collections.Generic;
using System.Linq;
using CxShell.Models;

namespace CxShell.Services;

/// <summary>Coarse setting categories used by the "apply defaults" tooling.</summary>
[Flags]
public enum SessionDefaultsCategory
{
    None = 0,
    /// <summary>Reconnect and keep-alive behaviour on the Connection page.</summary>
    Connection = 1 << 0,
    Terminal = 1 << 1,
    Appearance = 1 << 2,
    Ssh = 1 << 3,
    Rdp = 1 << 4,
    Vnc = 1 << 5,
    Serial = 1 << 6,
    TelnetRlogin = 1 << 7,
    FileTransfer = 1 << 8,
    Logging = 1 << 9,
    Bell = 1 << 10,
    LoginScript = 1 << 11,
    /// <summary>Advanced page items that are neither logging, bell nor tracing.</summary>
    Advanced = 1 << 12,
    Tracing = 1 << 13,
    All = Connection | Terminal | Appearance | Ssh | Rdp | Vnc | Serial |
          TelnetRlogin | FileTransfer | Logging | Bell | LoginScript | Advanced | Tracing
}

/// <summary>
/// Owns the global "default session" template: which <see cref="SessionInfo"/>
/// properties are shareable defaults, how they are copied into new sessions,
/// and how a template is sanitized before it is persisted into
/// <see cref="ApplicationSettings.SessionDefaults"/>.
///
/// The rule is a blacklist, not a whitelist: every scalar property of
/// SessionInfo is a default-able setting unless it is listed below. When a new
/// identity/credential property is added to SessionInfo it MUST be added to
/// the blacklist, otherwise it would silently leak into the shared template.
/// </summary>
public static class SessionDefaultsService
{
    /// <summary>
    /// Session identity, credentials, per-session proxy configuration,
    /// collection-typed content and metadata. Never part of the defaults.
    /// </summary>
    private static readonly HashSet<string> ExcludedPropertyNames = new(StringComparer.Ordinal)
    {
        // identity
        nameof(SessionInfo.Id),
        nameof(SessionInfo.Name),
        nameof(SessionInfo.GroupId),
        nameof(SessionInfo.Host),
        nameof(SessionInfo.Port),
        nameof(SessionInfo.Username),
        nameof(SessionInfo.Protocol),
        nameof(SessionInfo.LocalTerminalProfile),
        // credentials
        nameof(SessionInfo.AuthMethod),
        nameof(SessionInfo.Password),
        nameof(SessionInfo.PrivateKeyPath),
        nameof(SessionInfo.PrivateKeyPassphrase),
        nameof(SessionInfo.RuntimePrivateKeyPassphrase),
        // per-session proxy configuration
        nameof(SessionInfo.Proxy),
        nameof(SessionInfo.ProxyServers),
        nameof(SessionInfo.SelectedProxyId),
        // per-session tunnel endpoints and tunnel credentials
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
        // collection-typed content
        nameof(SessionInfo.SshTunnelRules),
        nameof(SessionInfo.LoginScriptRules),
        nameof(SessionInfo.AppearanceHighlightSets),
        // metadata
        nameof(SessionInfo.SortOrder),
        nameof(SessionInfo.CreatedAt)
    };

    /// <summary>
    /// Copies every default-able setting from <paramref name="defaults"/> onto
    /// <paramref name="target"/>. Null defaults leaves the target untouched, so
    /// callers can pass the stored template straight through.
    /// </summary>
    public static void Apply(SessionInfo target, SessionInfo? defaults)
    {
        ArgumentNullException.ThrowIfNull(target);
        if (defaults == null)
            return;

        foreach (var property in GetDefaultProperties())
            property.SetValue(target, property.GetValue(defaults));
    }

    /// <summary>
    /// Copies only the settings that belong to the given categories. Used by
    /// the "apply defaults to existing sessions" tool so an operator can, for
    /// example, push a new terminal font to every saved session without
    /// touching anything else.
    /// </summary>
    public static void ApplyCategory(SessionInfo target, SessionInfo? defaults, SessionDefaultsCategory categories)
    {
        ArgumentNullException.ThrowIfNull(target);
        if (defaults == null || categories == SessionDefaultsCategory.None)
            return;

        foreach (var property in GetDefaultProperties())
        {
            if (categories.HasFlag(Categorize(property.Name)))
                property.SetValue(target, property.GetValue(defaults));
        }
    }

    /// <summary>
    /// Returns a clean template that only carries default-able settings:
    /// identity, credentials, proxies and collections are stripped. The result
    /// is safe to store in <see cref="ApplicationSettings.SessionDefaults"/>.
    /// </summary>
    public static SessionInfo SanitizeForStorage(SessionInfo source)
    {
        ArgumentNullException.ThrowIfNull(source);
        var sanitized = new SessionInfo();
        Apply(sanitized, source);
        return sanitized;
    }

    /// <summary>Maps a SessionInfo property name to its settings category.</summary>
    public static SessionDefaultsCategory Categorize(string propertyName)
    {
        if (propertyName.Length == 0)
            return SessionDefaultsCategory.None;

        switch (propertyName)
        {
            case nameof(SessionInfo.AutoReconnect):
            case nameof(SessionInfo.ReconnectIntervalSeconds):
            case nameof(SessionInfo.ReconnectLimitMinutes):
            case nameof(SessionInfo.SendSessionKeepAlive):
            case nameof(SessionInfo.SessionKeepAliveIntervalSeconds):
            case nameof(SessionInfo.SendIdleString):
            case nameof(SessionInfo.IdleStringIntervalSeconds):
            case nameof(SessionInfo.IdleString):
            case nameof(SessionInfo.TcpKeepAlive):
                return SessionDefaultsCategory.Connection;
            case nameof(SessionInfo.EnableLoginScriptRules):
            case nameof(SessionInfo.RunLoginScriptFile):
                return SessionDefaultsCategory.LoginScript;
        }

        if (propertyName.StartsWith("Terminal", StringComparison.Ordinal))
            return SessionDefaultsCategory.Terminal;
        if (propertyName.StartsWith("Appearance", StringComparison.Ordinal))
            return SessionDefaultsCategory.Appearance;
        if (propertyName.StartsWith("Sftp", StringComparison.Ordinal) ||
            propertyName.StartsWith("Ssh", StringComparison.Ordinal))
            return SessionDefaultsCategory.Ssh;
        if (propertyName.StartsWith("Rdp", StringComparison.Ordinal))
            return SessionDefaultsCategory.Rdp;
        if (propertyName.StartsWith("Vnc", StringComparison.Ordinal))
            return SessionDefaultsCategory.Vnc;
        if (propertyName.StartsWith("Serial", StringComparison.Ordinal))
            return SessionDefaultsCategory.Serial;
        if (propertyName.StartsWith("Telnet", StringComparison.Ordinal) ||
            propertyName.StartsWith("Rlogin", StringComparison.Ordinal))
            return SessionDefaultsCategory.TelnetRlogin;
        if (propertyName.StartsWith("FileTransfer", StringComparison.Ordinal))
            return SessionDefaultsCategory.FileTransfer;
        if (propertyName.StartsWith("LoginScript", StringComparison.Ordinal))
            return SessionDefaultsCategory.LoginScript;
        if (propertyName.StartsWith("AdvancedLog", StringComparison.Ordinal))
            return SessionDefaultsCategory.Logging;
        if (propertyName.StartsWith("AdvancedBell", StringComparison.Ordinal))
            return SessionDefaultsCategory.Bell;
        if (propertyName.StartsWith("AdvancedTrace", StringComparison.Ordinal))
            return SessionDefaultsCategory.Tracing;
        if (propertyName.StartsWith("Advanced", StringComparison.Ordinal))
            return SessionDefaultsCategory.Advanced;

        // Everything that is left on the Connection page (e.g. SshRemoteCommand
        // style behaviour toggles that predate the prefix scheme) stays with
        // the connection category instead of silently disappearing.
        return SessionDefaultsCategory.Connection;
    }

    private static IEnumerable<System.Reflection.PropertyInfo> GetDefaultProperties()
    {
        return typeof(SessionInfo)
            .GetProperties()
            .Where(property =>
                property.CanRead &&
                property.CanWrite &&
                !ExcludedPropertyNames.Contains(property.Name));
    }
}
