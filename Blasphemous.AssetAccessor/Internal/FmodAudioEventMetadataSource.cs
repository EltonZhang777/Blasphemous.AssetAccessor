using FMOD;
using FMOD.Studio;

namespace Blasphemous.AssetAccessor.Internal;

internal sealed class FmodAudioEventMetadataSource : IAudioEventMetadataSource
{
    private readonly EventDescription _description;

    internal FmodAudioEventMetadataSource(EventDescription description)
    {
        _description = description;
    }

    public AudioEventInspectionResult GetParameterCount(out int count)
    {
        return Map(_description.getParameterCount(out count));
    }

    public AudioEventInspectionResult GetParameterByIndex(
        int index,
        out AudioEventParameterInfo parameter)
    {
        PARAMETER_DESCRIPTION description;
        if (_description.getParameterByIndex(index, out description) != RESULT.OK)
        {
            parameter = null;
            return AudioEventInspectionResult.Failed;
        }

        bool isGameControlled = description.type == PARAMETER_TYPE.GAME_CONTROLLED;
        parameter = new AudioEventParameterInfo
        {
            IsGameControlled = isGameControlled,
            Name = isGameControlled ? description.name : null,
            Minimum = description.minimum,
            Maximum = description.maximum,
            DefaultValue = description.defaultvalue,
        };
        return AudioEventInspectionResult.Ok;
    }

    public AudioEventInspectionResult Is3D(out bool is3D)
    {
        return Map(_description.is3D(out is3D));
    }

    private static AudioEventInspectionResult Map(RESULT result)
    {
        return result == RESULT.OK
            ? AudioEventInspectionResult.Ok
            : AudioEventInspectionResult.Failed;
    }
}
