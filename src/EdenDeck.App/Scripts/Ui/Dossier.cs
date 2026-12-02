using Godot;

namespace EdenDeck.App.Ui;

/// <summary>
/// Building blocks of the Photon dossier theme ("light, on record"): hairline crosshairs, indexed
/// section rules, leader lines, Code 128 barcodes generated from real data, line-circle gauges,
/// diagonal hatch for empty or disabled areas and the blinking live dot. Everything is 1 px
/// (2 px when active), square, and drawn in the paper greys; the accent is the signal colour,
/// used for at most a few marks per view. Anything that animates stops while <see cref="Paused"/>
/// (a game is running or the window is in the background).
/// </summary>
public static class Dossier
{
    /// <summary>True while a game runs or the app isn't focused: blinking and rotating marks hold still.</summary>
    public static bool Paused { get; set; }

    /// <summary>paper 3: labels and index numbers (between Line and Dim).</summary>
    public static Color Paper3 => UiTheme.Line.Lerp(UiTheme.Dim, 0.45f);

    /// <summary>A "+" mark centred on <paramref name="c"/>.</summary>
    public static void Cross(CanvasItem ci, Vector2 c, float arm, Color color, float width = 1)
    {
        c = c.Floor() + new Vector2(0.5f, 0.5f);  // pixel-centred: crisp 1 px lines
        ci.DrawLine(c - new Vector2(arm, 0), c + new Vector2(arm + 1, 0), color, width);
        ci.DrawLine(c - new Vector2(0, arm), c + new Vector2(0, arm + 1), color, width);
    }

    /// <summary>"+" marks just outside the four corners of <paramref name="r"/>.</summary>
    public static void Crosses(CanvasItem ci, Rect2 r, float gap, float arm, Color color)
    {
        Cross(ci, r.Position - new Vector2(gap, gap), arm, color);
        Cross(ci, new Vector2(r.End.X + gap, r.Position.Y - gap), arm, color);
        Cross(ci, new Vector2(r.Position.X - gap, r.End.Y + gap), arm, color);
        Cross(ci, r.End + new Vector2(gap, gap), arm, color);
    }

    /// <summary>A dotted leader from x0 to x1 at y (1 px dots every 4 px).</summary>
    public static void Leader(CanvasItem ci, float x0, float x1, float y, Color color)
    {
        y = Mathf.Floor(y);
        for (var x = Mathf.Ceil(x0 / 4) * 4; x < x1; x += 4)
        {
            ci.DrawRect(new Rect2(x, y, 1, 1), color);
        }
    }

    /// <summary>Diagonal hatch (45°, 1 px lines) clipped to <paramref name="r"/>.</summary>
    public static void Hatch(CanvasItem ci, Rect2 r, Color color, float spacing = 6) =>
        HatchLines(r, spacing, (a, b) => ci.DrawLine(a, b, color, 1));

    internal static void HatchLines(Rect2 r, float spacing, Action<Vector2, Vector2> line)
    {
        var w = r.Size.X;
        var h = r.Size.Y;
        for (var k = -h; k < w; k += spacing)
        {
            // Points (X + k + t, EndY - t) for t in the part that stays inside the rect.
            var t0 = Math.Max(0, -k);
            var t1 = Math.Min(h, w - k);
            if (t1 > t0)
            {
                line(new Vector2(r.Position.X + k + t0, r.End.Y - t0), new Vector2(r.Position.X + k + t1, r.End.Y - t1));
            }
        }
    }

    // ---- Code 128 (set B), so every barcode in the theme scans to the text it was made from ----

    private static readonly string[] Patterns =
    [
        "212222", "222122", "222221", "121223", "121322", "131222", "122213", "122312", "132212", "221213",
        "221312", "231212", "112232", "122132", "122231", "113222", "123122", "123221", "223211", "221132",
        "221231", "213212", "223112", "312131", "311222", "321122", "321221", "312212", "322112", "322211",
        "212123", "212321", "232121", "111323", "131123", "131321", "112313", "132113", "132311", "211313",
        "231113", "231311", "112133", "112331", "132131", "113123", "113321", "133121", "313121", "211331",
        "231131", "213113", "213311", "213131", "311123", "311321", "331121", "312113", "312311", "332111",
        "314111", "221411", "431111", "111224", "111422", "121124", "121421", "141122", "141221", "112214",
        "112412", "122114", "122411", "142112", "142211", "241211", "221114", "413111", "241112", "134111",
        "111242", "121142", "121241", "114212", "124112", "124211", "411212", "421112", "421211", "212141",
        "214121", "412121", "111143", "111341", "131141", "114113", "114311", "411113", "411311", "113141",
        "114131", "311141", "411131", "211412", "211214", "211232", "2331112",
    ];

