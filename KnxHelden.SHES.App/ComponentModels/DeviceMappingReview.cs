using System;
using System.Collections.Generic;
using System.Linq;
using CommunityToolkit.Mvvm.ComponentModel;
using KnxHelden.SHES.Models.Enumerations;
using KnxHelden.SHES.Services.Knx;

namespace KnxHelden.SHES.App.ComponentModels;

public enum ReviewStatus { Clear, Uncertain, Unknown, Conflict, Protected, Manual }
public enum ReviewColumn { Selected, Address, Name, Manufacturer, OrderNumber, Current, Proposal, Source, Confidence, Status, Target }
public sealed record ReviewTypeOption(DeviceType Type, string Label);

public sealed class DeviceReviewRow : ObservableObject
{
    private readonly Func<string, string> text;
    private readonly Action changed;
    private bool selected;
    private bool unlocked;
    private ReviewTypeOption? target;

    public MappingComparison Comparison { get; }
    public MappingDevice Device => Comparison.Device;
    public IReadOnlyList<ReviewTypeOption> Options { get; }
    public string Current { get; }
    public string Proposal { get; }
    public string Source { get; }
    public string Confidence { get; }
    public bool HasChange => target != null && target.Type != Device.CurrentType;
    public bool IsProtected => Device.IsManual || (Device.Status == MappingStatus.Assigned && !Device.Reviewed);
    public bool CanEdit => !IsProtected || unlocked;
    public bool NeedsUnlock => !CanEdit;
    public bool CanSelect => CanEdit && !HasChange && Comparison.Proposal.Status == DeviceTypeStatus.Matched;
    public ReviewStatus Status => !CanEdit ? ReviewStatus.Protected : HasChange ? ReviewStatus.Manual :
        Comparison.Proposal.Status switch
        {
            DeviceTypeStatus.Ambiguous => ReviewStatus.Conflict,
            DeviceTypeStatus.NoMatch => ReviewStatus.Unknown,
            _ when Comparison.Proposal.Confidence == DeviceTypeConfidence.High => ReviewStatus.Clear,
            _ => ReviewStatus.Uncertain
        };

    public string StatusLabel => text("DeviceMapping_Status" + Status);
    public string Symbol => Status switch
    {
        ReviewStatus.Clear => "\uE73E",
        ReviewStatus.Uncertain => "\uE7BA",
        ReviewStatus.Conflict => "\uEA39",
        ReviewStatus.Protected => "\uE72E",
        ReviewStatus.Manual => "\uE70F",
        _ => "\uE897"
    };

    public DeviceReviewRow(MappingComparison comparison, IReadOnlyList<ReviewTypeOption> options,
        Func<string, string> text, Action changed)
    {
        Comparison = comparison;
        Options = options;
        this.text = text;
        this.changed = changed;
        var proposal = comparison.Proposal;
        Current = options.FirstOrDefault(o => o.Type == Device.CurrentType)?.Label ?? Device.CurrentType.ToString();
        if (Device.IsManual) Current = string.Format(text("DeviceMapping_ManualType"), Current);
        Proposal = proposal.Status switch
        {
            DeviceTypeStatus.Matched => options.Single(o => o.Type == proposal.Type).Label,
            DeviceTypeStatus.Ambiguous => text("DeviceMapping_Conflict"),
            _ => text("DeviceMapping_NoProposal")
        };
        Source = text("DeviceReview_Source_" + proposal.Source);
        Confidence = text("DeviceReview_Confidence_" + proposal.Confidence);
        selected = Status == ReviewStatus.Clear && Device.CurrentType == DeviceType.Unknown;
    }

    public bool Selected
    {
        get => selected;
        set
        {
            if (CanSelect && SetProperty(ref selected, value)) changed();
        }
    }

    // The suggestion is a placeholder until the user actually chooses a value.
    public ReviewTypeOption? Target
    {
        get => target;
        set
        {
            // A recycled ComboBox can clear selection while its items change.
            if (value == null || value == target || !CanEdit) return;
            target = value;
            selected = false;
            NotifyEdit();
        }
    }

    public void Unlock()
    {
        if (CanEdit) return;
        unlocked = true;
        NotifyEdit();
    }

    private void NotifyEdit()
    {
        OnPropertyChanged(nameof(Target));
        OnPropertyChanged(nameof(Selected));
        OnPropertyChanged(nameof(CanEdit));
        OnPropertyChanged(nameof(CanSelect));
        OnPropertyChanged(nameof(StatusLabel));
        OnPropertyChanged(nameof(Symbol));
        OnPropertyChanged(nameof(NeedsUnlock));
        changed();
    }

    public string Cell(ReviewColumn column) => column switch
    {
        ReviewColumn.Selected => Selected ? text("DeviceMapping_Checked") : text("DeviceMapping_UncheckedRow"),
        ReviewColumn.Address => Device.Address,
        ReviewColumn.Name => Device.Name,
        ReviewColumn.Manufacturer => Device.Manufacturer,
        ReviewColumn.OrderNumber => Device.OrderNumber,
        ReviewColumn.Current => Current,
        ReviewColumn.Proposal => Proposal,
        ReviewColumn.Source => Source,
        ReviewColumn.Confidence => Confidence,
        ReviewColumn.Status => StatusLabel,
        ReviewColumn.Target => Target?.Label ?? Proposal,
        _ => throw new ArgumentOutOfRangeException(nameof(column))
    };
}

public sealed class DeviceMappingReview
{
    private static readonly ReviewColumn[] Columns = Enum.GetValues<ReviewColumn>();
    public IReadOnlyList<DeviceReviewRow> Rows { get; }
    public IReadOnlyList<DeviceReviewRow> ClearMatches { get; }
    public IReadOnlyList<DeviceReviewRow>? Rework { get; private set; }
    public int SelectedCount => Rows.Count(r => r.Selected);
    public int PendingCount => SelectedCount + Rows.Count(r => r.HasChange);
    private bool selectingAll;
    private void NotifyChange()
    {
        if (!selectingAll) Changed?.Invoke();
    }

    public void SelectAllClear(bool selected)
    {
        if (Rework != null) return;
        selectingAll = true;
        try
        {
            foreach (var row in ClearMatches) row.Selected = selected;
        }
        finally { selectingAll = false; }
        NotifyChange();
    }

    public ReviewColumn? SortColumn { get; private set; }
    public bool Descending { get; private set; }
    public event Action? Changed;

    public DeviceMappingReview(IEnumerable<MappingComparison> results, Func<DeviceType, string> typeLabel,
        Func<string, string> text)
    {
        var options = Enum.GetValues<DeviceType>().Select(t => new ReviewTypeOption(t, typeLabel(t)))
            .OrderBy(o => o.Type != DeviceType.Unknown).ThenBy(o => o.Label).ToArray();
        Rows = results.Select(c => new DeviceReviewRow(c, options, text, NotifyChange)).ToArray();
        ClearMatches = Rows.Where(r => r.Status == ReviewStatus.Clear).ToArray();
    }

    // Freeze the handoff so editing a row does not make it disappear from step 3.
    public void BeginRework() => Rework ??= Rows.Where(r => !r.Selected && !r.HasChange).ToArray();

    public void Sort(ReviewColumn column)
    {
        Descending = column == SortColumn && !Descending;
        SortColumn = column;
    }

    public DeviceReviewRow[] Visible(ReviewStatus? status, string search)
    {
        var term = search.Trim();
        var rows = (Rework ?? Rows).Where(r => (status == null || r.Status == status) &&
            (term.Length == 0 || Columns.Any(c => r.Cell(c).Contains(term, StringComparison.CurrentCultureIgnoreCase))));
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
