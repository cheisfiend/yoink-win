namespace Yoink.App.ViewModels;

/// <summary>
/// A dropdown entry. Screen readers and type-to-select read ToString(), so it returns the visible label.
/// </summary>
public sealed record PickerOption(object Value, string Label)
{
    public override string ToString() => Label;
}
