using System.Collections.Immutable;
using SGProjection.Core.Geometry;

namespace SGProjection.Core.State;

public sealed record SourceSpec(string Kind = "TestPattern", string Pattern = "Grid");
public sealed record ProjectionWindowState(bool Open, bool FullScreen, double X, double Y, double Width, double Height);
public sealed record OverlayStyle(string ColorName = "Red", double Opacity = 0.5);
public sealed record EffectParams(double Contrast = 1, double Sharpen = 0, double ExpansionRadius = 0, bool Invert = false, bool Enabled = false);

public sealed record ProjectState(
    int Version,
    SourceSpec Source,
    double Scale,
    MainRect Main,
    ImmutableArray<SubRect> Subs,
    Quad Projector,
    double RefCaptureAspect,
    ProjectionWindowState Window,
    OverlayStyle Overlay,
    EffectParams Effects,
    bool Locked)
{
    public static ProjectState CreateDefault() => new(
        Version: 1,
        Source: new SourceSpec(),
        Scale: 0.002,
        Main: new MainRect(0.5, 0.5, 0, 300, 200),
        Subs: ImmutableArray<SubRect>.Empty,
        Projector: new Quad(new Pt(0.1, 0.1), new Pt(0.9, 0.1), new Pt(0.9, 0.9), new Pt(0.1, 0.9)),
        RefCaptureAspect: 16d / 9d,
        Window: new ProjectionWindowState(false, false, 100, 100, 800, 600),
        Overlay: new OverlayStyle(),
        Effects: new EffectParams(),
        Locked: false);
}
