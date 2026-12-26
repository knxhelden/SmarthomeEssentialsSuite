using System;
using System.Collections.Generic;
using System.Linq;
using CommunityToolkit.Mvvm.ComponentModel;
using KnxHelden.SHES.Models.Enumerations;
using KnxHelden.SHES.Services.Knx;

namespace KnxHelden.SHES.App.ComponentModels;

public enum ReviewColumn { Address, Name, Current, Target }
public sealed record ReviewTypeOption(DeviceType Type, string Label);

public sealed class DeviceReviewRow : ObservableObject
{
    private readonly Action changed;
    private ReviewTypeOption target;

    public MappingComparison Comparison { get; }
    public MappingDevice Device => Comparison.Device;
    public IReadOnlyList<ReviewTypeOption> Options { get; }
    public string Current { get; }
    public bool HasChange => target.Type != Device.CurrentType && (!IsAutomatic || target.Type != DeviceType.Unknown);
    public bool IsAutomatic { get; }
    public bool UsesProposal => IsAutomatic && target.Type == Comparison.Proposal.Type;

    public DeviceReviewRow(MappingComparison comparison, IReadOnlyList<ReviewTypeOption> options,
        Func<string, string> text, Action changed)
    {
        Comparison = comparison;
        Options = options;
        this.changed = changed;
        var proposal = comparison.Proposal;
        Current = options.FirstOrDefault(o => o.Type == Device.CurrentType)?.Label ?? Device.CurrentType.ToString();
        if (Device.IsManual) Current = string.Format(text("DeviceMapping_ManualType"), Current);
        var requiresManualReview = Device.IsManual || (Device.Status == MappingStatus.Assigned && !Device.Reviewed);
        IsAutomatic = !requiresManualReview && proposal.Status == DeviceTypeStatus.Matched &&
            proposal.Confidence == DeviceTypeConfidence.High &&
            (Device.CurrentType == DeviceType.Unknown || Device.CurrentType == proposal.Type);
        target = options.Single(o => o.Type == (IsAutomatic ? proposal.Type : Device.CurrentType));
    }

    public ReviewTypeOption Target
    {
        get => target;
        set
        {
            // A recycled ComboBox can clear selection while its items change.
            if (value != null && SetProperty(ref target, value)) changed();
        }
    }

    public string Cell(ReviewColumn column) => column switch
    {
        ReviewColumn.Address => Device.Address,
        ReviewColumn.Name => Device.Name,
        ReviewColumn.Current => Current,
        ReviewColumn.Target => target.Label,
        _ => throw new ArgumentOutOfRangeException(nameof(column))
    };
}

public sealed class DeviceMappingReview
{
    private static readonly ReviewColumn[] Columns = Enum.GetValues<ReviewColumn>();
    public IReadOnlyList<DeviceReviewRow> Rows { get; }
    public IReadOnlyList<DeviceReviewRow> ClearMatches { get; }
    public IReadOnlyList<DeviceReviewRow>? Rework { get; private set; }
    public int PendingCount => Rows.Count(r => r.HasChange);
    public ReviewColumn? SortColumn { get; private set; }
    public bool Descending { get; private set; }
    public event Action? Changed;

    public DeviceMappingReview(IEnumerable<MappingComparison> results, Func<DeviceType, string> typeLabel,
        Func<string, string> text)
    {
        var options = Enum.GetValues<DeviceType>().Select(t => new ReviewTypeOption(t, typeLabel(t)))
            .OrderBy(o => o.Label, StringComparer.CurrentCultureIgnoreCase).ToArray();
        Rows = results.Select(c => new DeviceReviewRow(c, options, text, () => Changed?.Invoke())).ToArray();
        ClearMatches = Rows.Where(r => r.IsAutomatic).ToArray();
    }

    // Freeze the handoff so editing a row does not make it disappear from step 3.
    public void BeginRework() => Rework ??= Rows.Where(r => !r.IsAutomatic).ToArray();

    public void Sort(ReviewColumn column)
    {
        Descending = column == SortColumn && !Descending;
        SortColumn = column;
    }

    public DeviceReviewRow[] Visible(string search)
    {
        var term = search.Trim();
        var rows = (Rework ?? Rows).Where(r => term.Length == 0 || Columns.Any(c => r.Cell(c).Contains(term, StringComparison.CurrentCultureIgnoreCase)));
        if (SortColumn is { } column)
        {
            string Key(DeviceReviewRow row) => column == ReviewColumn.Address
                ? string.Join(".", row.Device.Address.Split('.').Select(part => part.PadLeft(3, '0')))
                : row.Cell(column);
            rows = Descending ? rows.OrderByDescending(Key, StringComparer.CurrentCultureIgnoreCase)
                : rows.OrderBy(Key, StringComparer.CurrentCultureIgnoreCase);
        }
        return rows.ToArray();
    }
}
