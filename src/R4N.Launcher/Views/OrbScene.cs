using System.ComponentModel;
using System.Diagnostics;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Media3D;
using R4N.Launcher.Core.Library;
using R4N.Launcher.Services;
using R4N.Launcher.ViewModels;

namespace R4N.Launcher.Views;

/// <summary>The one 3D scene of the Library: glass balls on a shared, frozen sphere mesh, drawn behind the real buttons
/// and the page heroes that own them. Each ball is two models: the screen inside, which turns, and the glass around it,
/// whose lights stay where the room's lights are; that difference is what makes the inside look deep. Centres come from
/// the arranged elements after every layout, so a ball is always exactly under its button. Without hardware 3D the same
/// two layers are drawn as still discs and everything else keeps working.</summary>
public sealed class OrbScene : Grid
{
    private const double Rise = 220, HoverIn = 160, HoverOut = 140, PressTime = 70, TravelTime = 230;
    private static readonly MeshGeometry3D Sphere = BuildSphere(), Quad = BuildQuad();
    private static readonly Material? GlassMaterial = LayerMaterial(OrbArt.Glass), CastMaterial = LayerMaterial(OrbArt.Cast);

    private readonly Viewport3D? _view;
    private readonly StillLayer? _still;
    private readonly HashSet<string> _presented = new(StringComparer.Ordinal);
    private readonly OrthographicCamera _camera = new() { LookDirection = new Vector3D(0, 0, -1), UpDirection = new Vector3D(0, 1, 0) };
    private readonly Model3DGroup _casts = new(), _balls = new();
    private readonly List<IOrbHost> _hosts = [];
    private readonly Dictionary<string, Ball> _byId = new(StringComparer.Ordinal);
    private readonly Stopwatch _clock = Stopwatch.StartNew();
    private bool _running;
    private double _awakeUntil;

    /// <summary>"3d", or why the balls are still ("tier 0", "software rendering").</summary>
    public static string Mode { get; } = Decide();
    public static bool Is3D => Mode.StartsWith("3d", StringComparison.Ordinal);

    /// <summary>Hardware only. The build's own screenshots run without a graphics card and ask for the mesh explicitly;
    /// such a run is labelled and never counts as proof of hardware rendering.</summary>
    private static string Decide()
    {
        if (Environment.GetEnvironmentVariable("R4N_LAUNCHER_FORCE3D") == "1") return RenderCapability.Tier >> 16 == 0 ? "3d forced in software" : "3d";
        if (RenderOptions.ProcessRenderMode == RenderMode.SoftwareOnly) return "static: software rendering is set";
        return RenderCapability.Tier >> 16 == 0 ? "static: no hardware rendering (tier 0)" : "3d";
    }

    public OrbScene()
    {
        IsHitTestVisible = false;
        ClipToBounds = true;
        if (Is3D && GlassMaterial is not null)
        {
            var root = new Model3DGroup();
            root.Children.Add(new AmbientLight(Colors.White));      // the light is in the layers; this shows them as they are
            root.Children.Add(_casts);
            root.Children.Add(_balls);
            _view = new Viewport3D { Camera = _camera, IsHitTestVisible = false, ClipToBounds = false };
            _view.Children.Add(new ModelVisual3D { Content = root });
            Children.Add(_view);
        }
        else Children.Add(_still = new StillLayer());
        LayoutUpdated += (_, _) => { if (IsVisible && _hosts.Count > 0) Sync(); };
        IsVisibleChanged += (_, _) => { if (IsVisible) Wake(); else Stop(); };
        Unloaded += (_, _) => Stop();
    }

    /// <summary>Where balls may show (the scrolling area); null: everywhere.</summary>
    public FrameworkElement? ClipHost { get; set; }

    public static OrbScene? For(DependencyObject d)
    {
        for (var x = d; x is not null; x = VisualTreeHelper.GetParent(x)) if (x is PluginsView v) return v.OrbStage;
        return null;
    }

    public void Add(IOrbHost h) { if (!_hosts.Contains(h)) _hosts.Add(h); Wake(); }
    public void Remove(IOrbHost h) { _hosts.Remove(h); _prune = true; Wake(); }
    private bool _prune;

    /// <summary>Runs the frame clock until nothing moves (at least <paramref name="ms"/>, while a page still arrives).</summary>
    public void Wake(double ms = 0)
    {
        _awakeUntil = Math.Max(_awakeUntil, Now + ms);
        if (_running || !IsVisible) return;
        _running = true;
        CompositionTarget.Rendering += OnFrame;
    }