    /// <summary>Modules (true = bar) of a Code 128 B symbol for printable ASCII; other characters become '?'.</summary>
    public static bool[] Code128(string text)
    {
        var values = new List<int> { 104 };
        values.AddRange(text.Select(ch => ch is >= ' ' and <= '~' ? ch - 32 : '?' - 32));
        var check = values[0];
        for (var i = 1; i < values.Count; i++)
        {
            check += values[i] * i;
        }
        values.Add(check % 103);
        values.Add(106);
        var modules = new List<bool>();
        foreach (var v in values)
        {
            var p = Patterns[v];
            for (var j = 0; j < p.Length; j++)
            {
                modules.AddRange(Enumerable.Repeat(j % 2 == 0, p[j] - '0'));
            }
        }
        return modules.ToArray();
    }

    /// <summary>Module count for <paramref name="chars"/> characters (start, data, check, stop).</summary>
    public static int Code128Width(int chars) => 11 * (chars + 2) + 13;

    /// <summary>The trailing part of <paramref name="text"/> that fits in <paramref name="modules"/> modules.</summary>
    public static string FitCode128(string text, float modules)
    {
        var n = text.Length;
        while (n > 1 && Code128Width(n) > modules)
        {
            n--;
        }
        return text[^n..];
    }

    /// <summary>Draws a Code 128 barcode with its top-left at <paramref name="at"/>, 1 module = <paramref name="module"/> px.</summary>
    public static float DrawBarcode(CanvasItem ci, Vector2 at, string text, float height, Color color, float module = 1)
    {
        var bars = Code128(text);
        var x = Mathf.Floor(at.X);
        var i = 0;
        while (i < bars.Length)
        {
            var j = i;
            while (j < bars.Length && bars[j] == bars[i])
            {
                j++;
            }
            if (bars[i])
            {
                ci.DrawRect(new Rect2(x + i * module, Mathf.Floor(at.Y), (j - i) * module, height), color);
            }
            i = j;
        }
        return bars.Length * module;
    }

    // ---- fonts ----

    private static FontFile? _serif;
    private static FontFile? _italic;
    private static FontFile? _mono;
    private static FontFile? _inter;
    private static readonly Dictionary<(int Spacing, int Weight), Font> MonoVariants = new();
    private static Font? _body;

    private static FontFile? Load(ref FontFile? slot, string file)
    {
        if (slot == null)
        {
            var path = "res://Assets/Fonts/" + file;
            slot = ResourceLoader.Exists(path) ? GD.Load<FontFile>(path) : null;
        }
        return slot;
    }

    private static Font Fallback => new SystemFont { FontNames = ["JetBrains Mono", "DejaVu Sans Mono", "monospace"] };

    /// <summary>Inter (SIL OFL 1.1): body text.</summary>
    public static Font Body => _body ??= Load(ref _inter, "Inter.ttf") is { } f
        ? new FontVariation
        {
            BaseFont = f,
            VariationOpentype = new Godot.Collections.Dictionary
            {
                [TextServerManager.GetPrimaryInterface().NameToTag("wght")] = 420,
                [TextServerManager.GetPrimaryInterface().NameToTag("opsz")] = 18,
            },
            Fallbacks = [Mono(0)],
        }
        : Fallback;

    /// <summary>Instrument Serif (SIL OFL 1.1): names, clocks, headlines.</summary>
    public static Font Serif => Load(ref _serif, "InstrumentSerif-Regular.ttf") is { } f ? f : Body;

    /// <summary>Instrument Serif Italic: one-line status sentences.</summary>
    public static Font Italic => Load(ref _italic, "InstrumentSerif-Italic.ttf") is { } f ? f : Body;

    /// <summary>JetBrains Mono (SIL OFL 1.1) with extra tracking in px (caps labels use about .2 em).</summary>
    public static Font Mono(int spacing, int weight = 450)
    {
        if (MonoVariants.TryGetValue((spacing, weight), out var font))
        {
            return font;
        }
        font = Load(ref _mono, "JetBrainsMono.ttf") is { } f
            ? new FontVariation
            {
                BaseFont = f,
                SpacingGlyph = spacing,
                VariationOpentype = new Godot.Collections.Dictionary { [TextServerManager.GetPrimaryInterface().NameToTag("wght")] = weight },
            }
            : Fallback;
        MonoVariants[(spacing, weight)] = font;
        return font;
    }

