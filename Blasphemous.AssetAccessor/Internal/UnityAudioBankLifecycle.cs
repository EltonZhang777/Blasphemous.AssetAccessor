using FMOD;
using FMOD.Studio;
using System;

namespace Blasphemous.AssetAccessor.Internal;

// The callback delegate is held by a static property for the process lifetime. Discovery only
// registers it once per Studio system; native FMOD then owns a stable function pointer to it.
internal static class UnityAudioBankLifecycle
{
    internal static AudioBankLifecycleTracker Tracker { get; } = new AudioBankLifecycleTracker();

    internal static FMOD.Studio.SYSTEM_CALLBACK Callback { get; } = HandleCallback;

    internal static void EnsureRegistered(FMOD.Studio.System studioSystem)
    {
        Tracker.EnsureRegistered(
            studioSystem.handle,
            delegate
            {
                return studioSystem.setCallback(
                    Callback,
                    FMOD.Studio.SYSTEM_CALLBACK_TYPE.BANK_UNLOAD);
            });
    }

    internal static RESULT HandleCallback(
        IntPtr systemraw,
        FMOD.Studio.SYSTEM_CALLBACK_TYPE type,
        IntPtr parameters,
        IntPtr userdata)
    {
        try
        {
            if (type == FMOD.Studio.SYSTEM_CALLBACK_TYPE.BANK_UNLOAD)
            {
                // FMOD passes the unloading bank handle as the BANK_UNLOAD command data.
                Tracker.NotifyBankUnload(systemraw, parameters);
            }
        }
        catch
        {
            // Managed callback failures must never cross into native FMOD.
        }

        return RESULT.OK;
    }
}
