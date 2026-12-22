namespace KnxHelden.SHES.Knx;

public enum KnxFindingKind
{
    UnusedAddress, MissingType, IncompatibleTypes, DifferentSubtypes, IncompatibleSize,
    UnlinkedObject, DisabledCommunication, AmbiguousSignals, DuplicateObjectNumber
}

public enum KnxFunctionKind { Switching, Dimming, Blinds, Heating }
public enum KnxSignalRole
{
    Switch, SwitchState, DimRelative, Brightness, BrightnessState,
    Move, Stop, Position, PositionState, MovementState, Setpoint, SetpointState, Temperature
}

public sealed record KnxFinding(KnxFindingKind Kind, string InstallationId, string? AddressId,
    string? DeviceId = null, string? ObjectId = null);

public sealed record KnxSignal(string InstallationId, string DeviceId, string? ChannelId, string ObjectId,
    string AddressId, KnxSignalRole Role, EtsDatapointType Type, bool IsSending, string? FunctionText);

public sealed record KnxFunctionSuggestion(string InstallationId, string DeviceId, string? ChannelId,
    KnxFunctionKind Kind, IReadOnlyList<KnxSignal> Signals);

public sealed record KnxAnalysis(IReadOnlyList<KnxFinding> Findings, IReadOnlyList<KnxSignal> Signals,
    IReadOnlyList<KnxFunctionSuggestion> Suggestions)
{
    public static KnxAnalysis Empty { get; } = new([], [], []);
}

public static class KnxAnalyzer
{
    private sealed record Endpoint(EtsDevice Device, EtsComObject Object, EtsAssociation Link);

    public static KnxAnalysis Analyze(EtsProject project)
    {
        var findings = new List<KnxFinding>();
        var signals = new List<KnxSignal>();
        var suggestions = new List<KnxFunctionSuggestion>();
        foreach (var site in project.Installations)
        {
            var endpoints = site.Devices.SelectMany(d => d.Objects.SelectMany(o =>
                o.Associations.Select(a => new Endpoint(d, o, a)))).ToLookup(e => e.Link.GroupAddressId);
            var ambiguous = new HashSet<(string Device, string Object)>();
            foreach (var device in site.Devices)
            {
                foreach (var group in device.Objects.GroupBy(o => o.Number).Where(g => g.Skip(1).Any()))
                    foreach (var obj in group)
                    {
                        ambiguous.Add((device.Id, obj.Id));
                        findings.Add(new(KnxFindingKind.DuplicateObjectNumber, site.Id, null, device.Id, obj.Id));
                    }
                foreach (var obj in device.Objects)
                    if (obj.Associations.Count == 0)
                        findings.Add(new(KnxFindingKind.UnlinkedObject, site.Id, null, device.Id, obj.Id));
            }

            var local = new List<KnxSignal>();
            foreach (var address in site.GroupAddresses)
            {
                var links = endpoints[address.Id].ToArray();
                if (links.Length == 0)
                {
                    findings.Add(new(KnxFindingKind.UnusedAddress, site.Id, address.Id));
                    continue;
                }
                CheckAddress(site.Id, address, links, findings, local);
            }
            local.RemoveAll(s => ambiguous.Contains((s.DeviceId, s.ObjectId)));
            signals.AddRange(local);
            GroupSignals(site, local, findings, suggestions);
        }
        return new(findings.AsReadOnly(), signals.AsReadOnly(), suggestions.AsReadOnly());
    }

    // A type list represents alternatives. An unspecified subtype accepts any subtype of that main type.
    private static void CheckAddress(string site, EtsGroupAddress address, Endpoint[] links,
        List<KnxFinding> findings, List<KnxSignal> signals)
    {
        var sets = links.Select(e => e.Object.DatapointTypes).Prepend(address.DatapointTypes)
            .Where(s => s.Count > 0).ToArray();
        var candidates = sets.SelectMany(s => s).Distinct().Where(t =>
            sets.All(set => set.Any(x => x.Main == t.Main && (x.Sub == null || x.Sub == t.Sub)))).ToArray();
        var sizes = links.Select(e => e.Object.BitLength).Where(n => n.HasValue).Distinct().ToArray();
        var conflict = sizes.Length > 1 || (sizes.Length == 1 && candidates.Length > 0 &&
            candidates.All(t => ExpectedBits(t.Main) is int bits && bits != sizes[0]));
        if (conflict) findings.Add(new(KnxFindingKind.IncompatibleSize, site, address.Id));
        if (sets.Length == 0)
            findings.Add(new(KnxFindingKind.MissingType, site, address.Id));
        else if (candidates.Length == 0)
        {
            var commonMain = sets[0].Any(t => sets.All(set => set.Any(x => x.Main == t.Main)));
            findings.Add(new(commonMain ? KnxFindingKind.DifferentSubtypes : KnxFindingKind.IncompatibleTypes,
                site, address.Id));
        }
        foreach (var e in links)
        {
            var o = e.Object;
            if (o.Communication == false)
            {
                findings.Add(new(KnxFindingKind.DisabledCommunication, site, address.Id, e.Device.Id, o.Id));
                continue;
            }
            if (conflict || candidates.Length != 1 || candidates[0].Sub == null) continue;
            var type = candidates[0];
            if (Classify(o, e.Link, type, address.Name) is KnxSignalRole role)
                signals.Add(new(site, e.Device.Id, o.ChannelId, o.Id, address.Id, role, type,
                    e.Link.IsSending, o.FunctionText));
        }
    }

