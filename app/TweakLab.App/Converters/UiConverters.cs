using System;
using System.Globalization;
using System.Windows;
using System.Windows.Data;
using System.Windows.Media;

namespace TweakLab.App.Converters;

public sealed class BoolToVisibilityConverter : IValueConverter
{
    public object Convert(object value, Type targetType, object parameter, CultureInfo culture)
    {
        bool flag = value is bool b && b;
        return flag ? Visibility.Visible : Visibility.Collapsed;
    }

    public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture)
        => value is Visibility v && v == Visibility.Visible;
}

public sealed class InverseBoolToVisibilityConverter : IValueConverter
{
    public object Convert(object value, Type targetType, object parameter, CultureInfo culture)
    {
        bool flag = value is bool b && b;
        return flag ? Visibility.Collapsed : Visibility.Visible;
    }

    public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture)
        => value is Visibility v && v != Visibility.Visible;
}

public sealed class NullToVisibilityConverter : IValueConverter
{
    public object Convert(object value, Type targetType, object parameter, CultureInfo culture)
        => value == null ? Visibility.Collapsed : Visibility.Visible;

    public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture)
        => Binding.DoNothing;
}

public sealed class InverseBoolConverter : IValueConverter
{
    public object Convert(object value, Type targetType, object parameter, CultureInfo culture)
        => !(value is bool b && b);

    public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture)
        => !(value is bool b && b);
}

public sealed class TierToBrushConverter : IValueConverter
{
    private static readonly SolidColorBrush Tier1 = CreateFrozen("#2ECC71");
    private static readonly SolidColorBrush Tier2 = CreateFrozen("#3B82F6");
    private static readonly SolidColorBrush Tier3 = CreateFrozen("#F59E0B");
    private static readonly SolidColorBrush Tier4 = CreateFrozen("#EF4444");
    private static readonly SolidColorBrush Fallback = CreateFrozen("#64748B");

    public object Convert(object value, Type targetType, object parameter, CultureInfo culture)
    {
        return (value as string)?.ToLowerInvariant() switch
        {
            "tier1_recommended" => Tier1,
            "tier2_conditional" => Tier2,
            "tier3_experimental" => Tier3,
            "tier4_blocked" => Tier4,
            _ => Fallback
        };
    }

    public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture)
        => Binding.DoNothing;

    private static SolidColorBrush CreateFrozen(string hex)
    {
        var b = new SolidColorBrush((Color)ColorConverter.ConvertFromString(hex));
        b.Freeze();
        return b;
    }
}

public sealed class TierToLabelConverter : IValueConverter
{
    public object Convert(object value, Type targetType, object parameter, CultureInfo culture)
    {
        return (value as string)?.ToLowerInvariant() switch
        {
            "tier1_recommended" => "Эшелон 1 • Рекомендуемый",
            "tier2_conditional" => "Эшелон 2 • Условный",
            "tier3_experimental" => "Эшелон 3 • Экспериментальный",
            "tier4_blocked" => "Эшелон 4 • Заблокирован",
            _ => value?.ToString() ?? string.Empty
        };
    }

    public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture)
        => Binding.DoNothing;
}

public sealed class RiskToBrushConverter : IValueConverter
{
    private static readonly SolidColorBrush NoneBrush = CreateFrozen("#2ECC71");
    private static readonly SolidColorBrush LowBrush = CreateFrozen("#38BDF8");
    private static readonly SolidColorBrush MedBrush = CreateFrozen("#F59E0B");
    private static readonly SolidColorBrush HighBrush = CreateFrozen("#EF4444");

    public object Convert(object value, Type targetType, object parameter, CultureInfo culture)
    {
        return (value as string)?.ToLowerInvariant() switch
        {
            "none" => NoneBrush,
            "low" => LowBrush,
            "medium" => MedBrush,
            "high" or "critical" => HighBrush,
            _ => MedBrush
        };
    }

    public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture)
        => Binding.DoNothing;

    private static SolidColorBrush CreateFrozen(string hex)
    {
        var b = new SolidColorBrush((Color)ColorConverter.ConvertFromString(hex));
        b.Freeze();
        return b;
    }
}

public sealed class RiskToLabelConverter : IValueConverter
{
    public object Convert(object value, Type targetType, object parameter, CultureInfo culture)
    {
        return (value as string)?.ToLowerInvariant() switch
        {
            "none" => "Риск: Нет",
            "low" => "Риск: Низкий",
            "medium" => "Риск: Средний",
            "high" => "Риск: Высокий",
            "critical" => "Риск: Критический",
            _ => $"Риск: {value}"
        };
    }

    public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture)
        => Binding.DoNothing;
}

public sealed class ClassificationToLabelConverter : IValueConverter
{
    public object Convert(object value, Type targetType, object parameter, CultureInfo culture)
    {
        return (value as string)?.ToLowerInvariant() switch
        {
            "confirmed_benefit" => "Подтверждённая польза",
            "conditional_benefit" => "Условная польза",
            "unproven_hypothesis" => "Недоказанная гипотеза",
            "neutral" => "Нейтральное",
            "useless" => "Бесполезное",
            "potentially_harmful" => "Потенциально вредное",
            _ => value?.ToString() ?? string.Empty
        };
    }

