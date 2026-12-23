using System.Text.Json;
using SGProjection.Core.Geometry;
using SGProjection.Core.State;

namespace SGProjection.Core.Persistence;

public static class StateSerializer
{
    private static readonly JsonSerializerOptions Options = new()
    {
        PropertyNameCaseInsensitive = true,
        WriteIndented = true
    };

    public static string Serialize(ProjectState state) => JsonSerializer.Serialize(state, Options);

    public static bool TryDeserialize(string json, out ProjectState state)
    {
        try
        {
            state = JsonSerializer.Deserialize<ProjectState>(json, Options) ?? ProjectState.CreateDefault();
            if (!IsValid(state))
            {
                state = ProjectState.CreateDefault();
                return false;
            }

            return true;
        }
        catch (JsonException)
        {
            state = ProjectState.CreateDefault();
            return false;
        }
        catch (NotSupportedException)
        {
            state = ProjectState.CreateDefault();
            return false;
        }
    }

    public static ProjectState DeserializeOrDefault(string json)
    {
        TryDeserialize(json, out var state);
        return state;
    }

    private static bool IsValid(ProjectState state)
    {
        return state.Version == 1 &&
               state.Source is { Kind: "TestPattern" or "Window", Pattern: not null } &&
               state.Main is not null &&
               IsFinite(state.Scale) && state.Scale > 0 &&
               IsFinite(state.Main.Cx) && state.Main.Cx is >= 0 and <= 1 &&
               IsFinite(state.Main.Cy) && state.Main.Cy is >= 0 and <= 1 &&
               IsFinite(state.Main.Rotation) && state.Main.Rotation is >= -Math.PI and <= Math.PI &&
               IsFinite(state.Main.WidthMm) && state.Main.WidthMm > 0 &&
               IsFinite(state.Main.HeightMm) && state.Main.HeightMm > 0 &&
               !state.Subs.IsDefault && state.Subs.All(IsValidSub) &&
               state.Projector.IsConvex() &&
               state.Projector.Points.All(point => IsFinite(point.X) && point.X is >= 0 and <= 1 && IsFinite(point.Y) && point.Y is >= 0 and <= 1) &&
               IsFinite(state.RefCaptureAspect) && state.RefCaptureAspect > 0 &&
               state.Window is { } window &&
               IsFinite(window.X) && window.X is >= -100000 and <= 100000 &&
               IsFinite(window.Y) && window.Y is >= -100000 and <= 100000 &&
               IsFinite(window.Width) && window.Width is > 0 and <= 32768 &&
               IsFinite(window.Height) && window.Height is > 0 and <= 32768 &&
               IsValidOverlay(state.Overlay) &&
               state.Effects is { } effects &&
               IsFinite(effects.Contrast) && effects.Contrast is >= 0.5 and <= 2 &&
               IsFinite(effects.Sharpen) && effects.Sharpen is >= 0 and <= 1 &&
               IsFinite(effects.ExpansionRadius) && effects.ExpansionRadius is >= 0 and <= 8;
    }

    private static bool IsValidSub(SubRect? sub) =>
        sub is not null &&
        !string.IsNullOrWhiteSpace(sub.Id) &&
        IsFinite(sub.DxMm) && IsFinite(sub.DyMm) &&
        IsFinite(sub.Rotation) && sub.Rotation is >= -Math.PI and <= Math.PI &&
        IsFinite(sub.WidthMm) && sub.WidthMm > 0 &&
        IsFinite(sub.HeightMm) && sub.HeightMm > 0 &&
        (sub.Overlay is null || IsValidOverlay(sub.Overlay));

    private static bool IsValidOverlay(OverlayStyle? overlay) =>
        overlay is { ColorName: "Red" or "Green" or "Cyan" or "Yellow" or "White" } &&
        IsFinite(overlay.Opacity) && overlay.Opacity is >= 0 and <= 1;

    private static bool IsFinite(double value) => double.IsFinite(value);
}
