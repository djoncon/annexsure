namespace AnnexureTools.Tests;

/// <summary>A stand-in for the screen that fails, once, on the first line holding the words given: a fault nobody expected, in the middle of a command.</summary>
public sealed class FaultyWriter : StringWriter
{
    readonly string _on;
    bool _done;
    public FaultyWriter(string on) => _on = on;
    public override void WriteLine(string? value)
    {
        if (!_done && value != null && value.Contains(_on)) { _done = true; throw new InvalidOperationException("an invented fault (test)"); }
        base.WriteLine(value);
    }
}
