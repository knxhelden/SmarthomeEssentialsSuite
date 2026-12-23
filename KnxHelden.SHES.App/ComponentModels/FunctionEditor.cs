using KnxHelden.SHES.Models.Entities.Knx;
using KnxHelden.SHES.Models.Observables;
using System;
using System.Threading.Tasks;

namespace KnxHelden.SHES.App.ComponentModels;

public sealed class FunctionEditor(StructureFunction initial, Func<StructureFunction, Task> save)
{
    public StructureFunction Value { get; private set; } = initial;
    public bool SaveFailed { get; private set; }

    public async Task<bool> CommitAsync(string name, string description, StandardFunctionType type)
    {
        if (string.IsNullOrWhiteSpace(name)) return false;
        var edit = Value with
        {
            Name = name.Trim(),
            Description = string.IsNullOrWhiteSpace(description) ? null : description,
            StandardType = type
        };
        if (edit == Value && !SaveFailed) return false;

        // Publish the snapshot before awaiting so Enter and LostFocus share one write.
        Value = edit;
        SaveFailed = false;
        try
        {
            await save(edit);
            return ReferenceEquals(Value, edit);
        }
        catch (Exception ex)
        {
            System.Diagnostics.Debug.WriteLine(ex);
            if (ReferenceEquals(Value, edit)) SaveFailed = true;
            return false;
        }
    }
}
