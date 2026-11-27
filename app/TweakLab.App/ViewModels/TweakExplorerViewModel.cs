using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Linq;
using TweakLab.App.Converters;
using TweakLab.App.Infrastructure;

namespace TweakLab.App.ViewModels;

public sealed record FilterChoice(string Value, string Label);

public sealed class TweakExplorerViewModel : ObservableObject
{
    private readonly List<TweakItemViewModel> _allScopeItems;
    private readonly Action<TweakItemViewModel> _probeAction;
    private readonly Action<TweakItemViewModel> _preflightAction;
    private readonly Action<TweakItemViewModel> _applyAction;
    private readonly Action<TweakItemViewModel> _rollbackAction;

    private string _searchQuery = string.Empty;
    private string _selectedCategory = "All";
    private string _selectedTier = "All";
    private string _selectedEvidence = "All";
    private TweakItemViewModel _selectedTweak;
    private string _actionFeedback = "Выберите твик из списка, чтобы увидеть описание, текущее состояние, риски и план отката.";

    public TweakExplorerViewModel(
        string title,
        string subtitle,
        IEnumerable<TweakItemViewModel> scopedItems,
        Action<TweakItemViewModel> probeAction,
        Action<TweakItemViewModel> preflightAction,
        Action<TweakItemViewModel> applyAction,
        Action<TweakItemViewModel> rollbackAction,
        string bannerText = null)
    {
        Title = title;
        Subtitle = subtitle;
        BannerText = bannerText ?? string.Empty;
        _allScopeItems = scopedItems.ToList();
        _probeAction = probeAction;
        _preflightAction = preflightAction;
        _applyAction = applyAction;
        _rollbackAction = rollbackAction;

        Categories = new List<string> { "All" };
        Categories.AddRange(_allScopeItems.Select(x => x.Category).Distinct().OrderBy(x => x));
        CategoryChoices = Categories
            .Select(c => new FilterChoice(c, CategoryToLabelConverter.Translate(c)))
            .ToList();

        Tiers = new List<string>
        {
            "All",
            "tier1_recommended",
            "tier2_conditional",
            "tier3_experimental",
            "tier4_blocked"
        };
        TierChoices = new List<FilterChoice>
        {
            new("All", "Все эшелоны"),
            new("tier1_recommended", "Эшелон 1 • Рекомендуемый"),
            new("tier2_conditional", "Эшелон 2 • Условный"),
            new("tier3_experimental", "Эшелон 3 • Экспериментальный"),
            new("tier4_blocked", "Эшелон 4 • Заблокирован")
        };

        EvidenceLevels = new List<string> { "All", "A", "B", "C", "D", "E" };
        EvidenceChoices = new List<FilterChoice>
        {
            new("All", "Все уровни"),
            new("A", "Уровень A"),
            new("B", "Уровень B"),
            new("C", "Уровень C"),
            new("D", "Уровень D"),
            new("E", "Уровень E")
        };

        ProbeSelectedCommand = new RelayCommand(() =>
        {
            if (SelectedTweak != null) _probeAction?.Invoke(SelectedTweak);
        }, () => SelectedTweak != null);

        TestPreflightCommand = new RelayCommand(() =>
        {
            if (SelectedTweak != null) _preflightAction?.Invoke(SelectedTweak);
        }, () => SelectedTweak != null);

        ApplySelectedCommand = new RelayCommand(() =>
        {
            if (SelectedTweak != null) _applyAction?.Invoke(SelectedTweak);
        }, () => SelectedTweak != null);

        RollbackSelectedCommand = new RelayCommand(() =>
        {
            if (SelectedTweak != null) _rollbackAction?.Invoke(SelectedTweak);
        }, () => SelectedTweak != null);

        ApplyFilter();
    }

    public string Title { get; }
    public string Subtitle { get; }
    public string BannerText { get; }
    public bool HasBanner => !string.IsNullOrWhiteSpace(BannerText);

    public List<string> Categories { get; }
    public List<string> Tiers { get; }
    public List<string> EvidenceLevels { get; }

    public List<FilterChoice> CategoryChoices { get; }
    public List<FilterChoice> TierChoices { get; }
    public List<FilterChoice> EvidenceChoices { get; }

    public ObservableCollection<TweakItemViewModel> FilteredTweaks { get; } = new();

    public string SearchQuery
    {
        get => _searchQuery;
        set
        {
            if (SetProperty(ref _searchQuery, value))
                ApplyFilter();
        }
    }