    private static int? ExpectedBits(int main) => main switch
    {
        1 => 1, 2 => 2, 3 => 4, 4 or 5 or 6 or 17 or 18 or 20 => 8,
        7 or 8 or 9 => 16, 10 or 11 => 24, 12 or 13 or 14 => 32, 16 => 112, 19 => 64, _ => null
    };

    private static KnxSignalRole? Classify(EtsComObject obj, EtsAssociation link, EtsDatapointType type, string? name)
    {
        var text = $"{obj.FunctionText} {name}".ToLowerInvariant();
        bool Has(params string[] words) => words.Any(text.Contains);
        var status = Has("status", "satus", "state", "feedback", "rückmeld", "rueckmeld", "anzeige");
        var send = link.IsSending && obj.Transmit == true;
        var write = obj.Write == true && !status;
        return (type.Main, type.Sub) switch
        {
            (1, 1) when Has("stop", "stopp") && write => KnxSignalRole.Stop,
            (1, 11) when send && Has("on/off", "an/aus", "ein/aus", "schalt") => KnxSignalRole.SwitchState,
            (1, 1) when send && status => KnxSignalRole.SwitchState,
            (1, 1) when write => KnxSignalRole.Switch,
            (3, 7) when write => KnxSignalRole.DimRelative,
            (1, 8) when write => KnxSignalRole.Move,
            (1, 9) or (1, 17) when write && Has("stop", "slat", "lamell", "step") => KnxSignalRole.Stop,
            (1, 11) when send && Has("movement", "verfahr", "bewegung") => KnxSignalRole.MovementState,
            (5, 1) when Has("dimm", "dim ", "brightness", "helligkeit") && send && status => KnxSignalRole.BrightnessState,
            (5, 1) when Has("dimm", "dim ", "brightness", "helligkeit") && write => KnxSignalRole.Brightness,
            (5, 1) when Has("position", "jalous", "shutter", "rollladen") && send && status => KnxSignalRole.PositionState,
            (5, 1) when Has("position", "jalous", "shutter", "rollladen") && write => KnxSignalRole.Position,
            (9, 1) when Has("sollwert", "setpoint", "set point", "solltemperatur") && send && status => KnxSignalRole.SetpointState,
            (9, 1) when Has("sollwert", "setpoint", "set point", "solltemperatur") && write => KnxSignalRole.Setpoint,
            (9, 1) when Has("isttemperatur", "istwert", "messwert", "meßwert", "actual temperature") && send => KnxSignalRole.Temperature,
            _ => null
        };
    }

    private static void GroupSignals(EtsInstallation site, List<KnxSignal> signals, List<KnxFinding> findings,
        List<KnxFunctionSuggestion> suggestions)
    {
        // Never merge unrelated objects solely because both lack a channel.
        foreach (var group in signals.GroupBy(s => (s.DeviceId, s.ChannelId, Object: s.ChannelId == null ? s.ObjectId : null)))
        {
            var dim = group.Any(s => s.Role is KnxSignalRole.DimRelative or KnxSignalRole.Brightness);
            foreach (var family in group.GroupBy(s => s.Role switch
            {
                KnxSignalRole.Switch or KnxSignalRole.SwitchState when !dim => KnxFunctionKind.Switching,
                KnxSignalRole.Setpoint or KnxSignalRole.SetpointState or KnxSignalRole.Temperature => KnxFunctionKind.Heating,
                KnxSignalRole.Move or KnxSignalRole.Stop or KnxSignalRole.Position or KnxSignalRole.PositionState
                    or KnxSignalRole.MovementState => KnxFunctionKind.Blinds,
                _ => KnxFunctionKind.Dimming
            }))
            {
                bool Has(KnxSignalRole role) => family.Any(s => s.Role == role);
                var command = family.Key switch
                {
                    KnxFunctionKind.Switching => Has(KnxSignalRole.Switch),
                    KnxFunctionKind.Dimming => dim,
                    KnxFunctionKind.Blinds => Has(KnxSignalRole.Move),
                    _ => Has(KnxSignalRole.Setpoint)
                };
                if (!command) continue;
                // Multiple addresses on one object can include central commands. Keep every link
                // without selecting a target. Distinct objects with the same role require review.
                var duplicates = family.GroupBy(s => s.Role)
                    .Where(g => g.Select(s => s.ObjectId).Distinct().Skip(1).Any()).SelectMany(g => g).ToArray();
                if (duplicates.Length > 0)
                {
                    foreach (var s in duplicates)
                        findings.Add(new(KnxFindingKind.AmbiguousSignals, site.Id, s.AddressId, s.DeviceId, s.ObjectId));
                    continue;
                }
                suggestions.Add(new(site.Id, group.Key.DeviceId, group.Key.ChannelId, family.Key, family.ToArray()));
            }
        }
    }
}
