using System.Collections;
using System.Collections.Generic;
using Godot;
using SpaceAutomationSandbox.Construction;

namespace SpaceAutomationSandbox.Core;

/// <summary>Each part's colour where it has no sprite; every nano block (#161), whatever is in it, is nano teal.</summary>
public sealed class PartColors : IReadOnlyDictionary<string, Color>
{
    private static readonly Color Nano = Color.FromHtml(NanoBlocks.Color);
    private readonly Dictionary<string, Color> _colors = new();

    public Color this[string key]
    {
        get => TryGetValue(key, out var c) ? c : throw new KeyNotFoundException(key);
        set => _colors[key] = value;
    }

    public bool TryGetValue(string key, out Color value)
    {
        if (_colors.TryGetValue(key, out value)) return true;
        value = Nano;
        return NanoBlocks.IsNano(key);
    }

    public bool ContainsKey(string key) => TryGetValue(key, out _);
    public IEnumerable<string> Keys => _colors.Keys;
    public IEnumerable<Color> Values => _colors.Values;
    public int Count => _colors.Count;
    public IEnumerator<KeyValuePair<string, Color>> GetEnumerator() => _colors.GetEnumerator();
    IEnumerator IEnumerable.GetEnumerator() => GetEnumerator();
}
