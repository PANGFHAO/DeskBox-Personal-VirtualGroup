using DeskBox.Services;
using Windows.Graphics;

namespace DeskBox.Tests;

public sealed class WidgetSnapCalculatorTests
{
    private static readonly WidgetSnapTarget s_target = new(
        new RectInt32(202, 202, 100, 100),
        new IntPtr(42));

    [Fact]
    public void Move_RightEdgeKeepsConfiguredGapBeforeTarget()
    {
        WidgetMoveSnapResult result = ResolveMove(new RectInt32(96, 220, 100, 60));

        Assert.Equal(97, result.Bounds.X);
        WidgetSnapMatch match = AssertSnap(result.HorizontalMatch);
        Assert.Equal(WidgetSnapEdge.Right, match.SourceEdge);
        Assert.Equal(WidgetSnapEdge.Left, match.TargetEdge);
        Assert.True(match.UsesSpacing);
        Assert.Equal(197, match.Coordinate);
    }

    [Fact]
    public void Move_LeftEdgeKeepsConfiguredGapAfterTarget()
    {
        var target = new WidgetSnapTarget(
            new RectInt32(0, 20, 100, 100),
            new IntPtr(43));

        WidgetMoveSnapResult result = WidgetSnapCalculator.ResolveMove(
            new RectInt32(104, 40, 100, 60),
            [target],
            workArea: null,
            spacing: 5,
            engageThreshold: 8,
            releaseThreshold: 12);

        Assert.Equal(105, result.Bounds.X);
        WidgetSnapMatch match = AssertSnap(result.HorizontalMatch);
        Assert.Equal(WidgetSnapEdge.Left, match.SourceEdge);
        Assert.Equal(WidgetSnapEdge.Right, match.TargetEdge);
        Assert.True(match.UsesSpacing);
    }

    [Fact]
    public void Move_BottomEdgeKeepsConfiguredGapAboveTarget()
    {
        WidgetMoveSnapResult result = ResolveMove(new RectInt32(220, 96, 60, 100));

        Assert.Equal(97, result.Bounds.Y);
        WidgetSnapMatch match = AssertSnap(result.VerticalMatch);
        Assert.Equal(WidgetSnapEdge.Bottom, match.SourceEdge);
        Assert.Equal(WidgetSnapEdge.Top, match.TargetEdge);
        Assert.True(match.UsesSpacing);
    }

    [Fact]
    public void Move_TopEdgeKeepsConfiguredGapBelowTarget()
    {
        var target = new WidgetSnapTarget(
            new RectInt32(20, 0, 100, 100),
            new IntPtr(44));

        WidgetMoveSnapResult result = WidgetSnapCalculator.ResolveMove(
            new RectInt32(40, 104, 60, 100),
            [target],
            workArea: null,
            spacing: 5,
            engageThreshold: 8,
            releaseThreshold: 12);

        Assert.Equal(105, result.Bounds.Y);
        WidgetSnapMatch match = AssertSnap(result.VerticalMatch);
        Assert.Equal(WidgetSnapEdge.Top, match.SourceEdge);
        Assert.Equal(WidgetSnapEdge.Bottom, match.TargetEdge);
        Assert.True(match.UsesSpacing);
    }

    [Fact]
    public void Move_SameEdgeAlignmentDoesNotAddSpacing()
    {
        WidgetMoveSnapResult result = ResolveMove(new RectInt32(205, 220, 80, 60));

        Assert.Equal(202, result.Bounds.X);
        WidgetSnapMatch match = AssertSnap(result.HorizontalMatch);
        Assert.Equal(WidgetSnapEdge.Left, match.SourceEdge);
        Assert.Equal(WidgetSnapEdge.Left, match.TargetEdge);
        Assert.False(match.UsesSpacing);
    }

