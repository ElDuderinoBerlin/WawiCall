using WawiCallPro.Audio;

namespace WawiCallPro.App.Tests;

[TestClass]
public sealed class ConferencePcmMixerTests
{
    [TestMethod]
    [DataRow(0, 0, 12000, 12000)]
    [DataRow(1, 12000, 0, 12000)]
    [DataRow(2, 12000, 12000, 0)]
    public void EachInputReachesOnlyTheOtherTwoListeners(int source, int local, int first, int second)
    {
        var mixer = new ConferencePcmMixer();
        mixer.Write(source, source == 1 ? 8000 : 16000, 1,
            Enumerable.Repeat((short)24000, source == 1 ? 160 : 320).ToArray());
        var outputs = Read(mixer);
        Assert.IsTrue(outputs.Local.All(sample => sample == local));
        Assert.IsTrue(outputs.First.All(sample => sample == first));
        Assert.IsTrue(outputs.Second.All(sample => sample == second));
    }

    [TestMethod]
    public void BoundsLatencyAndPreservesHeadroomWhenAnInputDisappears()
    {
        var mixer = new ConferencePcmMixer();
        mixer.Write(0, 16000, 1, new short[640]);
        mixer.Write(0, 16000, 1, Enumerable.Repeat(short.MaxValue, 960).ToArray());
        mixer.Write(1, 16000, 1, Enumerable.Repeat(short.MaxValue, 320).ToArray());
        var outputs = Read(mixer);
        Assert.IsTrue(outputs.Local.All(sample => sample == short.MaxValue / 2));
        Assert.IsTrue(outputs.Second.All(sample => sample == short.MaxValue));
        outputs = Read(mixer);
        Assert.IsTrue(outputs.Local.All(sample => sample == 0));
        Assert.IsTrue(outputs.Second.All(sample => sample == short.MaxValue / 2));
    }

    [TestMethod]
    public void MutedMicrophoneDropsBufferedSamplesAndKeepsTheTwoPeersConnected()
    {
        var mixer = new ConferencePcmMixer();
        mixer.Write(0, 16000, 1, Enumerable.Repeat((short)30000, 320).ToArray());
        mixer.Write(1, 16000, 1, Enumerable.Repeat((short)12000, 320).ToArray());
        mixer.Write(2, 16000, 1, Enumerable.Repeat((short)16000, 320).ToArray());
        var outputs = Read(mixer, microphoneEnabled: false);
        Assert.IsTrue(outputs.Local.All(sample => sample == 14000));
        Assert.IsTrue(outputs.First.All(sample => sample == 8000));
        Assert.IsTrue(outputs.Second.All(sample => sample == 6000));
        Assert.IsTrue(Read(mixer).First.All(sample => sample == 0));
    }

    private static (short[] Local, short[] First, short[] Second) Read(ConferencePcmMixer mixer, bool microphoneEnabled = true)
    {
        var local = new short[320];
        var first = new short[320];
        var second = new short[320];
        mixer.Read(local, first, second, microphoneEnabled);
        return (local, first, second);
    }
}
