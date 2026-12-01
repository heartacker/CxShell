using System;
using Avalonia.Controls;
using Avalonia.Interactivity;
using CxShell.Models;
using CxShell.Services;
using CxShell.ViewModels;

namespace CxShell.Views;

/// <summary>
/// The lightweight "new session" dialog: identity only, everything else comes
/// from the global default template. Saving closes the dialog; the
/// "Advanced settings..." button hands the current input over to the full
/// session editor without saving it first.
/// </summary>
public partial class NewSessionDialog : AtomUI.Desktop.Controls.Window
{
    private bool _isLoaded;
    private bool _isInitializingSelections;

    /// <summary>The saved session, set when the user pressed Save or Save &amp; Connect.</summary>
    public SessionInfo? SavedSession { get; private set; }

    /// <summary>True when the dialog closed through Save &amp; Connect.</summary>
    public bool ShouldConnect { get; private set; }

    /// <summary>
    /// True when the user chose "Advanced settings...": the caller should
    /// open the full session editor on top of the draft session.
    /// </summary>
    public bool OpenAdvanced { get; private set; }

    protected override Type StyleKeyOverride { get; } = typeof(AtomUI.Desktop.Controls.Window);

    public NewSessionDialog()
    {
        InitializeComponent();
    }

    private void OnWindowLoaded(object? sender, RoutedEventArgs e)
    {
        if (_isLoaded)
            return;

        _isLoaded = true;
        if (DataContext is NewSessionViewModel vm)
        {
            _isInitializingSelections = true;
            ProtocolSelect.SelectedOption = vm.ProtocolOptions.FirstOrDefault(option =>
                string.Equals(option.Content?.ToString(), vm.Protocol, StringComparison.OrdinalIgnoreCase));
            SerialPortSelect.SelectedOption = vm.SerialPortOptions.FirstOrDefault(option =>
                string.Equals(option.Content?.ToString(), vm.SerialPortName, StringComparison.OrdinalIgnoreCase));
            SerialBaudRateSelect.SelectedOption = vm.SerialBaudRateOptions.FirstOrDefault(option =>
                string.Equals(option.Content?.ToString(), vm.SerialBaudRate, StringComparison.OrdinalIgnoreCase));
            GroupSelect.SelectedOption = vm.SelectedGroupOption ?? vm.GroupOptions.FirstOrDefault();
            _isInitializingSelections = false;
            NameBox.Focus();
        }

        Closed += OnWindowClosed;
    }

    private void OnWindowClosed(object? sender, EventArgs e)
    {
        (DataContext as NewSessionViewModel)?.Release();
    }

    private void OnProtocolSelectionChanged(object? sender, AtomUI.Desktop.Controls.SelectSelectionChangedEventArgs e)
    {
        if (_isInitializingSelections || DataContext is not NewSessionViewModel vm)
            return;

        var protocolText = ProtocolSelect.SelectedOption?.Content?.ToString() ?? vm.Protocol;
        vm.ApplyProtocolSelection(protocolText);
        SyncSerialSelections(vm);
    }

    private void OnGroupSelectionChanged(object? sender, AtomUI.Desktop.Controls.SelectSelectionChangedEventArgs e)
    {
        if (_isInitializingSelections || DataContext is not NewSessionViewModel vm)
            return;

        vm.SelectedGroupOption = GroupSelect.SelectedOption;
    }

    private void OnSerialPortSelectionChanged(object? sender, AtomUI.Desktop.Controls.SelectSelectionChangedEventArgs e)
    {
        if (_isInitializingSelections || DataContext is not NewSessionViewModel vm)
            return;

        vm.SerialPortName = SerialPortSelect.SelectedOption?.Content?.ToString() ?? vm.SerialPortName;
    }

    private void OnSerialBaudRateSelectionChanged(object? sender, AtomUI.Desktop.Controls.SelectSelectionChangedEventArgs e)
    {
        if (_isInitializingSelections || DataContext is not NewSessionViewModel vm)
            return;

        vm.SerialBaudRate = SerialBaudRateSelect.SelectedOption?.Content?.ToString() ?? vm.SerialBaudRate;
    }

    private void SyncSerialSelections(NewSessionViewModel vm)
    {
        if (SerialPortSelect.SelectedOption == null)
        {
            SerialPortSelect.SelectedOption = vm.SerialPortOptions.FirstOrDefault(option =>
                string.Equals(option.Content?.ToString(), vm.SerialPortName, StringComparison.OrdinalIgnoreCase));
        }
    }

    private void OnSaveClick(object? sender, RoutedEventArgs e)
    {
        SaveSession(connectAfterwards: false);
    }

    private void OnSaveAndConnectClick(object? sender, RoutedEventArgs e)
    {
        SaveSession(connectAfterwards: true);
    }

    private void SaveSession(bool connectAfterwards)
    {
        if (DataContext is not NewSessionViewModel vm)
            return;

        var session = vm.TrySave();
        if (session == null)
        {
            NameBox.Focus();
            return;
        }

        SavedSession = session;
        ShouldConnect = connectAfterwards;
        Close();
    }

    private void OnAdvancedClick(object? sender, RoutedEventArgs e)
    {
        if (DataContext is not NewSessionViewModel vm)
            return;

        // Keep what the user typed so far, but do not save or validate yet;
        // the full editor owns the save flow from here on.
        vm.BuildDraft();
        OpenAdvanced = true;
        Close();
    }

    private void OnCancelClick(object? sender, RoutedEventArgs e)
    {
        Close();
    }
}