    [Fact]
    public void Move_WorkAreaRightAndBottomEdgesUseZeroGap()
    {
        WidgetMoveSnapResult result = WidgetSnapCalculator.ResolveMove(
            new RectInt32(901, 701, 100, 100),
            [],
            new RectInt32(0, 0, 1000, 800),
            spacing: 5,
            engageThreshold: 8,
            releaseThreshold: 12);

        Assert.Equal(900, result.Bounds.X);
        Assert.Equal(700, result.Bounds.Y);
        Assert.Equal(IntPtr.Zero, AssertSnap(result.HorizontalMatch).TargetWindowHandle);
        Assert.Equal(IntPtr.Zero, AssertSnap(result.VerticalMatch).TargetWindowHandle);
    }

    [Fact]
    public void Move_StickyMatchHoldsUntilReleaseThreshold()
    {
        WidgetMoveSnapResult engaged = ResolveMove(new RectInt32(96, 220, 100, 60));
        WidgetSnapMatch sticky = AssertSnap(engaged.HorizontalMatch);

        WidgetMoveSnapResult held = WidgetSnapCalculator.ResolveMove(
            new RectInt32(108, 220, 100, 60),
            [s_target],
            workArea: null,
            spacing: 5,
            engageThreshold: 8,
            releaseThreshold: 12,
            stickyHorizontal: sticky);
        WidgetMoveSnapResult released = WidgetSnapCalculator.ResolveMove(
            new RectInt32(110, 220, 100, 60),
            [s_target],
            workArea: null,
            spacing: 5,
            engageThreshold: 8,
            releaseThreshold: 12,
            stickyHorizontal: sticky);

        Assert.Equal(97, held.Bounds.X);
        Assert.NotNull(held.HorizontalMatch);
        Assert.Equal(110, released.Bounds.X);
        Assert.Null(released.HorizontalMatch);
    }

    [Fact]
    public void Resize_RightEdgeUsesConfiguredGap()
    {
        WidgetSnapMatch? match = WidgetSnapCalculator.ResolveResizeEdge(
            new RectInt32(96, 220, 100, 60),
            WidgetSnapEdge.Right,
            [s_target],
            workArea: null,
            spacing: 5,
            threshold: 8);

        WidgetSnapMatch snap = AssertSnap(match);
        Assert.Equal(197, snap.Coordinate);
        Assert.True(snap.UsesSpacing);
    }

    [Fact]
    public void ResizeSize_RightEdgeAdoptsRemoteWidgetWidthRegardlessOfDistance()
    {
        var target = new WidgetSnapTarget(
            new RectInt32(900, 0, 120, 80),
            new IntPtr(70));

        WidgetSnapMatch? match = WidgetSnapCalculator.ResolveSizeMatch(
            new RectInt32(10, 500, 117, 60),
            WidgetSnapEdge.Right,
            [target],
            threshold: 8);

        WidgetSnapMatch snap = AssertSnap(match);
        Assert.Equal(WidgetSnapEdge.Right, snap.SourceEdge);
        Assert.Equal(WidgetSnapEdge.Right, snap.TargetEdge);
        Assert.Equal(130, snap.Coordinate);
        Assert.Equal(10, snap.ResolvedOrigin);
        Assert.Equal(3, snap.Delta);
        Assert.True(snap.IsSizeMatch);
        Assert.Equal(new IntPtr(70), snap.TargetWindowHandle);
    }

    [Fact]
    public void ResizeSize_LeftEdgeAdoptsWidthKeepingRightEdge()
    {
        var target = new WidgetSnapTarget(
            new RectInt32(0, 0, 100, 100),
            new IntPtr(71));

        WidgetSnapMatch? match = WidgetSnapCalculator.ResolveSizeMatch(
            new RectInt32(10, 0, 96, 60),
            WidgetSnapEdge.Left,
            [target],
            threshold: 8);

        WidgetSnapMatch snap = AssertSnap(match);
        Assert.Equal(WidgetSnapEdge.Left, snap.SourceEdge);
        Assert.Equal(WidgetSnapEdge.Left, snap.TargetEdge);
        Assert.Equal(6, snap.Coordinate);
        Assert.Equal(6, snap.ResolvedOrigin);
        Assert.Equal(4, snap.Delta);
    }

