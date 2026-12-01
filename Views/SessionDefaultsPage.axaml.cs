using System;
using Avalonia.Controls;
using Avalonia.Interactivity;
using CxShell.Services;
using CxShell.ViewModels;

namespace CxShell.Views;

/// <summary>
/// "Session Defaults" section of the settings center. Destructive actions
/// (reset, apply to existing sessions) are confirmed here before the view
/// model runs them.
/// </summary>
public partial class SessionDefaultsPage : UserControl
{
    public SessionDefaultsPage()
    {
        InitializeComponent();
    }

    private static string T(string key) => LocalizationService.Shared.Text(key);

    private async void OnEditClick(object? sender, RoutedEventArgs e)
    {
        if (DataContext is not SessionDefaultsViewModel vm)
            return;

        await vm.EditSessionDefaults();
        vm.RefreshAfterDefaultsSaved();
    }

    private async void OnResetClick(object? sender, RoutedEventArgs e)
    {
        if (DataContext is not SessionDefaultsViewModel vm)
            return;

        var owner = TopLevel.GetTopLevel(this);
        if (owner == null)
            return;

        var confirmed = await AtomUiDialogService.ShowConfirmAsync(
            owner,
            T("SessionDefaults.ResetConfirmTitle"),
            T("SessionDefaults.ResetConfirmMessage"));
        if (confirmed)
            vm.ResetDefaults();
    }

    private async void OnApplyClick(object? sender, RoutedEventArgs e)
    {
        if (DataContext is not SessionDefaultsViewModel vm)
            return;

        var owner = TopLevel.GetTopLevel(this);
        if (owner == null)
            return;

        if (vm.GetSelectedCategories() == SessionDefaultsCategory.None)
        {
            await AtomUiDialogService.ShowMessageAsync(
                owner,
                T("SessionDefaults.ApplyConfirmTitle"),
                T("SessionDefaults.ApplyNothingSelected"));
            return;
        }

        if (!vm.HasExistingSessions)
        {
            await AtomUiDialogService.ShowMessageAsync(
                owner,
                T("SessionDefaults.ApplyConfirmTitle"),
                T("SessionDefaults.ApplyNoSessions"));
            return;
        }

        var confirmed = await AtomUiDialogService.ShowConfirmAsync(
            owner,
            T("SessionDefaults.ApplyConfirmTitle"),
            string.Format(T("SessionDefaults.ApplyConfirmMessage"), vm.SessionCount));
        if (confirmed)
            vm.ApplyToExistingSessions();
    }

    private void OnSelectAllChanged(object? sender, RoutedEventArgs e)
    {
        if (DataContext is not SessionDefaultsViewModel vm)
            return;

        var isChecked = SelectAllCheckBox.IsChecked == true;
        foreach (var category in vm.Categories)
            category.IsSelected = isChecked;
    }
}
