using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Linq;
using AtomUI.Controls;
using AtomUI.Controls.Primitives;
using AtomUI.Desktop.Controls;
using CxShell.Models;
using CxShell.Services;
using CommunityToolkit.Mvvm.ComponentModel;

namespace CxShell.ViewModels;

/// <summary>
/// View model behind the lightweight "new session" dialog: the fast path that
/// only collects a session's identity (protocol, host, port, user,
/// credentials, group). Every behavioural and appearance value comes from the
/// global default template already materialized into the wrapped
/// <see cref="SessionInfo"/> by <c>SessionTreeViewModel.CreateSession</c>.
/// </summary>
public partial class NewSessionViewModel : ObservableObject
{
    private readonly SessionInfo _session;

    public NewSessionViewModel(SessionInfo session, IReadOnlyList<SessionTreeViewModel.SessionGroupOption> groupOptions)
    {
        ArgumentNullException.ThrowIfNull(session);
        ArgumentNullException.ThrowIfNull(groupOptions);
        _session = session;

        foreach (var option in groupOptions)
        {
            GroupOptions.Add(new SelectOption
            {
                Header = option.DisplayName,
                Content = option.Id?.ToString() ?? string.Empty
            });
        }

        SelectedGroupOption = GroupOptions.FirstOrDefault();
        SerialPortName = string.IsNullOrWhiteSpace(session.SerialPortName) ? "COM1" : session.SerialPortName;
        SerialBaudRate = session.SerialBaudRate > 0 ? session.SerialBaudRate.ToString() : "9600";
        RefreshSerialPortOptions();
        LocalizationService.Shared.LanguageChanged += OnLanguageChanged;
    }

    [ObservableProperty] private string _sessionName = string.Empty;
    [ObservableProperty] private string _protocol = SessionProtocol.SSH.ToString();
    [ObservableProperty] private string _host = string.Empty;
    [ObservableProperty] private string _port = "22";
    [ObservableProperty] private string _username = string.Empty;
    [ObservableProperty] private bool _isPasswordAuth = true;
    [ObservableProperty] private bool _isPrivateKeyAuth;
    [ObservableProperty] private string _password = string.Empty;
    [ObservableProperty] private string _privateKeyPath = string.Empty;
    [ObservableProperty] private string _privateKeyPassphrase = string.Empty;
    [ObservableProperty] private string _serialPortName = "COM1";
    [ObservableProperty] private string _serialBaudRate = "9600";
    [ObservableProperty] private string? _validationMessage;
    [ObservableProperty] private ISelectOption? _selectedGroupOption;

    public ObservableCollection<ISelectOption> ProtocolOptions { get; } =
    [
        new SelectOption { Header = "SSH", Content = SessionProtocol.SSH.ToString() },
        new SelectOption { Header = "SFTP", Content = SessionProtocol.SFTP.ToString() },
        new SelectOption { Header = "TELNET", Content = SessionProtocol.TELNET.ToString() },
        new SelectOption { Header = "RLOGIN", Content = SessionProtocol.RLOGIN.ToString() },
        new SelectOption { Header = "FTP", Content = SessionProtocol.FTP.ToString() },
        new SelectOption { Header = "RDP", Content = SessionProtocol.RDP.ToString() },
        new SelectOption { Header = "VNC", Content = SessionProtocol.VNC.ToString() },
        new SelectOption { Header = "SERIAL", Content = SessionProtocol.SERIAL.ToString() }
    ];

    public ObservableCollection<ISelectOption> GroupOptions { get; } = new();

    public ObservableCollection<ISelectOption> SerialPortOptions { get; } = new();

    public ObservableCollection<ISelectOption> SerialBaudRateOptions { get; } =
    [
        new SelectOption { Header = "1200", Content = "1200" },
        new SelectOption { Header = "2400", Content = "2400" },
        new SelectOption { Header = "4800", Content = "4800" },
        new SelectOption { Header = "9600", Content = "9600" },
        new SelectOption { Header = "19200", Content = "19200" },
        new SelectOption { Header = "38400", Content = "38400" },
        new SelectOption { Header = "57600", Content = "57600" },
        new SelectOption { Header = "115200", Content = "115200" }
    ];

    public bool HasValidationError => !string.IsNullOrWhiteSpace(ValidationMessage);

    private SessionProtocol CurrentProtocol => Enum.TryParse<SessionProtocol>(Protocol, true, out var protocol)
        ? protocol
        : SessionProtocol.SSH;

    /// <summary>Serial sessions pick a local port instead of a host.</summary>
    public bool IsSerialProtocol => CurrentProtocol == SessionProtocol.SERIAL;
    public bool ShowHost => !IsSerialProtocol;
    public bool ShowUsername => CurrentProtocol is SessionProtocol.SSH or SessionProtocol.SFTP
        or SessionProtocol.TELNET or SessionProtocol.RLOGIN or SessionProtocol.FTP or SessionProtocol.RDP;
    /// <summary>Password-versus-key choice only exists for the SSH family.</summary>
    public bool ShowAuthMethod => CurrentProtocol is SessionProtocol.SSH or SessionProtocol.SFTP;
    public bool ShowPasswordField => !IsSerialProtocol && (!ShowAuthMethod || IsPasswordAuth);
    public bool ShowKeyFields => ShowAuthMethod && IsPrivateKeyAuth;
    public bool ShowSerialFields => IsSerialProtocol;