    public string SelectedCategory
    {
        get => _selectedCategory;
        set
        {
            if (SetProperty(ref _selectedCategory, value))
            {
                OnPropertyChanged(nameof(SelectedCategoryChoice));
                ApplyFilter();
            }
        }
    }

    public FilterChoice SelectedCategoryChoice
    {
        get => CategoryChoices.FirstOrDefault(c => string.Equals(c.Value, _selectedCategory, StringComparison.OrdinalIgnoreCase)) ?? CategoryChoices[0];
        set { if (value != null) SelectedCategory = value.Value; }
    }

    public string SelectedTier
    {
        get => _selectedTier;
        set
        {
            if (SetProperty(ref _selectedTier, value))
            {
                OnPropertyChanged(nameof(SelectedTierChoice));
                ApplyFilter();
            }
        }
    }

    public FilterChoice SelectedTierChoice
    {
        get => TierChoices.FirstOrDefault(t => string.Equals(t.Value, _selectedTier, StringComparison.OrdinalIgnoreCase)) ?? TierChoices[0];
        set { if (value != null) SelectedTier = value.Value; }
    }

    public string SelectedEvidence
    {
        get => _selectedEvidence;
        set
        {
            if (SetProperty(ref _selectedEvidence, value))
            {
                OnPropertyChanged(nameof(SelectedEvidenceChoice));
                ApplyFilter();
            }
        }
    }

    public FilterChoice SelectedEvidenceChoice
    {
        get => EvidenceChoices.FirstOrDefault(e => string.Equals(e.Value, _selectedEvidence, StringComparison.OrdinalIgnoreCase)) ?? EvidenceChoices[0];
        set { if (value != null) SelectedEvidence = value.Value; }
    }

    public TweakItemViewModel SelectedTweak
    {
        get => _selectedTweak;
        set
        {
            if (SetProperty(ref _selectedTweak, value))
            {
                ProbeSelectedCommand.RaiseCanExecuteChanged();
                TestPreflightCommand.RaiseCanExecuteChanged();
                ApplySelectedCommand.RaiseCanExecuteChanged();
                RollbackSelectedCommand.RaiseCanExecuteChanged();
                if (_selectedTweak != null)
                {
                    _probeAction?.Invoke(_selectedTweak);
                    _preflightAction?.Invoke(_selectedTweak);
                }
            }
        }
    }

    public string ActionFeedback
    {
        get => _actionFeedback;
        set => SetProperty(ref _actionFeedback, value);
    }

    public int TotalCount => _allScopeItems.Count;
    public int FilteredCount => FilteredTweaks.Count;

    public RelayCommand ProbeSelectedCommand { get; }
    public RelayCommand TestPreflightCommand { get; }
    public RelayCommand ApplySelectedCommand { get; }
    public RelayCommand RollbackSelectedCommand { get; }

    public void ApplyFilter()
    {
        string q = (_searchQuery ?? string.Empty).Trim();
        IEnumerable<TweakItemViewModel> query = _allScopeItems;

        if (!string.IsNullOrWhiteSpace(q))
        {
            query = query.Where(t =>
                t.Id.Contains(q, StringComparison.OrdinalIgnoreCase) ||
                t.Name.Contains(q, StringComparison.OrdinalIgnoreCase) ||
                t.Description.Contains(q, StringComparison.OrdinalIgnoreCase));
        }

        if (!string.Equals(_selectedCategory, "All", StringComparison.OrdinalIgnoreCase))
            query = query.Where(t => string.Equals(t.Category, _selectedCategory, StringComparison.OrdinalIgnoreCase));

        if (!string.Equals(_selectedTier, "All", StringComparison.OrdinalIgnoreCase))
            query = query.Where(t => string.Equals(t.ProfileTier, _selectedTier, StringComparison.OrdinalIgnoreCase));

        if (!string.Equals(_selectedEvidence, "All", StringComparison.OrdinalIgnoreCase))
            query = query.Where(t => string.Equals(t.EvidenceLevel, _selectedEvidence, StringComparison.OrdinalIgnoreCase));

        string prevId = SelectedTweak?.Id;
        FilteredTweaks.Clear();
        foreach (TweakItemViewModel item in query)
        {
            FilteredTweaks.Add(item);
        }

        OnPropertyChanged(nameof(FilteredCount));
        if (prevId != null)
        {
            SelectedTweak = FilteredTweaks.FirstOrDefault(x => x.Id == prevId) ?? FilteredTweaks.FirstOrDefault();
        }
        else
        {
            SelectedTweak = FilteredTweaks.FirstOrDefault();
        }
    }
}