    /// <summary>A mono caps label tracked at .2 em, the dossier's labelling voice.</summary>
    public static Label Caps(string text, int size, Color? color = null)
    {
        var l = UiTheme.Label(text.ToUpperInvariant(), size, color ?? Paper3);
        l.AddThemeFontOverride("font", Mono(Mathf.RoundToInt(size * 0.2f)));
        return l;
    }

    /// <summary>An italic serif status line.</summary>
    public static Label Status(string text, int size, Color? color = null, bool wrap = false)
    {
        var l = UiTheme.Label(text, size, color ?? UiTheme.Dim, wrap);
        l.AddThemeFontOverride("font", Italic);
        return l;
    }

    public static void ReleaseFonts()
    {
        foreach (var f in MonoVariants.Values)
        {
            f.Dispose();
        }
        MonoVariants.Clear();
        _body?.Dispose();
        _body = null;
        _serif = _italic = _mono = _inter = null;
    }
}

/// <summary>
/// A StyleBox for empty, disabled or reserved areas: flat fill, 1 px diagonal hatch and a
/// hairline frame.
/// </summary>
public partial class HatchBox : StyleBox
{
    public Color Fill { get; set; }
    public Color Lines { get; set; }
    public Color Border { get; set; }
    public float Spacing { get; set; } = 6;

    public HatchBox()
    {
        ContentMarginLeft = ContentMarginRight = 18;
        ContentMarginTop = ContentMarginBottom = 10;
    }

    public override void _Draw(Rid toCanvasItem, Rect2 rect)
    {
        if (Fill.A > 0)
        {
            RenderingServer.CanvasItemAddRect(toCanvasItem, rect, Fill);
        }
        var inner = rect.Grow(-1);
        Dossier.HatchLines(inner, Spacing, (a, b) => RenderingServer.CanvasItemAddLine(toCanvasItem, a, b, Lines, 1));
        if (Border.A > 0)
        {
            var r = new Rect2(rect.Position.Floor() + new Vector2(0.5f, 0.5f), rect.Size.Floor() - Vector2.One);
            RenderingServer.CanvasItemAddPolyline(toCanvasItem,
                [r.Position, new Vector2(r.End.X, r.Position.Y), r.End, new Vector2(r.Position.X, r.End.Y), r.Position],
                [Border], 1);
        }
    }
}

/// <summary>
/// Indexed section header: a two-digit number, the label in mono caps and a 1 px rule running
/// to the right edge. The number is the header's position among its siblings, so it is always
/// in order without the page counting.
/// </summary>
public partial class IndexedSection : Control
{
    private readonly string _text;

    public IndexedSection(string text)
    {
        _text = text.ToUpperInvariant();
        CustomMinimumSize = new Vector2(0, 38);
        SizeFlagsHorizontal = SizeFlags.ExpandFill;
        MouseFilter = MouseFilterEnum.Ignore;
        Resized += QueueRedraw;
    }

    private int Index()
    {
        var n = 1;
        foreach (var c in GetParent()?.GetChildren() ?? [])
        {
            if (c == this)
            {
                break;
            }
            if (c is IndexedSection)
            {
                n++;
            }
        }
        return n;
    }

    public override void _Draw()
    {
        const int size = 13;
        var spacing = Mathf.RoundToInt(size * 0.2f);
        var font = Dossier.Mono(spacing);
        var y = Size.Y - 9;
        var num = Index().ToString("00");
        DrawString(font, new Vector2(0, y), num, HorizontalAlignment.Left, -1, size, Dossier.Paper3);
        var x = font.GetStringSize(num, HorizontalAlignment.Left, -1, size).X + 18;
        DrawString(font, new Vector2(x, y), _text, HorizontalAlignment.Left, -1, size, UiTheme.Dim);
        x += font.GetStringSize(_text, HorizontalAlignment.Left, -1, size).X + 14;
        var ruleY = Mathf.Floor(y - 5) + 0.5f;
        if (x < Size.X)
        {
            DrawLine(new Vector2(x, ruleY), new Vector2(Size.X, ruleY), UiTheme.Line, 1);
        }
    }
}