    private LocalizationService L => LocalizationService.Shared;
    public string TitleText => L.Text("SessionEdit.TitleNew");
    public string ProtocolText => L.Text("SessionEdit.Protocol");
    public string NameText => L.Text("SessionEdit.Name");
    public string NamePlaceholderText => L.Text("SessionNew.NamePlaceholder");
    public string HostText => L.Text("SessionEdit.Host");
    public string HostPlaceholderText => L.Text("SessionEdit.HostPlaceholder");
    public string PortText => L.Text("SessionEdit.Port");
    public string UsernameText => L.Text("SessionEdit.Username");
    public string AuthMethodText => L.Text("SessionEdit.AuthMethod");
    public string PasswordText => L.Text("SessionEdit.Password");
    public string PasswordOptionalText => L.Text("SessionNew.PasswordOptional");
    public string PrivateKeyText => L.Text("SessionEdit.PrivateKey");
    public string PrivateKeyPathText => L.Text("SessionEdit.PrivateKeyPath");
    public string PrivateKeyPassphraseText => L.Text("SessionEdit.PrivateKeyPassphrase");
    public string GroupText => L.Text("SessionNew.Group");
    public string SerialPortText => L.Text("SessionNew.SerialPort");
    public string BaudRateText => L.Text("SessionNew.BaudRate");
    public string SerialHintText => L.Text("SessionNew.SerialHint");
    public string SaveText => L.Text("SessionEdit.Save");
    public string SaveAndConnectText => L.Text("SessionNew.SaveAndConnect");
    public string CancelText => L.Text("SessionEdit.Cancel");
    public string AdvancedSettingsText => L.Text("SessionNew.AdvancedSettings");

    /// <summary>
    /// Called by the dialog when the protocol picker changes. Keeps the port
    /// field in sync with the protocol defaults, mirroring the behaviour of
    /// the full session editor.
    /// </summary>
    public void ApplyProtocolSelection(string protocolText)
    {
        var previousProtocol = CurrentProtocol;
        Protocol = protocolText;

        var currentPort = Port?.Trim();
        if (string.IsNullOrWhiteSpace(currentPort) ||
            int.TryParse(currentPort, out var port) && port == SessionEditViewModel.GetDefaultPort(previousProtocol))
        {
            Port = SessionEditViewModel.GetDefaultPort(CurrentProtocol).ToString();
        }

        if (CurrentProtocol != SessionProtocol.SERIAL && !IsPrivateKeyAuth)
            IsPasswordAuth = true;
        if (!ShowAuthMethod)
        {
            IsPasswordAuth = true;
            IsPrivateKeyAuth = false;
        }

        OnPropertyChanged(nameof(IsSerialProtocol));
        OnPropertyChanged(nameof(ShowHost));
        OnPropertyChanged(nameof(ShowUsername));
        OnPropertyChanged(nameof(ShowAuthMethod));
        OnPropertyChanged(nameof(ShowPasswordField));
        OnPropertyChanged(nameof(ShowKeyFields));
        OnPropertyChanged(nameof(ShowSerialFields));
        ValidationMessage = null;
        OnPropertyChanged(nameof(HasValidationError));
    }

    /// <summary>
    /// Validates the identity fields and, on success, writes them onto the
    /// wrapped session. Returns null (with <see cref="ValidationMessage"/>)
    /// when the input is invalid.
    /// </summary>
    public SessionInfo? TrySave()
    {
        if (!Validate())
            return null;

        ApplyTo(_session);
        return _session;
    }

    /// <summary>
    /// Writes the current input onto the wrapped session without validating,
    /// for the "Advanced settings..." hand-off into the full editor.
    /// </summary>
    public SessionInfo BuildDraft()
    {
        ApplyTo(_session);
        return _session;
    }

    private bool Validate()
    {
        ValidationMessage = null;
        var protocol = CurrentProtocol;

        if (string.IsNullOrWhiteSpace(SessionName) && string.IsNullOrWhiteSpace(Host) && protocol != SessionProtocol.SERIAL)
        {
            ValidationMessage = L.Text("Validation.HostRequired");
            OnPropertyChanged(nameof(HasValidationError));
            return false;
        }

        if (protocol != SessionProtocol.SERIAL && string.IsNullOrWhiteSpace(Host))
        {
            ValidationMessage = L.Text("Validation.HostRequired");
            OnPropertyChanged(nameof(HasValidationError));
            return false;
        }

        if (protocol != SessionProtocol.SERIAL &&
            (!int.TryParse(Port?.Trim(), out var port) || port < 1 || port > 65535))
        {
            ValidationMessage = L.Text("Validation.PortRange");
            OnPropertyChanged(nameof(HasValidationError));
            return false;
        }

        if (protocol == SessionProtocol.SERIAL && string.IsNullOrWhiteSpace(SerialPortName))
        {
            ValidationMessage = L.Text("Validation.SerialPortRequired");
            OnPropertyChanged(nameof(HasValidationError));
            return false;
        }

        OnPropertyChanged(nameof(HasValidationError));
        return true;
    }

