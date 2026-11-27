using System.Collections.Generic;
using TweakLab.App.Infrastructure;
using TweakLab.Core.Models;
using TweakLab.SafetyEngine;

namespace TweakLab.App.ViewModels;

public sealed class TweakItemViewModel : ObservableObject
{
    private TweakCurrentState _currentState = new() { Status = "Unknown", DisplayValue = "Не проверено" };
    private PreflightResult _lastPreflight;
    private bool _isAppliedInSession;

    public TweakItemViewModel(TweakCatalogItem model)
    {
        Model = model;
        SafetySpec = model.ToSafetySpec();
    }

    public TweakCatalogItem Model { get; }
    public TweakSpec SafetySpec { get; }

    public string Id => Model.Id;
    public string Name => Model.Name;
    public string Category => Model.Category;
    public string Description => Model.Description;
    public string TechnicalRationale => Model.TechnicalRationale;
    public string MechanismSummary => Model.MechanismSummary;
    public string DefaultState => Model.DefaultState;
    public string TargetState => Model.TargetState;
    public string VerificationMethod => Model.VerificationMethod;
    public string RollbackMethod => Model.RollbackMethod;
    public string WindowsCompatibility => Model.WindowsCompatibility;
    public string RiskLevel => Model.RiskLevel;
    public string RisksDetail => Model.RisksDetail;
    public string UtilityClassification => Model.UtilityClassification;
    public string EvidenceLevel => Model.EvidenceLevel;
    public string ProfileTier => Model.ProfileTier;
    public bool RecommendedProfileEligible => Model.RecommendedProfileEligible;
    public bool IsProtectedSecurityBoundary => Model.IsProtectedSecurityBoundary;
    public bool RequiresReboot => Model.RequiresReboot;
    public bool RequiresAdmin => Model.RequiresAdmin;
    public List<OperationSpec> Operations => Model.Operations;
    public List<TweakSourceRef> Sources => Model.Sources;
    public List<TweakDocRef> References => Model.References;
    public string DependenciesSummary => Model.Dependencies.Count > 0 ? string.Join(", ", Model.Dependencies) : "Нет";
    public string ConflictsSummary => Model.Conflicts.Count > 0 ? string.Join(", ", Model.Conflicts) : "Нет";
    public string SourcesSummary => Model.Sources.Count > 0
        ? string.Join(", ", Model.Sources.ConvertAll(s => $"{s.ProjectId} ({s.SourceFileRef})"))
        : "Встроенный аудит";

    public string EvidenceBadge => $"Доказательность {EvidenceLevel}";
    public string RebootBadge => RequiresReboot ? "Нужна перезагрузка" : "Без перезагрузки";
    public bool IsBlockedByPolicy => IsProtectedSecurityBoundary || ProfileTier == "tier4_blocked";

    public TweakCurrentState CurrentState
    {
        get => _currentState;
        set
        {
            if (SetProperty(ref _currentState, value))
            {
                OnPropertyChanged(nameof(CurrentStatusText));
                OnPropertyChanged(nameof(CurrentValueText));
            }
        }
    }

    public string CurrentStatusText => _currentState?.Status ?? "Unknown";
    public string CurrentValueText => _currentState?.DisplayValue ?? "Не проверено";

    public PreflightResult LastPreflight
    {
        get => _lastPreflight;
        set
        {
            if (SetProperty(ref _lastPreflight, value))
            {
                OnPropertyChanged(nameof(PreflightSummary));
            }
        }
    }

    public string PreflightSummary
    {
        get
        {
            if (_lastPreflight == null) return "Проверка безопасности ещё не выполнялась.";
            if (_lastPreflight.Allowed)
            {
                return _lastPreflight.Warnings.Count > 0
                    ? "РАЗРЕШЕНО (с предупреждениями): " + string.Join(" | ", _lastPreflight.Warnings)
                    : "РАЗРЕШЕНО: все проверки Safety Engine пройдены.";
            }
            return "ЗАБЛОКИРОВАНО: " + string.Join(" | ", _lastPreflight.BlockingReasons);
        }
    }

    public bool IsAppliedInSession
    {
        get => _isAppliedInSession;
        set => SetProperty(ref _isAppliedInSession, value);
    }
}