/// <summary>A Code 128 barcode of real data (a version, a title id) with the text printed beneath.</summary>
public partial class Barcode : Control
{
    private readonly string _text;
    private readonly float _height;
    private readonly bool _caption;
    private readonly HorizontalAlignment _align;

    public Barcode(string text, float height = 22, bool caption = true, HorizontalAlignment align = HorizontalAlignment.Left)
    {
        _text = text;
        _height = height;
        _caption = caption;
        _align = align;
        MouseFilter = MouseFilterEnum.Ignore;
        CustomMinimumSize = new Vector2(Dossier.Code128Width(text.Length), height + (caption ? 16 : 0));
        Resized += QueueRedraw;
    }

    public override void _Draw()
    {
        var w = Dossier.Code128Width(_text.Length);
        var x = _align == HorizontalAlignment.Right ? Size.X - w : 0;
        Dossier.DrawBarcode(this, new Vector2(x, 0), _text, _height, UiTheme.Dim with { A = 0.85f });
        if (_caption)
        {
            const int size = 9;
            var font = Dossier.Mono(2);
            var tw = font.GetStringSize(_text, HorizontalAlignment.Left, -1, size).X;
            var tx = _align == HorizontalAlignment.Right ? Size.X - tw : 0;
            DrawString(font, new Vector2(tx, _height + 13), _text, HorizontalAlignment.Left, -1, size, Dossier.Paper3);
        }
    }
}

/// <summary>The live dot: a small signal-coloured square that step-blinks at 0.5 Hz (1 s on, 1 s off).</summary>
public partial class LiveDot : Control
{
    private double _t;
    private bool _on = true;

    public LiveDot()
    {
        MouseFilter = MouseFilterEnum.Ignore;
        CustomMinimumSize = new Vector2(8, 8);
        SizeFlagsVertical = SizeFlags.ShrinkCenter;
    }

    public override void _Process(double delta)
    {
        if (Dossier.Paused || !Anim.Enabled || !IsVisibleInTree())
        {
            if (!_on)
            {
                _on = true;
                QueueRedraw();
            }
            return;
        }
        _t += delta;
        var on = _t % 2 < 1;
        if (on != _on)
        {
            _on = on;
            QueueRedraw();
        }
    }

    public override void _Draw()
    {
        if (_on)
        {
            DrawRect(new Rect2(Vector2.Zero, new Vector2(7, 7)), UiTheme.Accent);
        }
    }
}

/// <summary>
/// Line-circle gauge: a 1 px ring with degree ticks, a 2 px progress arc and the value in mono.
/// Indeterminate, one tick layer rotates (stops while paused).
/// </summary>
public partial class RingGauge : Control
{
    private double _value = -1;
    private float _spin;

    public RingGauge()
    {
        MouseFilter = MouseFilterEnum.Ignore;
        CustomMinimumSize = new Vector2(132, 132);
        SizeFlagsHorizontal = SizeFlags.ShrinkCenter;
    }

    /// <summary>0..1, or negative for "working, no estimate".</summary>
    public double Value
    {
        get => _value;
        set
        {
            _value = value;
            QueueRedraw();
        }
    }

    public override void _Process(double delta)
    {
        if (_value >= 0 || Dossier.Paused || !Anim.Enabled || !IsVisibleInTree())
        {
            return;
        }
        _spin = (_spin + (float)delta * 0.6f) % Mathf.Tau;
        QueueRedraw();
    }

