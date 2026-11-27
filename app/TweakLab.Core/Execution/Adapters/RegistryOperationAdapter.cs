using System;
using System.Globalization;
using Microsoft.Win32;
using TweakLab.Core.Probes;
using TweakLab.SafetyEngine;

namespace TweakLab.Core.Execution.Adapters;

public sealed class RegistryOperationAdapter : IOperationAdapter
{
    public bool CanHandle(string opType)
    {
        return string.Equals(opType, "registry", StringComparison.OrdinalIgnoreCase) ||
               string.Equals(opType, "policy", StringComparison.OrdinalIgnoreCase) ||
               string.Equals(opType, "service", StringComparison.OrdinalIgnoreCase);
    }

    public CapturedValue ReadState(OperationSpec op)
    {
        if (!WindowsReadOnlyStateProbe.TryParseRegistryPath(op.TargetPath, out RegistryHive hive, out string subKey))
        {
            return new CapturedValue
            {
                ExistedBefore = false,
                Value = null,
                ValueType = op.ValueType ?? "String",
                VerifiedTargetState = false
            };
        }

        using RegistryKey baseKey = RegistryKey.OpenBaseKey(hive, RegistryView.Registry64);
        using RegistryKey key = baseKey.OpenSubKey(subKey, writable: false);
        if (key == null)
        {
            return new CapturedValue
            {
                ExistedBefore = false,
                Value = null,
                ValueType = op.ValueType ?? "String",
                VerifiedTargetState = false
            };
        }

        object existing = key.GetValue(op.ValueName, null, RegistryValueOptions.DoNotExpandEnvironmentNames);
        if (existing == null)
        {
            return new CapturedValue
            {
                ExistedBefore = false,
                Value = null,
                ValueType = op.ValueType ?? "String",
                VerifiedTargetState = false
            };
        }

        RegistryValueKind kind = key.GetValueKind(op.ValueName);
        string serialized = existing switch
        {
            string[] arr => string.Join("\n", arr),
            byte[] bytes => BitConverter.ToString(bytes),
            _ => existing.ToString() ?? string.Empty
        };

        return new CapturedValue
        {
            ExistedBefore = true,
            Value = serialized,
            ValueType = kind.ToString(),
            VerifiedTargetState = string.Equals(serialized, NormalizeTargetValue(op.TargetValue), StringComparison.OrdinalIgnoreCase)
        };
    }

    public void ApplyOperation(OperationSpec op)
    {
        if (!WindowsReadOnlyStateProbe.TryParseRegistryPath(op.TargetPath, out RegistryHive hive, out string subKey))
        {
            throw new NotSupportedException($"Registry path '{op.TargetPath}' must start with HKLM\\ or HKCU\\.");
        }

        string targetVal = NormalizeTargetValue(op.TargetValue);
        using RegistryKey baseKey = RegistryKey.OpenBaseKey(hive, RegistryView.Registry64);
        if (targetVal.Equals("<Absent>", StringComparison.OrdinalIgnoreCase) ||
            targetVal.Equals("<Delete>", StringComparison.OrdinalIgnoreCase))
        {
            using RegistryKey delKey = baseKey.OpenSubKey(subKey, writable: true);
            delKey?.DeleteValue(op.ValueName, throwOnMissingValue: false);
            return;
        }

        using RegistryKey writeKey = baseKey.CreateSubKey(subKey, writable: true)
            ?? throw new InvalidOperationException($"Unable to open or create registry key '{op.TargetPath}'.");

        RegistryValueKind kind = ParseValueKind(op.ValueType);
        object converted = ConvertToRegistryValue(targetVal, kind);
        writeKey.SetValue(op.ValueName, converted, kind);
    }

    public bool VerifyOperation(OperationSpec op)
    {
        CapturedValue cv = ReadState(op);
        string targetVal = NormalizeTargetValue(op.TargetValue);
        if (targetVal.Equals("<Absent>", StringComparison.OrdinalIgnoreCase) ||
            targetVal.Equals("<Delete>", StringComparison.OrdinalIgnoreCase))
        {
            return !cv.ExistedBefore;
        }
        return cv.ExistedBefore && string.Equals(cv.Value, targetVal, StringComparison.OrdinalIgnoreCase);
    }

    public void RestoreSnapshot(OperationSnapshot opSnap)
    {
        if (!WindowsReadOnlyStateProbe.TryParseRegistryPath(opSnap.TargetPath, out RegistryHive hive, out string subKey))
        {
            throw new NotSupportedException($"Registry rollback does not support path '{opSnap.TargetPath}'.");
        }

        using RegistryKey baseKey = RegistryKey.OpenBaseKey(hive, RegistryView.Registry64);
        if (!opSnap.ExistedBefore)
        {
            using RegistryKey key = baseKey.OpenSubKey(subKey, writable: true);
            key?.DeleteValue(opSnap.ValueName, throwOnMissingValue: false);
        }
        else
        {
            using RegistryKey key = baseKey.CreateSubKey(subKey, writable: true)
                ?? throw new InvalidOperationException($"Unable to restore registry key '{opSnap.TargetPath}'.");
            RegistryValueKind kind = ParseValueKind(opSnap.OriginalType);
            object restored = ConvertToRegistryValue(opSnap.OriginalValue ?? string.Empty, kind);
            key.SetValue(opSnap.ValueName, restored, kind);
        }
    }

    private static string NormalizeTargetValue(string raw)
    {
        if (string.IsNullOrEmpty(raw)) return string.Empty;
        int parenIdx = raw.IndexOf('(');
        if (parenIdx > 0 && !raw.StartsWith("<", StringComparison.Ordinal))
        {
            return raw.Substring(0, parenIdx).Trim();
        }
        return raw.Trim();
    }

    private static RegistryValueKind ParseValueKind(string valueType)
    {
        if (string.IsNullOrWhiteSpace(valueType)) return RegistryValueKind.String;
        return valueType.Trim().ToLowerInvariant() switch
        {
            "dword" => RegistryValueKind.DWord,
            "qword" => RegistryValueKind.QWord,
            "multistring" => RegistryValueKind.MultiString,
            "expandstring" => RegistryValueKind.ExpandString,
            "binary" => RegistryValueKind.Binary,
            _ => RegistryValueKind.String
        };
    }

    private static object ConvertToRegistryValue(string value, RegistryValueKind kind)
    {
        switch (kind)
        {
            case RegistryValueKind.DWord:
                if (value.StartsWith("0x", StringComparison.OrdinalIgnoreCase))
                    return unchecked((int)uint.Parse(value.Substring(2), NumberStyles.HexNumber, CultureInfo.InvariantCulture));
                return int.Parse(value, CultureInfo.InvariantCulture);
            case RegistryValueKind.QWord:
                if (value.StartsWith("0x", StringComparison.OrdinalIgnoreCase))
                    return unchecked((long)ulong.Parse(value.Substring(2), NumberStyles.HexNumber, CultureInfo.InvariantCulture));
                return long.Parse(value, CultureInfo.InvariantCulture);
            case RegistryValueKind.MultiString:
                return value.Split(new[] { '\n', '\r' }, StringSplitOptions.RemoveEmptyEntries);
            default:
                return value;
        }
    }
}
