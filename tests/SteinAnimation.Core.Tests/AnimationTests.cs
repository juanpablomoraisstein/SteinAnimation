using SteinAnimation.Core.Animation;

namespace SteinAnimation.Core.Tests;

public class EasingTests
{
    public static TheoryData<EasingKind> AllKinds()
    {
        var data = new TheoryData<EasingKind>();
        foreach (var k in Enum.GetValues<EasingKind>())
        {
            data.Add(k);
        }

        return data;
    }

    [Theory]
    [MemberData(nameof(AllKinds))]
    public void Endpoints_AreExact(EasingKind kind)
    {
        Assert.Equal(0, Easing.Apply(kind, 0), 9);
        Assert.Equal(1, Easing.Apply(kind, 1), 9);
    }

    [Theory]
    [MemberData(nameof(AllKinds))]
    public void IsMonotonic_AndBounded(EasingKind kind)
    {
        var prev = 0.0;
        for (var t = 0.0; t <= 1.0; t += 0.001)
        {
            var v = Easing.Apply(kind, t);
            Assert.InRange(v, 0, 1);
            Assert.True(v >= prev - 1e-12, $"{kind} decreased at t={t}");
            prev = v;
        }
    }

    [Theory]
    [MemberData(nameof(AllKinds))]
    public void ClampsOutOfRangeInput(EasingKind kind)
    {
        Assert.Equal(0, Easing.Apply(kind, -3), 9);
        Assert.Equal(1, Easing.Apply(kind, 42), 9);
        Assert.Equal(0, Easing.Apply(kind, double.NaN), 9);
    }

    [Fact]
    public void InOutCurves_AreSymmetric()
    {
        foreach (var kind in new[] { EasingKind.EaseInOutCubic, EasingKind.EaseInOutSine, EasingKind.EaseInOutQuad, EasingKind.EaseInOutQuint })
        {
            Assert.Equal(0.5, Easing.Apply(kind, 0.5), 9);
            Assert.Equal(1 - Easing.Apply(kind, 0.2), Easing.Apply(kind, 0.8), 9);
        }
    }

    [Fact]
    public void SmoothStep_HasExpectedValues()
    {
        Assert.Equal(0, Easing.SmoothStep(-1));
        Assert.Equal(0.5, Easing.SmoothStep(0.5));
        Assert.Equal(1, Easing.SmoothStep(2));
    }
}

public class AnimationTimelineTests
{
    [Fact]
    public void Minimize_GoesFromZeroToOne()
    {
        var t = new AnimationTimeline(500, EasingKind.Linear, AnimationDirection.Minimize, 1000);
        Assert.Equal(0, t.Progress(1000), 9);
        Assert.Equal(0.5, t.Progress(1250), 9);
        Assert.Equal(1, t.Progress(1500), 9);
        Assert.True(t.IsComplete(1500));
        Assert.False(t.IsComplete(1499));
    }

    [Fact]
    public void Restore_IsTimeReversedMinimize()
    {
        var min = new AnimationTimeline(400, EasingKind.EaseInOutCubic, AnimationDirection.Minimize, 0);
        var res = new AnimationTimeline(400, EasingKind.EaseInOutCubic, AnimationDirection.Restore, 0);
        for (var ms = 0; ms <= 400; ms += 20)
        {
            Assert.Equal(min.Progress(400 - ms), res.Progress(ms), 9);
        }
    }

    [Fact]
    public void Reverse_KeepsProgressContinuous()
    {
        var t = new AnimationTimeline(500, EasingKind.EaseInOutSine, AnimationDirection.Minimize, 0);
        var before = t.Progress(150);
        t.Reverse(150);
        Assert.Equal(AnimationDirection.Restore, t.Direction);
        Assert.Equal(before, t.Progress(150), 9);
        Assert.True(t.Progress(200) < before);
        Assert.Equal(0, t.Progress(1000), 9);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(-1)]
    [InlineData(double.NaN)]
    public void RejectsInvalidDuration(double duration)
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => new AnimationTimeline(duration, EasingKind.Linear, AnimationDirection.Minimize, 0));
    }

    [Fact]
    public void TimeBeforeStart_IsClamped()
    {
        var t = new AnimationTimeline(100, EasingKind.Linear, AnimationDirection.Minimize, 50);
        Assert.Equal(0, t.Progress(0));
    }
}
