using System;
using System.Collections.ObjectModel;
using System.Linq;
using CxShell.Models;
using CxShell.Services;
using CommunityToolkit.Mvvm.ComponentModel;

namespace CxShell.ViewModels;

/// <summary>One selectable settings category of the "apply defaults" tool.</summary>
public partial class SessionDefaultsCategoryViewModel : ObservableObject
{
    public SessionDefaultsCategoryViewModel(SessionDefaultsCategory category)
    {
        Category = category;
    }

    public SessionDefaultsCategory Category { get; }

    [ObservableProperty] private bool _isSelected;

    public string NameText => LocalizationService.Shared.Text($"SessionDefaults.Category.{Category}");

    /// <summary>Re-reads the localized display name after a language switch.</summary>
    public void RefreshLocalization()
    {
        OnPropertyChanged(nameof(NameText));
    }
}

/// <summary>
/// Backs the "Session Defaults" section of the settings center: status of the
/// stored template, entry into the defaults editor, reset to built-in values
/// and the per-category "apply to existing sessions" tool. Destructive steps
/// are confirmed by the page before the methods here run.
/// </summary>
public partial class SessionDefaultsViewModel : ObservableObject
{
    private readonly ApplicationSettings _settings;
    private readonly Action<ApplicationSettings> _saveSettings;
    private readonly Func<SessionDefaultsCategory, int> _applyToExistingSessions;
    private readonly Func<int> _getSessionCount;

    public SessionDefaultsViewModel(
        ApplicationSettings settings,
        Action<ApplicationSettings> saveSettings,
        Func<Task> editSessionDefaults,
        Func<SessionDefaultsCategory, int> applyToExistingSessions,
        Func<int> getSessionCount)
    {
        _settings = settings ?? throw new ArgumentNullException(nameof(settings));
        _saveSettings = saveSettings ?? throw new ArgumentNullException(nameof(saveSettings));
        _applyToExistingSessions = applyToExistingSessions ?? throw new ArgumentNullException(nameof(applyToExistingSessions));
        _getSessionCount = getSessionCount ?? throw new ArgumentNullException(nameof(getSessionCount));
        EditSessionDefaults = editSessionDefaults ?? throw new ArgumentNullException(nameof(editSessionDefaults));

        foreach (var category in Enum.GetValues<SessionDefaultsCategory>())
        {
            if (category is SessionDefaultsCategory.None or SessionDefaultsCategory.All)
                continue;
            Categories.Add(new SessionDefaultsCategoryViewModel(category));
        }

        LocalizationService.Shared.LanguageChanged += OnLanguageChanged;
    }

    /// <summary>Opens the defaults editor; awaited by the page so it can refresh afterwards.</summary>
    public Func<Task> EditSessionDefaults { get; }

    public ObservableCollection<SessionDefaultsCategoryViewModel> Categories { get; } = new();

    [ObservableProperty] private string? _statusMessageText;

    private LocalizationService L => LocalizationService.Shared;

    public bool HasCustomDefaults => _settings.SessionDefaults != null;

    public int SessionCount => _getSessionCount();

    public bool HasExistingSessions => SessionCount > 0;

    public string IntroText => L.Text("SessionDefaults.Intro");
    public string StatusText => L.Text(HasCustomDefaults
        ? "SessionDefaults.StatusCustom"
        : "SessionDefaults.StatusBuiltin");
    public string EditText => L.Text("SessionDefaults.Edit");
    public string ResetText => L.Text("SessionDefaults.Reset");
    public string ApplyTitleText => L.Text("SessionDefaults.ApplyTitle");
    public string ApplyDescriptionText => L.Text("SessionDefaults.ApplyDescription");
    public string ApplyText => L.Text("SessionDefaults.Apply");
    public string ApplySelectAllText => L.Text("SessionDefaults.ApplySelectAll");

    /// <summary>Detaches the localization subscription; called when the page is unloaded.</summary>
    public void Release()
    {
        LocalizationService.Shared.LanguageChanged -= OnLanguageChanged;
    }

    /// <summary>
    /// Removes the stored template so built-in defaults apply again. The page
    /// asks for confirmation before calling this.
    /// </summary>
    public void ResetDefaults()
    {
        _settings.SessionDefaults = null;
        _saveSettings(_settings);
        StatusMessageText = L.Text("SessionDefaults.ResetDone");
        OnPropertyChanged(nameof(HasCustomDefaults));
        OnPropertyChanged(nameof(StatusText));
    }

    /// <summary>Combines the checked categories into one flags value.</summary>
    public SessionDefaultsCategory GetSelectedCategories()
    {
        var categories = SessionDefaultsCategory.None;
        foreach (var category in Categories.Where(item => item.IsSelected))
            categories |= category.Category;
        return categories;
    }

    /// <summary>
    /// Applies the selected categories to every saved session. The page asks
    /// for confirmation before calling this. Returns the updated session count.
    /// </summary>
    public int ApplyToExistingSessions()
    {
        var count = _applyToExistingSessions(GetSelectedCategories());
        StatusMessageText = string.Format(L.Text("SessionDefaults.ApplyDone"), count);
        OnPropertyChanged(nameof(SessionCount));
        OnPropertyChanged(nameof(HasExistingSessions));
        return count;
    }

    /// <summary>Refreshes the status line after the defaults editor closed.</summary>
    public void RefreshAfterDefaultsSaved()
    {
        OnPropertyChanged(nameof(HasCustomDefaults));
        OnPropertyChanged(nameof(StatusText));
        OnPropertyChanged(nameof(SessionCount));
        OnPropertyChanged(nameof(HasExistingSessions));
        StatusMessageText = null;
    }

    private void OnLanguageChanged(object? sender, EventArgs e)
    {
        OnPropertyChanged(nameof(IntroText));
        OnPropertyChanged(nameof(StatusText));
        OnPropertyChanged(nameof(EditText));
        OnPropertyChanged(nameof(ResetText));
        OnPropertyChanged(nameof(ApplyTitleText));
        OnPropertyChanged(nameof(ApplyDescriptionText));
        OnPropertyChanged(nameof(ApplyText));
        OnPropertyChanged(nameof(ApplySelectAllText));
        foreach (var category in Categories)
            category.RefreshLocalization();
    }
}
