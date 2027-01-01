using Blasphemous.AssetAccessor.Internal;
using FMOD.Studio;
using Xunit;

namespace Blasphemous.AssetAccessor.Tests;

public sealed class AudioPlaybackStatusMappingTests
{
    [Theory]
    [InlineData(PLAYBACK_STATE.STOPPED, true)]
    [InlineData(PLAYBACK_STATE.PLAYING, false)]
    [InlineData(PLAYBACK_STATE.STARTING, false)]
    [InlineData(PLAYBACK_STATE.SUSTAINING, false)]
    [InlineData(PLAYBACK_STATE.STOPPING, false)]
    public void NativePlaybackStateMapsOnlyStoppedToTerminal(
        PLAYBACK_STATE nativeState,
        bool expectedStopped)
    {
        RuntimeAudioPlaybackStatus mapped = UnityAudioPlayback.MapPlaybackStatus(nativeState);
        Assert.Equal(expectedStopped, mapped == RuntimeAudioPlaybackStatus.Stopped);
    }
}