    private void Stop() { if (_running) { _running = false; CompositionTarget.Rendering -= OnFrame; } }
    private double Now => _clock.Elapsed.TotalMilliseconds;

    private void OnFrame(object? s, EventArgs e)
    {
        if (Window.GetWindow(this) is { WindowState: WindowState.Minimized }) { Stop(); return; }
        if (!Sync() && Now >= _awakeUntil) Stop();
    }

    // ---- one pass: read the arranged elements, place the balls -------------------------------------------------------

    private bool Sync()
    {
        double w = ActualWidth, h = ActualHeight, now = Now;
        if (w < 1 || h < 1) return false;
        var bounds = new Rect(0, 0, w, h);
        var clip = bounds;
        if (ClipHost is { IsVisible: true } ch && Area(ch, new Rect(ch.RenderSize)) is { } area) clip = Rect.Intersect(bounds, area);
        foreach (var b in _byId.Values) b.Host = null;
        foreach (var host in _hosts)
        {
            if (!host.Element.IsVisible || host.Item is not { } item || Area(host.Element, host.Cell) is not { Width: > 4 } cell) continue;
            if (!_byId.TryGetValue(item.Id, out var ball)) _byId[item.Id] = ball = new Ball(this, item, now, _presented.Add(item.Id));
            ball.Take(host, item, cell, clip, now, Motion.Reduced || !Is3D);
        }
        if (_prune)
        {
            // a list that is rebuilt lets go of its elements before the new ones arrive; a ball leaves only when nobody took it
            var kept = _hosts.Select(x => x.Item?.Id).ToHashSet();
            foreach (var id in _byId.Keys.Where(id => !kept.Contains(id)).ToList())
            {
                var b = _byId[id];
                if (b.InScene) { _casts.Children.Remove(b.Cast); _balls.Children.Remove(b.Model); }
                b.Release();
                _byId.Remove(id);
            }
            _prune = false;
        }
        var moving = false;
        var travelling = false;
        foreach (var b in _byId.Values)
        {
            b.Shown = b.Host is not null && (b.Travelling(now) || b.Cell.IntersectsWith(clip));
            if (!b.Shown) continue;
            travelling |= b.Travelling(now);
            moving |= b.Animate(now, Motion.Reduced || !Is3D);
        }
        var geometry = travelling ? bounds : clip;
        if (Clip is not RectangleGeometry g || g.Rect != geometry) Clip = new RectangleGeometry(geometry);
        if (_view is null) { _still?.Draw(DrawStill); return false; }

        if (_camera.Width != w || _lastHeight != h)
        {
            _lastHeight = h;
            _camera.Width = w;
            var far = 2 * w + 2000;
            _camera.Position = new Point3D(0, 0, far / 2);
            _camera.NearPlaneDistance = 1;
            _camera.FarPlaneDistance = far;
        }
        foreach (var b in _byId.Values)
        {
            if (b.Shown != b.InScene)
            {
                b.InScene = b.Shown;
                if (b.Shown) { _casts.Children.Add(b.Cast); _balls.Children.Add(b.Model); } else { _casts.Children.Remove(b.Cast); _balls.Children.Remove(b.Model); }
            }
            if (b.Shown) b.Place(w, h, now);
        }
        return moving;
    }

    private double _lastHeight;

    private Rect? Area(FrameworkElement e, Rect local)
    {
        try { return e.TransformToVisual(this).TransformBounds(local); }
        catch (InvalidOperationException) { return null; }                     // between two trees while a template changes
    }

    /// <summary>Drawn without touching the layout: a layout pass per redraw would never settle.</summary>
    private sealed class StillLayer : FrameworkElement
    {
        private readonly DrawingVisual _v = new();
        public StillLayer() { AddVisualChild(_v); IsHitTestVisible = false; }
        protected override int VisualChildrenCount => 1;
        protected override Visual GetVisualChild(int index) => _v;
        public void Draw(Action<DrawingContext> draw) { using var dc = _v.RenderOpen(); draw(dc); }
    }

    private void DrawStill(DrawingContext dc)
    {
        foreach (var b in _byId.Values)
        {
            if (!b.Shown) continue;
            var c = new Point(b.Cell.X + b.Cell.Width / 2, b.Cell.Y + b.Cell.Height / 2);
            var r = b.Cell.Width * 0.45;
            if (OrbArt.Cast is { } cast) dc.DrawImage(cast, new Rect(c.X - 2 * r, c.Y - 2 * r, 4 * r, 4 * r));
            if (b.Item.Orb is { } screen) dc.DrawEllipse(new ImageBrush(screen), null, c, r - 1, r - 1);
            if (OrbArt.Glass is { } glass) dc.DrawImage(glass, new Rect(c.X - r, c.Y - r, 2 * r, 2 * r));
        }
    }

