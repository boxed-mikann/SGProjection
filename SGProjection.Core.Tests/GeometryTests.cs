using System.Collections.Immutable;
using SGProjection.Core.Geometry;

namespace SGProjection.Core.Tests;

public class GeometryTests
{
    [Fact]
    public void SquareToQuad_Identity_ReturnsIdentity()
    {
        var quad = new Quad(new Pt(0, 0), new Pt(1, 0), new Pt(1, 1), new Pt(0, 1));

        Assert.True(Homography.TrySquareToQuad(quad, out var matrix));
        AssertMatrixIdentity(matrix);
    }

    [Fact]
    public void Homography_RoundTripsCaptureCorners()
    {
        var capture = new Quad(new Pt(0.1, 0.2), new Pt(0.8, 0.1), new Pt(0.9, 0.85), new Pt(0.05, 0.95));
        var projector = new Quad(new Pt(100, 80), new Pt(900, 120), new Pt(820, 920), new Pt(180, 880));

        Assert.True(Homography.TryCompute(capture, projector, out var homography));
        for (var i = 0; i < capture.Points.Length; i++)
        {
            Assert.True(homography.TryApply(capture.Points[i], out var mapped));
            Assert.InRange(Math.Abs(mapped.X - projector.Points[i].X), 0, 1e-6);
            Assert.InRange(Math.Abs(mapped.Y - projector.Points[i].Y), 0, 1e-6);
        }
    }

    [Fact]
    public void HomographyRejectsCollinearQuad()
    {
        var collinear = new Quad(new Pt(0, 0), new Pt(1, 0), new Pt(2, 0), new Pt(3, 0));

        Assert.False(Homography.TrySquareToQuad(collinear, out _));
    }

    [Fact]
    public void CaptureGeometry_IsResolutionIndependent()
    {
        var main = new MainRect(0.5, 0.5, Math.PI / 6, 300, 200);

        var small = CaptureGeometry.MainCorners(main, 0.002, 1920, 1080);
        var large = CaptureGeometry.MainCorners(main, 0.002, 3840, 2160);

        foreach (var pair in small.Points.Zip(large.Points))
        {
            Assert.InRange(Math.Abs(pair.First.X - pair.Second.X), 0, 1e-12);
            Assert.InRange(Math.Abs(pair.First.Y - pair.Second.Y), 0, 1e-12);
        }
    }

    [Fact]
    public void ScaleMath_DoublingBothDimensions_PreservesScreenArea()
    {
        var scale = ScaleMath.ScaleForMainSize(0.002, 300, 200, 600, 400);
        var rhoBefore = 0.002 * Math.Sqrt(3840d * 2160d);
        var rhoAfter = scale * Math.Sqrt(3840d * 2160d);

        Assert.Equal(rhoBefore * 300 * rhoBefore * 200, rhoAfter * 600 * rhoAfter * 400, 6);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(3)]
    public void ScalingSubRectangleChangesGlobalScaleAndKeepsOppositeCornerFixed(int draggedCorner)
    {
        var main = new MainRect(0.43, 0.58, Math.PI / 7, 300, 200);
        var sub = new SubRect(80, -35, Math.PI / 9, 120, 90, "sub-1");
        var state = SGProjection.Core.State.ProjectState.CreateDefault() with
        {
            Scale = 0.002,
            Main = main,
            Subs = ImmutableArray.Create(sub)
        };
        var originalCorners = CaptureGeometry.SubCornersPixels(sub, main, state.Scale, 1920, 1080).Points;
        var anchorIndex = (draggedCorner + 2) % 4;
        var anchor = originalCorners[anchorIndex];

        var resized = CaptureGeometry.ScaleProjectFromSubCorner(state, sub.Id, 1920, 1080, draggedCorner, 1.4);
        var resizedSub = resized.Subs[0];
        var resizedAnchor = CaptureGeometry.SubCornersPixels(resizedSub, resized.Main, resized.Scale, 1920, 1080).Points[anchorIndex];

        Assert.Equal(anchor.X, resizedAnchor.X, 10);
        Assert.Equal(anchor.Y, resizedAnchor.Y, 10);
        Assert.Equal(sub.WidthMm, resizedSub.WidthMm);
        Assert.Equal(sub.HeightMm, resizedSub.HeightMm);
        Assert.Equal(sub.DxMm, resizedSub.DxMm);
        Assert.Equal(sub.DyMm, resizedSub.DyMm);
        Assert.Equal(state.Scale * 1.4, resized.Scale, 12);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(3)]
    public void ScalingMainRectangleKeepsOppositeCornerFixed(int draggedCorner)
    {
        var main = new MainRect(0.43, 0.58, Math.PI / 7, 300, 200);
        var originalScale = 0.002;
        var originalCorners = CaptureGeometry.MainCornersPixels(main, originalScale, 1920, 1080).Points;
        var anchorIndex = (draggedCorner + 2) % 4;
        var anchor = originalCorners[anchorIndex];

        var resized = CaptureGeometry.ScaleMainFromOppositeCorner(main, originalScale, 1920, 1080, draggedCorner, 1.4);
        var resizedAnchor = CaptureGeometry.MainCornersPixels(resized.Main, resized.Scale, 1920, 1080).Points[anchorIndex];

        Assert.Equal(anchor.X, resizedAnchor.X, 10);
        Assert.Equal(anchor.Y, resizedAnchor.Y, 10);
        Assert.Equal(originalScale * 1.4, resized.Scale, 12);
    }

