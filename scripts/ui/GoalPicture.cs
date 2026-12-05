using Godot;

namespace SpaceAutomationSandbox.UI;

/// <summary>A goal's picture (#188), grey and filled with its colour from the bottom up to a share: the Kardashev totem's levels, and the goals.</summary>
public partial class GoalPicture : Control
{
    private readonly TextureRect _colour;
    private readonly Control _clip;
    private readonly float _size;

    public GoalPicture(string id, float size)
    {
        _size = size;
        CustomMinimumSize = new Vector2(size, size);
        MouseFilter = MouseFilterEnum.Pass;
        AddChild(Picture(Load(id + "_grey")));
        _clip = new Control { ClipContents = true, MouseFilter = MouseFilterEnum.Ignore };
        AddChild(_clip);
        _clip.AddChild(_colour = Picture(Load(id)));
        SetFill(0);
    }

    public GoalPicture() : this("type_one", 96) { }

    /// <summary>0: all grey; 1: all colour.</summary>
    public void SetFill(double share)
    {
        var h = (float)Mathf.Clamp(share, 0, 1) * _size;
        _clip.Position = new Vector2(0, _size - h);
        _clip.Size = new Vector2(_size, h);
        _colour.Position = new Vector2(0, -(_size - h));
    }

    public static Texture2D? Load(string name)
    {
        var path = $"res://assets/art/goals/{name}.png";
        return ResourceLoader.Exists(path) ? GD.Load<Texture2D>(path) : null;
    }

    private TextureRect Picture(Texture2D? texture) => new()
    {
        Texture = texture, Size = new Vector2(_size, _size), CustomMinimumSize = new Vector2(_size, _size), ExpandMode = TextureRect.ExpandModeEnum.IgnoreSize,
        StretchMode = TextureRect.StretchModeEnum.Scale, TextureFilter = TextureFilterEnum.Nearest, MouseFilter = MouseFilterEnum.Ignore,
    };
}
