using Godot;
using System.Linq;

namespace Smb2Godot;

/// <summary>
/// Over the level and under the numbers: the pictures the port adds to it, and
/// then what the modifiers do to all of it.
/// </summary>
public partial class LevelLook : Node2D
{
    private const string Look = """
        shader_type canvas_item;
        uniform sampler2D screen : hint_screen_texture, filter_nearest, repeat_disable;
        uniform bool mirrored = false;
        uniform bool upside_down = false;
        uniform int colours = 0;
        uniform int effect = 0;
        uniform int dark = 0;
        uniform vec2 size = vec2(256.0, 240.0);
        uniform vec2 light = vec2(128.0, 120.0); // its middle, in pixels
        uniform vec2 from = vec2(0.0);           // where the level is on the screen
        uniform vec2 part = vec2(1.0);

        void fragment() {
            vec2 place = UV;

            if (effect == 1) {
                place.x += sin(UV.y * 25.0 + TIME * 3.0) * 4.0 / size.x;
                place.y += sin(UV.x * 20.0 + TIME * 2.0) * 3.0 / size.y;
            } else if (effect == 2) {
                place = (floor(UV * size / 4.0) * 4.0 + 2.0) / size;
            }

            if (mirrored) { place.x = 1.0 - place.x; }
            if (upside_down) { place.y = 1.0 - place.y; }

            place = clamp(place, vec2(0.002), vec2(0.998));
            vec3 colour = textureLod(screen, from + place * part, 0.0).rgb;
            float grey = dot(colour, vec3(0.299, 0.587, 0.114));

            if (colours == 1) {
                colour = vec3(grey);
            } else if (colours == 2) {
                float shade = floor(clamp(grey, 0.0, 0.999) * 4.0) / 3.0; // four shades of green
                colour = mix(vec3(0.06, 0.22, 0.06), vec3(0.61, 0.74, 0.06), shade);
            } else if (colours == 3) {
                colour = vec3(grey) * vec3(1.07, 0.86, 0.62);
            } else if (colours == 4) {
                colour = vec3(1.0) - colour;
            }

            if (effect == 3) {
                colour *= mod(floor(UV.y * size.y), 2.0) < 1.0 ? 1.0 : 0.7;
            }

            if (dark > 0) {
                float radius = dark == 1 ? 88.0 : 48.0;
                float far = distance(floor(place * size), light);
                colour *= far < radius ? 1.0 : (far < radius + 10.0 ? 0.4 : 0.0);
            }

            COLOR = vec4(colour, 1.0);
        }
        """;

    private readonly ColorRect _over = new() { Visible = false, MouseFilter = Control.MouseFilterEnum.Ignore };
    private readonly ShaderMaterial _look = new() { Shader = new Shader { Code = Look } };
    private Main _main;
    private readonly System.Collections.Generic.Dictionary<string, Texture2D> _portalPictures = new();

    private Texture2D PortalPicture(string name)
    {
        return _portalPictures.TryGetValue(name, out var found) ? found : _portalPictures[name] = GD.Load<Texture2D>("res://portal/" + name + ".png");
    }

    public void Initialize(Main main)
    {
        _main = main;
        TextureFilter = TextureFilterEnum.Nearest;
        _over.Material = _look;
        AddChild(_over);
    }

    /// <summary>After the game made a picture of this size.</summary>
    public void Show(Vector2 origin, Vector2 size)
    {
        Position = origin;
        QueueRedraw();

        var modifiers = _main.Extras.Modifiers;
        _over.Visible = (_main.ShowsLevel || (_over.Visible && _main.HoldsPicture)) && new[] { "flip", "colours", "effect", "dark" }.Any(key => modifiers.Get(key) != 0);

        if (!_over.Visible)
        {
            return;
        }

        var screen = GetViewport().GetVisibleRect().Size;
        var player = _main.Extras.Players().First();
        _over.Size = size;
        _look.SetShaderParameter("size", size);
        _look.SetShaderParameter("from", origin / screen);
        _look.SetShaderParameter("part", size / screen);
        _look.SetShaderParameter("mirrored", modifiers.Mirrored);
        _look.SetShaderParameter("upside_down", modifiers.UpsideDown);
        _look.SetShaderParameter("colours", modifiers.Get("colours"));
        _look.SetShaderParameter("effect", modifiers.Get("effect"));
        _look.SetShaderParameter("dark", modifiers.Get("dark"));
        _look.SetShaderParameter("light", new Vector2(_main.NesLeft + player.X + 8, player.Y + 20));
    }

    public override void _Draw()
    {
        if (_main?.Extras == null || _main.Parts != null) // each view has them in its own picture
        {
            return;
        }

        foreach (var picture in _main.Notes.OfType<Picture>())
        {
            var texture = PixelArt.Get(picture.Name, _main.Settings.VisualStyle);
            var size = texture.GetSize();
            var color = picture.Flash && Engine.GetFramesDrawn() / 3 % 2 == 0 ? new Color(1, 0.4f, 0.4f) : Colors.White;

            // A size below zero turns the picture around.
            var place = new Rect2(new Vector2(_main.NesLeft + picture.X, picture.Y), new Vector2(picture.Flip ? -size.X : size.X, picture.Down ? -size.Y : size.Y));
            DrawTextureRect(texture, place, false, color);
        }

        foreach (var stamps in _main.Notes.OfType<Stamps>())
        {
            foreach (var stamp in stamps.List)
            {
                var texture = PortalPicture(stamp.Name);
                var place = stamp.Place.HasArea() ? stamp.Place : new Rect2(-(texture.GetSize() / 2).Floor(), texture.GetSize());
                DrawSetTransform(new Vector2(_main.NesLeft, 0) + stamp.At, stamp.Angle);

                if (stamp.Part is { } part)
                {
                    DrawTextureRectRegion(texture, place, part, stamp.Light);
                }
                else
                {
                    DrawTextureRect(texture, place, false, stamp.Light);
                }
            }

            DrawSetTransform(Vector2.Zero);
        }
    }
}
