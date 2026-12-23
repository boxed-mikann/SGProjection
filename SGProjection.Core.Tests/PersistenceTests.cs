using SGProjection.Core.Persistence;
using SGProjection.Core.State;

namespace SGProjection.Core.Tests;

public class PersistenceTests
{
    [Fact]
    public void State_RoundTrips()
    {
        var state = ProjectState.CreateDefault();

        var json = StateSerializer.Serialize(state);

        Assert.True(StateSerializer.TryDeserialize(json, out var restored));
        Assert.Equal(state.Version, restored.Version);
        Assert.Equal(state.Scale, restored.Scale);
        Assert.Equal(state.Main.WidthMm, restored.Main.WidthMm);
    }

    [Fact]
    public void DefaultStateStartsWithProcessingOffAndHalfOpacity()
    {
        var state = ProjectState.CreateDefault();

        Assert.False(state.Effects.Enabled);
        Assert.Equal(0.5, state.Overlay.Opacity);
    }

    [Fact]
    public void State_RoundTripsLockProjectorAndWindowPlacement()
    {
        var original = ProjectState.CreateDefault() with
        {
            Source = new SourceSpec("Window"),
            Locked = true,
            Subs = [new SGProjection.Core.Geometry.SubRect(12, -8, 0.25, 140, 90, "saved-sub")
            {
                Overlay = new OverlayStyle("Cyan", 0.35)
            }],
            Projector = new SGProjection.Core.Geometry.Quad(
                new SGProjection.Core.Geometry.Pt(0.08, 0.12),
                new SGProjection.Core.Geometry.Pt(0.91, 0.06),
                new SGProjection.Core.Geometry.Pt(0.86, 0.9),
                new SGProjection.Core.Geometry.Pt(0.11, 0.87)),
            Window = new ProjectionWindowState(true, true, 250, 125, 1024, 768)
        };

        var json = StateSerializer.Serialize(original);

        Assert.True(StateSerializer.TryDeserialize(json, out var restored));
        Assert.True(restored.Locked);
        Assert.Equal(original.Source, restored.Source);
        Assert.Single(restored.Subs);
        Assert.Equal(original.Subs[0], restored.Subs[0]);
        Assert.Equal(original.Projector, restored.Projector);
        Assert.Equal(original.Window, restored.Window);
    }

    [Fact]
    public void ProjectorOutsideNormalizedBounds_IsRejected()
    {
        var state = ProjectState.CreateDefault() with
        {
            Projector = new SGProjection.Core.Geometry.Quad(
                new SGProjection.Core.Geometry.Pt(-0.1, 0.1),
                new SGProjection.Core.Geometry.Pt(0.9, 0.1),
                new SGProjection.Core.Geometry.Pt(0.9, 0.9),
                new SGProjection.Core.Geometry.Pt(0.1, 0.9))
        };

        Assert.False(StateSerializer.TryDeserialize(StateSerializer.Serialize(state), out var restored));
        Assert.Equal(ProjectState.CreateDefault(), restored);
    }

    [Fact]
    public void InvalidJson_ReturnsDefault()
    {
        var state = StateSerializer.DeserializeOrDefault("{ invalid json");

        Assert.Equal(ProjectState.CreateDefault().Version, state.Version);
        Assert.True(state.Projector.IsConvex());
    }

    [Fact]
    public void InvalidScale_ReturnsDefault()
    {
        var json = """
        {
          "Version": 1,
          "Source": { "Kind": "TestPattern", "Pattern": "Grid" },
          "Scale": 0,
          "Main": { "Cx": 0.5, "Cy": 0.5, "Rotation": 0, "WidthMm": 300, "HeightMm": 200 },
          "Subs": [],
          "Projector": { "Tl": { "X": 0.1, "Y": 0.1 }, "Tr": { "X": 0.9, "Y": 0.1 }, "Br": { "X": 0.9, "Y": 0.9 }, "Bl": { "X": 0.1, "Y": 0.9 } },
          "RefCaptureAspect": 1.777,
          "Window": { "Open": false, "FullScreen": false, "X": 100, "Y": 100, "Width": 800, "Height": 600 },
          "Overlay": { "ColorName": "Red", "Opacity": 0 },
          "Effects": { "Contrast": 1, "Sharpen": 0, "ExpansionRadius": 0, "Invert": false },
          "Locked": false
        }
        """;

        Assert.False(StateSerializer.TryDeserialize(json, out var state));
        Assert.True(state.Scale > 0);
    }
}