    public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture)
        => Binding.DoNothing;
}

public sealed class CategoryToLabelConverter : IValueConverter
{
    public object Convert(object value, Type targetType, object parameter, CultureInfo culture)
    {
        return Translate(value as string);
    }

    public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture)
        => Binding.DoNothing;

    public static string Translate(string raw)
    {
        if (string.IsNullOrWhiteSpace(raw)) return string.Empty;
        return raw.Trim() switch
        {
            "All" => "Все категории",
            "Windows Core" => "Ядро Windows",
            "Gaming" => "Игры",
            "CPU" => "Процессор (CPU)",
            "GPU" => "Видеокарта (GPU)",
            "RAM" => "Память (RAM)",
            "Storage" => "Накопители",
            "Network" => "Сеть",
            "Input Latency" => "Задержка ввода",
            "Services" => "Службы",
            "Startup" => "Автозагрузка",
            "Debloat" => "Очистка (Debloat)",
            "Privacy" => "Конфиденциальность",
            "Maintenance" => "Обслуживание",
            _ => raw
        };
    }
}

public sealed class CurrentStateToLabelConverter : IValueConverter
{
    public object Convert(object value, Type targetType, object parameter, CultureInfo culture)
    {
        return (value as string) switch
        {
            "MatchesTarget" => "Применён (целевое значение)",
            "DefaultOrNotApplied" => "По умолчанию / не применён",
            "Absent" => "Параметр отсутствует",
            "ElevationRequired" => "Нужны права администратора",
            "UnsupportedInReadOnly" => "Проверка при запуске",
            "Unknown" => "Не проверено",
            _ => value?.ToString() ?? "Неизвестно"
        };
    }

    public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture)
        => Binding.DoNothing;
}

public sealed class ActionToLabelConverter : IValueConverter
{
    public object Convert(object value, Type targetType, object parameter, CultureInfo culture)
    {
        return (value as string)?.ToLowerInvariant() switch
        {
            "apply" => "Применение",
            "rollback" => "Откат",
            "verify" => "Проверка",
            _ => value?.ToString() ?? string.Empty
        };
    }

    public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture)
        => Binding.DoNothing;
}

public sealed class ExecutionStatusToLabelConverter : IValueConverter
{
    public object Convert(object value, Type targetType, object parameter, CultureInfo culture)
    {
        return (value as string)?.ToLowerInvariant() switch
        {
            "success" => "Успешно",
            "blocked" => "Заблокировано",
            "reverted" or "rolled_back" => "Откачено",
            "failed" => "Ошибка",
            _ => value?.ToString() ?? string.Empty
        };
    }

    public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture)
        => Binding.DoNothing;
}

public sealed class StatusToBrushConverter : IValueConverter
{
    private static readonly SolidColorBrush OkBrush = CreateFrozen("#2ECC71");
    private static readonly SolidColorBrush WarnBrush = CreateFrozen("#F59E0B");
    private static readonly SolidColorBrush ErrBrush = CreateFrozen("#EF4444");
    private static readonly SolidColorBrush InfoBrush = CreateFrozen("#4CC2FF");

    public object Convert(object value, Type targetType, object parameter, CultureInfo culture)
    {
        if (value is bool b) return b ? OkBrush : ErrBrush;

        return (value as string)?.ToLowerInvariant() switch
        {
            "success" or "matchestarget" or "dryrun" => OkBrush,
            "reverted" or "baselineonly" or "absent" or "defaultornotapplied" => WarnBrush,
            "blocked" or "failed" or "elevationrequired" => ErrBrush,
            _ => InfoBrush
        };
    }

    public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture)
        => Binding.DoNothing;

    private static SolidColorBrush CreateFrozen(string hex)
    {
        var b = new SolidColorBrush((Color)ColorConverter.ConvertFromString(hex));
        b.Freeze();
        return b;
    }
}

public sealed class ModeToBrushConverter : IValueConverter
{
    private static readonly SolidColorBrush LiveBrush = CreateFrozen("#EF4444");
    private static readonly SolidColorBrush SafeBrush = CreateFrozen("#2ECC71");

    public object Convert(object value, Type targetType, object parameter, CultureInfo culture)
        => value is bool live && live ? LiveBrush : SafeBrush;

    public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture)
        => Binding.DoNothing;

    private static SolidColorBrush CreateFrozen(string hex)
    {
        var b = new SolidColorBrush((Color)ColorConverter.ConvertFromString(hex));
        b.Freeze();
        return b;
    }
}

public sealed class ModeToBgBrushConverter : IValueConverter
{
    private static readonly SolidColorBrush LiveBg = CreateFrozen("#3A171B");
    private static readonly SolidColorBrush SafeBg = CreateFrozen("#162A22");

    public object Convert(object value, Type targetType, object parameter, CultureInfo culture)
        => value is bool live && live ? LiveBg : SafeBg;

    public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture)
        => Binding.DoNothing;

    private static SolidColorBrush CreateFrozen(string hex)
    {
        var b = new SolidColorBrush((Color)ColorConverter.ConvertFromString(hex));
        b.Freeze();
        return b;
    }
}