    private void ApplyTo(SessionInfo session)
    {
        var protocol = CurrentProtocol;
        var host = Host?.Trim() ?? string.Empty;
        var username = Username?.Trim() ?? string.Empty;

        // Serial values first so a derived name can use them.
        if (protocol == SessionProtocol.SERIAL)
        {
            session.SerialPortName = SerialPortName?.Trim() ?? "COM1";
            session.SerialBaudRate = int.TryParse(SerialBaudRate, out var baud) && baud > 0 ? baud : 9600;
        }

        var name = SessionName?.Trim() ?? string.Empty;
        if (name.Length == 0)
        {
            // A serial session is identified by its port rather than a host.
            name = protocol == SessionProtocol.SERIAL
                ? $"{session.SerialPortName} ({session.SerialBaudRate})"
                : BuildDefaultName(protocol, host, username);
        }

        session.Name = name;
        session.Protocol = protocol;
        session.Host = host;
        session.Port = protocol == SessionProtocol.SERIAL || !int.TryParse(Port?.Trim(), out var port)
            ? SessionEditViewModel.GetDefaultPort(protocol)
            : port;
        session.Username = ShowUsername ? username : string.Empty;
        session.GroupId = ParseSelectedGroupId();

        if (ShowAuthMethod && IsPrivateKeyAuth)
        {
            session.AuthMethod = AuthMethod.PrivateKey;
            session.Password = string.Empty;
            session.PrivateKeyPath = PrivateKeyPath?.Trim() ?? string.Empty;
            session.PrivateKeyPassphrase = PasswordEncryptionService.Encrypt(PrivateKeyPassphrase);
        }
        else
        {
            session.AuthMethod = AuthMethod.Password;
            // Password stays optional: an empty input encrypts to an empty
            // value and the protocol prompts at connect time instead.
            session.Password = PasswordEncryptionService.Encrypt(Password);
            session.PrivateKeyPath = null;
            session.PrivateKeyPassphrase = string.Empty;
        }
    }

    private Guid? ParseSelectedGroupId()
    {
        var content = SelectedGroupOption?.Content?.ToString();
        return Guid.TryParse(content, out var id) ? id : null;
    }

    private static string BuildDefaultName(SessionProtocol protocol, string host, string username)
    {
        if (protocol == SessionProtocol.SERIAL)
            return "Serial";

        if (string.IsNullOrWhiteSpace(host))
            return protocol.ToString();

        return string.IsNullOrWhiteSpace(username)
            ? host
            : $"{username}@{host}";
    }

    private void RefreshSerialPortOptions()
    {
        SerialPortOptions.Clear();
        var portNames = PlatformServices.GetSerialPortNames();
        if (portNames.Length == 0)
            portNames = PlatformServices.GetDefaultSerialPortNames();

        foreach (var portName in portNames.Order(StringComparer.OrdinalIgnoreCase))
            SerialPortOptions.Add(new SelectOption { Header = portName, Content = portName });

        if (!SerialPortOptions.Any(option =>
                string.Equals(option.Content?.ToString(), SerialPortName, StringComparison.OrdinalIgnoreCase)))
        {
            SerialPortOptions.Add(new SelectOption { Header = SerialPortName, Content = SerialPortName });
        }
    }

    /// <summary>Detaches the localization subscription; called when the dialog closes.</summary>
    public void Release()
    {
        LocalizationService.Shared.LanguageChanged -= OnLanguageChanged;
    }

    private void OnLanguageChanged(object? sender, EventArgs e)
    {
        OnPropertyChanged(nameof(TitleText));
        OnPropertyChanged(nameof(ProtocolText));
        OnPropertyChanged(nameof(NameText));
        OnPropertyChanged(nameof(NamePlaceholderText));
        OnPropertyChanged(nameof(HostText));
        OnPropertyChanged(nameof(HostPlaceholderText));
        OnPropertyChanged(nameof(PortText));
        OnPropertyChanged(nameof(UsernameText));
        OnPropertyChanged(nameof(AuthMethodText));
        OnPropertyChanged(nameof(PasswordText));
        OnPropertyChanged(nameof(PasswordOptionalText));
        OnPropertyChanged(nameof(PrivateKeyText));
        OnPropertyChanged(nameof(PrivateKeyPathText));
        OnPropertyChanged(nameof(PrivateKeyPassphraseText));
        OnPropertyChanged(nameof(GroupText));
        OnPropertyChanged(nameof(SerialPortText));
        OnPropertyChanged(nameof(BaudRateText));
        OnPropertyChanged(nameof(SerialHintText));
        OnPropertyChanged(nameof(SaveText));
        OnPropertyChanged(nameof(SaveAndConnectText));
        OnPropertyChanged(nameof(CancelText));
        OnPropertyChanged(nameof(AdvancedSettingsText));
    }
}