    [Fact]
    public void MainCornersPixels_ConvertsNormalizedCornersToCapturePixels()
    {
        var main = new MainRect(0.5, 0.5, 0, 300, 200);

        var pixels = CaptureGeometry.MainCornersPixels(main, 0.002, 1920, 1080);

        Assert.InRange(Math.Abs(pixels.Tl.X - 528), 0, 1e-9);
        Assert.InRange(Math.Abs(pixels.Tl.Y - 252), 0, 1e-9);
        Assert.InRange(Math.Abs(pixels.Br.X - 1392), 0, 1e-9);
        Assert.InRange(Math.Abs(pixels.Br.Y - 828), 0, 1e-9);
    }

    [Fact]
    public void MainRectangleMapsToProjectorQuad_AndCaptureOutsideMainExtendsBeyondIt()
    {
        var main = new MainRect(0.5, 0.5, 0, 300, 200);
        var captureRect = CaptureGeometry.MainCornersPixels(main, 0.002, 1920, 1080);
        var projector = new Quad(new Pt(100, 100), new Pt(800, 100), new Pt(800, 500), new Pt(100, 500));

        Assert.True(Homography.TryCompute(captureRect, projector, out var homography));
        for (var i = 0; i < captureRect.Points.Length; i++)
        {
            Assert.True(homography.TryApply(captureRect.Points[i], out var mapped));
            Assert.InRange(Math.Abs(mapped.X - projector.Points[i].X), 0, 1e-9);
            Assert.InRange(Math.Abs(mapped.Y - projector.Points[i].Y), 0, 1e-9);
        }

        Assert.True(homography.TryApply(new Pt(0, 0), out var captureTopLeft));
        Assert.True(captureTopLeft.X < projector.Tl.X);
        Assert.True(captureTopLeft.Y < projector.Tl.Y);
    }

    [Fact]
    public void MainCorners_Rotated90Degrees_SwapsScreenDimensions()
    {
        var main = new MainRect(0.5, 0.5, Math.PI / 2, 300, 200);

        var corners = CaptureGeometry.MainCorners(main, 0.002, 1920, 1080);
        var pixels = corners.Points.Select(point => new Pt(point.X * 1920, point.Y * 1080)).ToArray();
        var width = pixels.Max(point => point.X) - pixels.Min(point => point.X);
        var height = pixels.Max(point => point.Y) - pixels.Min(point => point.Y);

        Assert.InRange(width, 560, 590);
        Assert.InRange(height, 850, 870);
    }

    [Fact]
    public void SubCorners_FollowMainCenterOnScaleChange()
    {
        var main = new MainRect(0.5, 0.5, 0, 300, 200);
        var sub = new SubRect(50, 25, 0, 100, 100, "sub-1");

        var before = CaptureGeometry.SubCorners(sub, main, 0.001, 1920, 1080);
        var after = CaptureGeometry.SubCorners(sub, main, 0.002, 1920, 1080);

        var beforeCenter = new Pt(
            (before.Tl.X + before.Br.X) * 0.5,
            (before.Tl.Y + before.Br.Y) * 0.5);
        var afterCenter = new Pt(
            (after.Tl.X + after.Br.X) * 0.5,
            (after.Tl.Y + after.Br.Y) * 0.5);

        var mainCenter = new Pt(main.Cx, main.Cy);
        Assert.True(afterCenter.X - mainCenter.X > beforeCenter.X - mainCenter.X);
        Assert.True(afterCenter.Y - mainCenter.Y > beforeCenter.Y - mainCenter.Y);
    }

    private static void AssertMatrixIdentity(Mat3 matrix)
    {
        Assert.Equal(1, matrix[0, 0], 10);
        Assert.Equal(0, matrix[0, 1], 10);
        Assert.Equal(0, matrix[0, 2], 10);
        Assert.Equal(0, matrix[1, 0], 10);
        Assert.Equal(1, matrix[1, 1], 10);
        Assert.Equal(0, matrix[1, 2], 10);
        Assert.Equal(0, matrix[2, 0], 10);
        Assert.Equal(0, matrix[2, 1], 10);
        Assert.Equal(1, matrix[2, 2], 10);
    }
}