    [Fact]
    public void ResizeSize_BottomEdgeAdoptsRemoteWidgetHeight()
    {
        var target = new WidgetSnapTarget(
            new RectInt32(1000, 800, 80, 140),
            new IntPtr(72));

        WidgetSnapMatch? match = WidgetSnapCalculator.ResolveSizeMatch(
            new RectInt32(0, 0, 80, 136),
            WidgetSnapEdge.Bottom,
            [target],
            threshold: 8);

        WidgetSnapMatch snap = AssertSnap(match);
        Assert.Equal(WidgetSnapEdge.Bottom, snap.SourceEdge);
        Assert.Equal(140, snap.Coordinate);
        Assert.Equal(0, snap.ResolvedOrigin);
        Assert.Equal(4, snap.Delta);
    }

    [Fact]
    public void ResizeSize_DeltaBeyondThresholdDoesNotAdoptSize()
    {
        var target = new WidgetSnapTarget(
            new RectInt32(5000, 5000, 200, 200),
            new IntPtr(73));

        WidgetSnapMatch? match = WidgetSnapCalculator.ResolveSizeMatch(
            new RectInt32(0, 0, 180, 100),
            WidgetSnapEdge.Right,
            [target],
            threshold: 8);

        Assert.Null(match);
    }

    [Fact]
    public void ResizeSize_TopEdgeAdoptsHeightKeepingBottomEdge()
    {
        var target = new WidgetSnapTarget(
            new RectInt32(4000, 4000, 80, 100),
            new IntPtr(74));

        WidgetSnapMatch? match = WidgetSnapCalculator.ResolveSizeMatch(
            new RectInt32(0, 10, 80, 96),
            WidgetSnapEdge.Top,
            [target],
            threshold: 8);

        WidgetSnapMatch snap = AssertSnap(match);
        Assert.Equal(WidgetSnapEdge.Top, snap.SourceEdge);
        Assert.Equal(WidgetSnapEdge.Top, snap.TargetEdge);
        Assert.Equal(6, snap.Coordinate);
        Assert.Equal(6, snap.ResolvedOrigin);
        Assert.Equal(4, snap.Delta);
    }

    [Fact]
    public void ResizeEdge_SizeSnapMode_SkipsWidthEdgeOfStaggeredNeighbor()
    {
        // Side-by-side boxes (disjoint X interval): a width edge match would
        // yank the box wide, so the overlap filter must drop it.
        var target = new WidgetSnapTarget(
            new RectInt32(206, 50, 120, 60),
            new IntPtr(75));

        WidgetSnapMatch? match = WidgetSnapCalculator.ResolveResizeEdge(
            new RectInt32(100, 10, 100, 60),
            WidgetSnapEdge.Right,
            [target],
            workArea: null,
            spacing: 0,
            threshold: 8,
            requireSameAxisOverlap: true);

        Assert.Null(match);
    }

    [Fact]
    public void ResizeEdge_SizeSnapMode_AllowsBottomAlignmentWithRowNeighbor()
    {
        // Side-by-side boxes in one row (Y intervals overlap) may still align
        // their bottom edges while remote size alignment is enabled.
        var target = new WidgetSnapTarget(
            new RectInt32(80, 120, 60, 120),
            new IntPtr(76));

        WidgetSnapMatch? match = WidgetSnapCalculator.ResolveResizeEdge(
            new RectInt32(10, 136, 60, 100),
            WidgetSnapEdge.Bottom,
            [target],
            workArea: null,
            spacing: 0,
            threshold: 8,
            requireSameAxisOverlap: true);

        WidgetSnapMatch snap = AssertSnap(match);
        Assert.Equal(WidgetSnapEdge.Bottom, snap.SourceEdge);
        Assert.Equal(240, snap.Coordinate);
        Assert.Equal(4, snap.Delta);
    }

    private static WidgetMoveSnapResult ResolveMove(RectInt32 proposedBounds) =>
        WidgetSnapCalculator.ResolveMove(
            proposedBounds,
            [s_target],
            workArea: null,
            spacing: 5,
            engageThreshold: 8,
            releaseThreshold: 12);

    private static WidgetSnapMatch AssertSnap(WidgetSnapMatch? match)
    {
        Assert.True(match.HasValue);
        return match.GetValueOrDefault();
    }
}
