using System;
using System.Globalization;
using System.Linq;

namespace KnxHelden.SHES.Models.Entities.Knx;

public enum GroupAddressStyle { ThreeLevel, TwoLevel, Free }

internal static class KnxNumbers
{
    internal static bool TrySplit(string input, char separator, int[] limits, out int[] values)
    {
        var parts = input?.Split(separator);
        values = new int[limits.Length];
        if (parts?.Length != limits.Length) return false;
        for (int i = 0; i < parts.Length; i++)
            if (!int.TryParse(parts[i], NumberStyles.None, CultureInfo.InvariantCulture, out values[i])
                || values[i] > limits[i]) return false;
        return true;
    }

    internal static int Check(int number, int max, string name, int min = 0) =>
        number >= min && number <= max ? number : throw new ArgumentOutOfRangeException(name);
}

public readonly record struct KnxIndividualAddress
{
    public ushort Value { get; }
    public int Area => Value >> 12;
    public int Line => (Value >> 8) & 15;
    public int Participant => Value & 255;

    public KnxIndividualAddress(ushort value) => Value = value;

    public KnxIndividualAddress(int area, int line, int participant) =>
        Value = (ushort)((KnxNumbers.Check(area, 15, nameof(area)) << 12)
            | (KnxNumbers.Check(line, 15, nameof(line)) << 8)
            | KnxNumbers.Check(participant, 255, nameof(participant)));

    public static bool TryParse(string input, out KnxIndividualAddress address)
    {
        var valid = KnxNumbers.TrySplit(input, '.', [15, 15, 255], out var parts);
        address = valid ? new(parts[0], parts[1], parts[2]) : default;
        return valid;
    }

    public override string ToString() => FormattableString.Invariant($"{Area}.{Line}.{Participant}");
}

public readonly record struct KnxGroupAddressValue
{
    public int Value { get; }

    public KnxGroupAddressValue(int value) => Value = KnxNumbers.Check(value, 65535, nameof(value), 1);

    public static bool TryParse(string input, out KnxGroupAddressValue address)
    {
        address = default;
        if (input is null) return false;
        int[] limits = input.Count(c => c == '/') switch
        {
            0 => [65535],
            1 => [31, 2047],
            _ => [31, 7, 255]
        };
        if (!KnxNumbers.TrySplit(input, '/', limits, out var parts)) return false;
        int value = parts.Length switch
        {
            1 => parts[0],
            2 => (parts[0] << 11) | parts[1],
            _ => (parts[0] << 11) | (parts[1] << 8) | parts[2]
        };
        if (value == 0) return false;
        address = new(value);
        return true;
    }

    public string Format(GroupAddressStyle style) => style switch
    {
        GroupAddressStyle.ThreeLevel => FormattableString.Invariant($"{Value >> 11}/{(Value >> 8) & 7}/{Value & 255}"),
        GroupAddressStyle.TwoLevel => FormattableString.Invariant($"{Value >> 11}/{Value & 2047}"),
        GroupAddressStyle.Free => Value.ToString(CultureInfo.InvariantCulture),
        _ => throw new ArgumentOutOfRangeException(nameof(style))
    };

    public override string ToString() => Format(GroupAddressStyle.ThreeLevel);
}

public readonly record struct KnxDptId
{
    public int Main { get; }
    public int? Sub { get; }

    public KnxDptId(int main, int? sub = null)
    {
        Main = KnxNumbers.Check(main, 65535, nameof(main), 1);
        Sub = sub.HasValue ? KnxNumbers.Check(sub.Value, 65535, nameof(sub)) : null;
    }

    public static bool TryParse(string input, out KnxDptId id)
    {
        id = default;
        if (input is null) return false;
        bool etsSub = input.StartsWith("DPST-", StringComparison.OrdinalIgnoreCase);
        bool etsMain = input.StartsWith("DPT-", StringComparison.OrdinalIgnoreCase);
        string number = etsSub ? input[5..] : etsMain ? input[4..] : input;
        bool hasSub = etsSub || (!etsMain && number.Contains('.'));
        if (!KnxNumbers.TrySplit(number, etsSub ? '-' : '.', hasSub ? [65535, 65535] : [65535], out var parts)
            || parts[0] == 0) return false;
        id = new(parts[0], hasSub ? parts[1] : null);
        return true;
    }

    public override string ToString() => Sub.HasValue
        ? FormattableString.Invariant($"{Main}.{Sub.Value:D3}")
        : Main.ToString(CultureInfo.InvariantCulture);
}