    // ---- one ball ---------------------------------------------------------------------------------------------------

    private sealed class Ball
    {
        private readonly OrbScene _scene;
        private readonly GeometryModel3D _screen = new() { Geometry = Sphere }, _glass = new() { Geometry = Sphere, Material = GlassMaterial };
        private readonly AxisAngleRotation3D _rx = new(new Vector3D(1, 0, 0), 0), _ry = new(new Vector3D(0, 1, 0), 0);
        private readonly ScaleTransform3D _scale = new(), _glassScale = new(), _castScale = new();
        private readonly TranslateTransform3D _at = new(), _castAt = new();
        private Glide _lift = new(0), _press = new(0), _tx = new(0), _ty = new(0), _rise = new(1), _go = new(1);
        private Rect _from;
        private bool _hero, _placed;
        private ImageSource? _shownOrb;
        private static int _made;
        private readonly double _order = _made++ % 1000 * 0.01;

        public ILibraryItem Item { get; private set; }
        public IOrbHost? Host { get; set; }
        public Rect Cell { get; private set; }
        public bool Shown { get; set; }
        public bool InScene { get; set; }
        public Model3DGroup Model { get; } = new();
        public GeometryModel3D Cast { get; }

        public Ball(OrbScene scene, ILibraryItem item, double now, bool first)
        {
            _scene = scene;
            Item = item;
            item.PropertyChanged += OnItem;
            var turn = new Transform3DGroup();
            turn.Children.Add(_scale);
            turn.Children.Add(new RotateTransform3D(_rx));
            turn.Children.Add(new RotateTransform3D(_ry));
            turn.Children.Add(_at);
            _screen.Transform = turn;
            var still = new Transform3DGroup();
            still.Children.Add(_glassScale);
            still.Children.Add(_at);
            _glass.Transform = still;
            Model.Children.Add(_screen);
            Model.Children.Add(_glass);
            var cast = new Transform3DGroup();
            cast.Children.Add(_castScale);
            cast.Children.Add(_castAt);
            Cast = new GeometryModel3D { Geometry = Quad, Material = CastMaterial, Transform = cast };
            if (!first) return;                                       // it rises once, when it first appears
            _rise.Jump(0);
            _rise.To(1, now, Rise);
        }

        private void OnItem(object? s, PropertyChangedEventArgs e)
        {
            if (e.PropertyName == nameof(ILibraryItem.Orb)) _scene.Wake();
        }

        public void Release() => Item.PropertyChanged -= OnItem;

        public bool Travelling(double now) => _go.Moving(now);

        /// <summary>The element that owns the ball now. Moving between the Library and a page, the ball flies from where it
        /// was; when it was out of sight it simply is at its new place.</summary>
        public void Take(IOrbHost host, ILibraryItem item, Rect cell, Rect clip, double now, bool still)
        {
            if (!ReferenceEquals(item, Item)) { Item.PropertyChanged -= OnItem; Item = item; item.PropertyChanged += OnItem; }
            if (_placed && host.IsHero != _hero)
            {
                var visible = Cell.IntersectsWith(new Rect(0, 0, _scene.ActualWidth, _scene.ActualHeight)) && cell.IntersectsWith(host.IsHero ? new Rect(0, 0, _scene.ActualWidth, _scene.ActualHeight) : clip);
                if (visible && !still) { _from = Current(now); _go.Jump(0); _go.To(1, now, TravelTime); } else _go.Jump(1);
                _rise.Jump(1);
            }
            _hero = host.IsHero;
            _placed = true;
            Host = host;
            Cell = cell;
        }

        private Rect Current(double now)
        {
            var u = _go.At(now);
            if (u >= 1) return Cell;
            double L(double a, double b) => a + (b - a) * u;
            return new Rect(L(_from.X, Cell.X), L(_from.Y, Cell.Y), Math.Max(1, L(_from.Width, Cell.Width)), Math.Max(1, L(_from.Height, Cell.Height)));
        }

