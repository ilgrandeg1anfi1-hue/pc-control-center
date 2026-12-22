using System.Threading.Channels;
using Pcc.Core;
using Pcc.Remote;
using Xunit;

namespace Pcc.Tests;

public class LatencyHardeningTests
{
    [Fact]
    public void ProcessHardening_AppliesSafeImageLoadPolicyWithoutBreakingRuntime()
    {
        if (!OperatingSystem.IsWindows()) return;

        // Do not disable extension points inside the shared xUnit test host process.
        var status = ProcessHardening.Apply("user", disableExtensionPoints: false);
        Assert.True(status.Applied);
        Assert.True(status.ImageLoadNoRemote);
        Assert.True(status.ImageLoadNoLowLabel);
        Assert.False(status.ExtensionPointsDisabled);

        var (ok, noRemote, noLowLabel) = ProcessHardening.QueryImageLoadPolicy();
        Assert.True(ok);
        Assert.True(noRemote);
        Assert.True(noLowLabel);
    }

    [Fact]
    public void VideoMailbox_DropsStaleFramesAndRequestsKeyframeOnOverflow()
    {
        var queued = 0;
        var keyRequests = 0;
        var video = Channel.CreateBounded<(byte[] Data, bool Text)>(
            new BoundedChannelOptions(8) { FullMode = BoundedChannelFullMode.DropOldest, SingleReader = true },
            _ =>
            {
                Interlocked.Decrement(ref queued);
                Interlocked.Increment(ref keyRequests);
            });

        for (var i = 0; i < 500; i++)
        {
            Interlocked.Increment(ref queued);
            Assert.True(video.Writer.TryWrite(([1, (byte)(i & 0xFF)], false)));
        }

        Assert.Equal(8, queued);
        Assert.Equal(492, keyRequests);

        var remaining = 0;
        while (video.Reader.TryRead(out var item))
        {
            remaining++;
            Interlocked.Decrement(ref queued);
        }

        Assert.Equal(8, remaining);
        Assert.Equal(0, queued);
    }

    [Fact]
    public void RateControl_StaysBoundedUnderLatencySpikeStress()
    {
        var rc = new RateControl(5000);
        double now = 0;
        for (var i = 0; i < 100; i++)
        {
            now += 100;
            var rtt = i < 20 ? 30 : i < 60 ? 350 : 35;
            rc.Sample(rtt, now);
            Assert.InRange(rc.Kbps, rc.Min, rc.Target);
        }
        Assert.True(rc.Kbps < 5000, $"Expected bitrate reduction after latency spike, got {rc.Kbps}");
    }
}