    public override void _Draw()
    {
        var c = Size / 2;
        var r = Mathf.Min(Size.X, Size.Y) / 2 - 12;
        DrawArc(c, r, 0, Mathf.Tau, 96, UiTheme.Line, 1, true);
        DrawArc(c, r * 0.62f, 0, Mathf.Tau, 64, UiTheme.Line, 1, true);
        // Degree ticks every 10°, longer every 90°.
        for (var i = 0; i < 36; i++)
        {
            var a = i * Mathf.Tau / 36 + (_value < 0 ? _spin : 0);
            var dir = new Vector2(Mathf.Cos(a), Mathf.Sin(a));
            var len = i % 9 == 0 ? 8 : 4;
            DrawLine(c + dir * (r + 3), c + dir * (r + 3 + len), i % 9 == 0 ? UiTheme.Dim : Dossier.Paper3, 1, true);
        }
        var font = Dossier.Mono(1);
        if (_value >= 0)
        {
            var end = -Mathf.Pi / 2 + Mathf.Tau * (float)Math.Clamp(_value, 0, 1);
            DrawArc(c, r, -Mathf.Pi / 2, end, 96, UiTheme.Text, 2, true);
            var dir = new Vector2(Mathf.Cos(end), Mathf.Sin(end));
            DrawRect(new Rect2(c + dir * r - new Vector2(3, 3), new Vector2(6, 6)), UiTheme.Accent);
            var text = $"{Math.Round(_value * 100)}%";
            var ts = font.GetStringSize(text, HorizontalAlignment.Left, -1, 20);
            DrawString(font, c + new Vector2(-ts.X / 2, 7), text, HorizontalAlignment.Left, -1, 20, UiTheme.Text);
        }
        else
        {
            // A ray sweeping the inner ring.
            var dir = new Vector2(Mathf.Cos(_spin * 2), Mathf.Sin(_spin * 2));
            DrawLine(c, c + dir * r * 0.62f, UiTheme.Text, 1, true);
            DrawRect(new Rect2(c + dir * r * 0.62f - new Vector2(2.5f, 2.5f), new Vector2(5, 5)), UiTheme.Accent);
        }
    }
}

/// <summary>
/// Page furniture behind everything: "+" marks at the screen's corners and a ghost word (the
/// current tab, outlined, at 5 % opacity).
/// </summary>
public partial class DossierChrome : Control
{
    private readonly Label _ghost;

    public DossierChrome()
    {
        MouseFilter = MouseFilterEnum.Ignore;
        SetAnchorsAndOffsetsPreset(LayoutPreset.FullRect);
        _ghost = new Label { MouseFilter = MouseFilterEnum.Ignore, HorizontalAlignment = HorizontalAlignment.Right };
        _ghost.AddThemeFontOverride("font", Dossier.Serif);
        _ghost.AddThemeFontSizeOverride("font_size", 260);
        _ghost.AddThemeColorOverride("font_color", Colors.Transparent);
        _ghost.AddThemeColorOverride("font_outline_color", UiTheme.Text with { A = 0.05f });
        _ghost.AddThemeConstantOverride("outline_size", 2);
        _ghost.SetAnchorsAndOffsetsPreset(LayoutPreset.BottomRight);
        _ghost.GrowHorizontal = GrowDirection.Begin;
        _ghost.GrowVertical = GrowDirection.Begin;
        _ghost.OffsetRight = -28;
        _ghost.OffsetBottom = 70;
        AddChild(_ghost);
        Resized += QueueRedraw;
    }

    /// <summary>The ghost word (the tab's name); crossfades when it changes.</summary>
    public void SetWord(string word)
    {
        if (_ghost.Text == word)
        {
            return;
        }
        if (!Anim.Enabled || !IsInsideTree() || _ghost.Text == "")
        {
            _ghost.Text = word;
            return;
        }
        var t = CreateTween();
        t.TweenProperty(_ghost, "modulate:a", 0f, Anim.Fast);
        t.TweenCallback(Callable.From(() => _ghost.Text = word));
        t.TweenProperty(_ghost, "modulate:a", 1f, Anim.Slow);
    }

    public override void _Draw()
    {
        const float inset = 14;
        var col = UiTheme.Line.Lightened(0.15f);
        Dossier.Cross(this, new Vector2(inset, inset), 6, col);
        Dossier.Cross(this, new Vector2(Size.X - inset - 1, inset), 6, col);
        Dossier.Cross(this, new Vector2(inset, Size.Y - inset - 1), 6, col);
        Dossier.Cross(this, new Vector2(Size.X - inset - 1, Size.Y - inset - 1), 6, col);
    }
}

/// <summary>Draws "+" crosshairs just outside its parent's corners (cards, overlays).</summary>
public partial class CornerMarks : Control
{
    public CornerMarks()
    {
        MouseFilter = MouseFilterEnum.Ignore;
        SetAnchorsAndOffsetsPreset(LayoutPreset.FullRect);
        Resized += QueueRedraw;
    }

    public override void _Draw()
    {
        // Containers inset their children by the content margins: mark the parent's own corners.
        var box = GetParentControl() is { } p ? new Rect2(-Position, p.Size) : new Rect2(Vector2.Zero, Size);
        Dossier.Crosses(this, box, 8, 5, UiTheme.Dim);
    }
}