        public bool Animate(double now, bool still)
        {
            if (Host is not { } h) return false;
            if (still) { _lift.Jump(0); _press.Jump(0); _tx.Jump(0); _ty.Jump(0); _rise.Jump(1); _go.Jump(1); return false; }
            var hot = h.Hot;
            _lift.To(hot ? 1 : 0, now, hot ? HoverIn : HoverOut);
            _press.To(h.Down ? 1 : 0, now, PressTime);
            double x = 0, y = 0;
            if (hot && h.Element.IsMouseOver)
            {
                var p = Mouse.GetPosition(h.Element);
                x = Math.Clamp((p.X - h.Cell.X) / h.Cell.Width * 2 - 1, -1, 1);
                y = Math.Clamp((p.Y - h.Cell.Y) / h.Cell.Height * 2 - 1, -1, 1);
            }
            _ty.To(Math.Round(3 * x, 1), now, HoverIn);
            _tx.To(Math.Round(3 * y, 1), now, HoverIn);
            return _lift.Moving(now) || _press.Moving(now) || _tx.Moving(now) || _ty.Moving(now) || _rise.Moving(now) || _go.Moving(now);
        }

        public void Place(double w, double h, double now)
        {
            if (!ReferenceEquals(_shownOrb, Item.Orb) || _screen.Material is null)
            {
                _shownOrb = Item.Orb;
                _screen.Material = LayerMaterial(_shownOrb) ?? Empty;
            }
            var c = Current(now);
            double lift = _lift.At(now), r = 0.45 * c.Width;
            var s = r * (1 + 0.025 * lift) * (1 - 0.02 * _press.At(now));
            double cx = c.X + c.Width / 2, cy = c.Y + c.Height / 2;
            var up = Math.Min(5, 0.025 * c.Width) * lift - 4 * (1 - _rise.At(now));
            _scale.ScaleX = _scale.ScaleY = _scale.ScaleZ = s;
            _glassScale.ScaleX = _glassScale.ScaleY = _glassScale.ScaleZ = s * 1.004;     // just outside the screen's sphere
            _rx.Angle = _tx.At(now);
            _ry.Angle = _ty.At(now);
            _at.OffsetX = cx - w / 2;
            _at.OffsetY = h / 2 - cy + up;
            _castScale.ScaleX = r * (1 + 0.05 * lift);                                    // the light spreads as the ball lifts
            _castScale.ScaleY = r;
            _castAt.OffsetX = cx - w / 2;
            _castAt.OffsetY = h / 2 - cy;
            _castAt.OffsetZ = -1.5 * r + _order;                                        // neighbouring lights overlap: never at one depth
        }
    }

    // ---- shared, frozen resources -------------------------------------------------------------------------------------

    private static readonly Material Empty = Freeze(new DiffuseMaterial(new SolidColorBrush(Color.FromRgb(0x16, 0x16, 0x16))));

    private static Material? LayerMaterial(ImageSource? s)
    {
        if (s is null) return null;
        var b = new ImageBrush(s) { ViewportUnits = BrushMappingMode.Absolute, Viewport = new Rect(0, 0, 1, 1), Stretch = Stretch.Fill, TileMode = TileMode.None };
        RenderOptions.SetBitmapScalingMode(b, BitmapScalingMode.HighQuality);
        RenderOptions.SetCachingHint(b, CachingHint.Cache);
        return Freeze(new DiffuseMaterial(b));
    }

    private static Material Freeze(Material m) { m.Freeze(); return m; }

    private static MeshGeometry3D BuildSphere()
    {
        var m = SphereMesh.Create();
        var g = new MeshGeometry3D();
        for (var i = 0; i < m.VertexCount; i++)
        {
            g.Positions.Add(new Point3D(m.Positions[3 * i], m.Positions[3 * i + 1], m.Positions[3 * i + 2]));
            g.Normals.Add(new Vector3D(m.Positions[3 * i], m.Positions[3 * i + 1], m.Positions[3 * i + 2]));
            g.TextureCoordinates.Add(new Point(m.TexCoords[2 * i], m.TexCoords[2 * i + 1]));
        }
        foreach (var i in m.Indices) g.TriangleIndices.Add(i);
        g.Freeze();
        return g;
    }

    /// <summary>Four radii wide: the light under a ball and its halo reach past it (cast.frag).</summary>
    private static MeshGeometry3D BuildQuad()
    {
        var g = new MeshGeometry3D
        {
            Positions = [new Point3D(-2, -2, 0), new Point3D(2, -2, 0), new Point3D(2, 2, 0), new Point3D(-2, 2, 0)],
            Normals = [new Vector3D(0, 0, 1), new Vector3D(0, 0, 1), new Vector3D(0, 0, 1), new Vector3D(0, 0, 1)],
            TextureCoordinates = [new Point(0, 1), new Point(1, 1), new Point(1, 0), new Point(0, 0)],
            TriangleIndices = [0, 1, 2, 0, 2, 3],
        };
        g.Freeze();
        return g;
    }
}
