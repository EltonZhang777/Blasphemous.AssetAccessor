# Observed verification evidence

Recorded: 2027-01-01 (Asia/Shanghai)

## Ticket #4: visual catalog, search, and sprite lookup

The coordinator's isolated game run used a temporary copy of Blasphemous 1 with BepInEx
5.4.23.4 and ModdingAPI 3.0.1. The following smoke evidence was observed in the MainMenu:

- `CATALOG total=14395 textures=1158 sprites=13237 ordered=true canonical=true`
- `FILTER Texture entries=1158 onlyRequestedKind=true`
- `FILTER Sprite entries=13237 onlyRequestedKind=true`
- `SEARCH emptyTotal=14395 textureMatches=1 spriteMatches=1 canonical=true`
- `LOOKUP texture=texture:PontiffHusk_executionFINAL_Sheet sprite=sprite:TGK_logo textureSameReference=true spriteSameReference=true`
- `PRESENTING` bound `RawImage.texture` and `Image.sprite`, with `sustained=true`.
- `PASS` reported `rawImageBound=true` and `imageBound=true`.
- `VISIBLE` progressed from `frames=60` through `frames=1800`.

The coordinator visually inspected a captured screenshot and confirmed that both panels were
shown. The screenshot and game assets are not included in this repository; this file records
the observed run only.

## Ticket #5: loaded FMOD event catalog, metadata, and bank lifecycle

Recorded: 2027-01-01 (Asia/Shanghai).

The audio smoke ran in the same isolated temporary Blasphemous 1 copy with BepInEx 5.4.23.4 and
ModdingAPI 3.0.1. The original game install was not touched and `DeployToGame` was not enabled.
The Debug build's `AssetAccessor.dll` and `Blasphemous.AssetAccessor.TestMod.dll` were copied only
into that copy's `Modding/plugins` directory. A temporary bank-reading diagnostic used during
investigation was removed from the copy before this run. The isolated executable was launched
with its copy as the working directory, and Space advanced the landing screen to `MainMenu`.
No game assets or screenshots are stored in the repository; the audit record is this text.

The Verification Mod used only public `AssetAccessorApi` members for every product observation:
`GetCatalog`, `GetCatalog(AssetKind)`, `SearchCatalog`, `GetAudioEvent`, `GetAudioEventMetadata`
through `AudioEventResource.GetMetadata`, and the resource and metadata properties. It selected
the original `event:/Boss Music/Laudes` event. To exercise a real production bank lifecycle it
used the game's public `FMODUnity.RuntimeManager` API as a test driver only: two
`UnloadBank("BossMusic")` calls released the two game references, and two
`LoadBank("BossMusic", true)` calls restored them after the observations. The production runtime
adapter itself only reads the FMOD Studio bank and event lists. The visual smoke also completed
in this run with its earlier `CATALOG`, `LOOKUP`, `PRESENTING` and `PASS` lines and continued
`VISIBLE` heartbeats; the ticket #4 observations were unchanged.

The following are the exact audio lines observed from ModLog in the final run, with the logger's
`[Message:Asset Accessor Test]` prefix omitted:

```text
[ASSET_ACCESSOR_SMOKE] AUDIO_LEVEL_LOADED level=MainMenu
[ASSET_ACCESSOR_SMOKE] AUDIO_CATALOG total=15376 audio=981 visual=14395 ambiguousAudio=1 canonical=True ordered=True kindPrefix=fmod-event:
[ASSET_ACCESSOR_SMOKE] AUDIO_FILTER kind=AudioEvent entries=981 onlyRequestedKind=True SEARCH text=event:/Boss Music/Laudes entries=1 foundKnownEvent=True
[ASSET_ACCESSOR_SMOKE] AUDIO_LOOKUP result=Success lookupKey=fmod-event:event:/Boss Music/Laudes identifier=fmod-event:event:/Boss Music/Laudes eventPath=event:/Boss Music/Laudes
[ASSET_ACCESSOR_SMOKE] AUDIO_METADATA phase=initial eventDefinedParameters=5 supportsVolume=True supportsPitch=True supports3D=False supportsParameters=True parameter[0]={name=Ending,min=0,max=1,default=0} parameter[1]={name=State2,min=0,max=1,default=0} parameter[2]={name=Intensity,min=0,max=100,default=100} parameter[3]={name=State3,min=0,max=1,default=0} parameter[4]={name=State1,min=0,max=1,default=0}
[ASSET_ACCESSOR_SMOKE] AUDIO_UNLOAD_REQUEST bank=BossMusic api=FMODUnity.RuntimeManager.UnloadBank calls=2 role=event-bearing-original-bank knownEvent=event:/Boss Music/Laudes
[ASSET_ACCESSOR_SMOKE] AUDIO_LIFECYCLE_PROBE phase=bank-unloaded staleGetMetadata=Unavailable lookup=Unavailable
[ASSET_ACCESSOR_SMOKE] AUDIO_UNLOAD_OBSERVED bank=BossMusic staleGetMetadata=Unavailable staleGetMetadataRepeat=Unavailable lookup=Unavailable lookupRepeat=Unavailable catalogAudioEntries=963 catalogDelta=-18 knownEventListed=False diagnostic=GetAudioEvent failed (Unavailable): Previously resolved FMOD event for identifier 'fmod-event:event:/Boss Music/Laudes' belongs to a bank generation that is no longer loaded.
[ASSET_ACCESSOR_SMOKE] AUDIO_RELOAD_REQUEST bank=BossMusic api=FMODUnity.RuntimeManager.LoadBank calls=2 loadSamples=True
[ASSET_ACCESSOR_SMOKE] AUDIO_LIFECYCLE_PROBE phase=bank-reloaded staleGetMetadata=Unavailable lookup=None
[ASSET_ACCESSOR_SMOKE] AUDIO_RELOAD_LOOKUP result=Success staleGetMetadata=Unavailable staleAfterResolve=Unavailable freshResourceInstance=True identifier=fmod-event:event:/Boss Music/Laudes eventPath=event:/Boss Music/Laudes
[ASSET_ACCESSOR_SMOKE] AUDIO_RELOAD_METADATA phase=reloaded eventDefinedParameters=5 supportsVolume=True supportsPitch=True supports3D=False supportsParameters=True parameter[0]={name=Ending,min=0,max=1,default=0} parameter[1]={name=State2,min=0,max=1,default=0} parameter[2]={name=Intensity,min=0,max=100,default=100} parameter[3]={name=State3,min=0,max=1,default=0} parameter[4]={name=State1,min=0,max=1,default=0}
[ASSET_ACCESSOR_SMOKE] AUDIO_CATALOG_AFTER_RELOAD audioEntries=981 initialAudioEntries=981 unifiedInitialEntries=15376 knownEventListed=True knownEventAmbiguous=False catalogRestored=True
[ASSET_ACCESSOR_SMOKE] AUDIO_PASS order=initial->bank-unloaded->bank-reloaded lookupsValidated=2 staleResourceChecks=4 metadataChecks=2 unloadRepeatChecks=2 catalogSnapshots=3 parameterDefinitionsDefensiveCopy=True capabilitiesEstablishedOnly=True bank=BossMusic bankReferencesRestored=True
```

The initial unified snapshot contained 981 audio events and the 18-event `BossMusic` bank was
loaded. Before unloading, the event resolved to a resource exposing five event-defined
`GAME_CONTROLLED` parameters. `supports3D=False` was reported for this non-positional event,
while the established volume, pitch and parameter capabilities were true. After unload, both
metadata reads of the original resource and both lookups returned `Unavailable`; the audio-only
catalog fell to 963 entries and no longer listed the event. After reload, the old resource and
its metadata remained `Unavailable` even after a new lookup succeeded. The new lookup returned
a different resource instance with the same five definitions, the catalog returned to 981
entries, and the smoke reported `AUDIO_PASS`. ModLog also recorded the expected `Unavailable`
warnings for the deliberately stale and removed-bank reads.

### Remediation: authoritative bank lifecycle and back-to-back reloads

The remediation smoke used the final Debug build in a fresh launch of the same isolated copy, with
only `AssetAccessor.dll`, `Blasphemous.AssetAccessor.TestMod.dll`, and the existing ModdingAPI in
its plugins directory. The original install was not touched. Space advanced the landing screen,
the launched isolated process was stopped after the run, and the complete BepInEx log was archived
as `ticket5-remediation-final-evidence.log`. All the earlier Ticket #5 lines above, including
`AUDIO_PASS`, were emitted again unchanged. The public visual smoke also repeated its `CATALOG`,
`LOOKUP`, `PRESENTING`, and `PASS` evidence. No `AUDIO_FAIL` line occurred.

The extended smoke then performed two back-to-back cycles. For each cycle it read the bank's
identity through the game's FMOD API, requested two `FMODUnity.RuntimeManager.UnloadBank` calls
immediately followed by two `LoadBank(..., true)` calls with no AssetAccessor call or log between
them, and only afterwards queried the old resources, a fresh lookup, fresh metadata, and the
catalog. The following are the exact new ModLog lines from that run, with the logger's
`[Message:Asset Accessor Test]` prefix omitted:

```text
[ASSET_ACCESSOR_SMOKE] AUDIO_BANK_IDENTITY phase=before-back-to-back-cycle-1 bankGuid=dab86fb6a6c14dcd921cc68ff30ec45b bankHandle=0x23F700 bankState=LOADED eventGuid=c1aee808dd554e4a83218e87747b600a eventHandle=0x23F800
[ASSET_ACCESSOR_SMOKE] AUDIO_BACK_TO_BACK_REQUEST cycle=1 bank=BossMusic api=FMODUnity.RuntimeManager sequence=UnloadBank,UnloadBank,LoadBank,LoadBank unloadCalls=2 loadCalls=2 loadSamples=True assetAccessorCallsBetweenUnloadAndReload=0
[ASSET_ACCESSOR_SMOKE] AUDIO_BANK_IDENTITY phase=after-back-to-back-cycle-1 bankGuid=dab86fb6a6c14dcd921cc68ff30ec45b bankHandle=0x240A00 bankState=LOADED eventGuid=c1aee808dd554e4a83218e87747b600a eventHandle=0x240B00
[ASSET_ACCESSOR_SMOKE] AUDIO_BANK_IDENTITY_COMPARISON cycle=1 bankGuidSame=True bankHandleSame=False eventGuidSame=True eventHandleSame=False
[ASSET_ACCESSOR_SMOKE] AUDIO_BACK_TO_BACK_OBSERVED cycle=1 assetAccessorCallsBetweenUnloadAndReload=0 bankGuidSame=True bankHandleSame=False eventGuidSame=True eventHandleSame=False oldResources=initial=Unavailable,originalReloaded=Unavailable,previousCycle=Unavailable freshLookup=Success freshGetMetadata=Success freshResourceInstance=True staleAfterResolve=Unavailable staleAfterCatalog=Unavailable catalogAudioEntries=981 knownEventListed=True knownEventAmbiguous=False
[ASSET_ACCESSOR_SMOKE] AUDIO_BANK_IDENTITY phase=before-back-to-back-cycle-2 bankGuid=dab86fb6a6c14dcd921cc68ff30ec45b bankHandle=0x240A00 bankState=LOADED eventGuid=c1aee808dd554e4a83218e87747b600a eventHandle=0x240B00
[ASSET_ACCESSOR_SMOKE] AUDIO_BACK_TO_BACK_REQUEST cycle=2 bank=BossMusic api=FMODUnity.RuntimeManager sequence=UnloadBank,UnloadBank,LoadBank,LoadBank unloadCalls=2 loadCalls=2 loadSamples=True assetAccessorCallsBetweenUnloadAndReload=0
[ASSET_ACCESSOR_SMOKE] AUDIO_BANK_IDENTITY phase=after-back-to-back-cycle-2 bankGuid=dab86fb6a6c14dcd921cc68ff30ec45b bankHandle=0x241D00 bankState=LOADED eventGuid=c1aee808dd554e4a83218e87747b600a eventHandle=0x241E00
[ASSET_ACCESSOR_SMOKE] AUDIO_BANK_IDENTITY_COMPARISON cycle=2 bankGuidSame=True bankHandleSame=False eventGuidSame=True eventHandleSame=False
[ASSET_ACCESSOR_SMOKE] AUDIO_BACK_TO_BACK_OBSERVED cycle=2 assetAccessorCallsBetweenUnloadAndReload=0 bankGuidSame=True bankHandleSame=False eventGuidSame=True eventHandleSame=False oldResources=initial=Unavailable,originalReloaded=Unavailable,previousCycle=Unavailable freshLookup=Success freshGetMetadata=Success freshResourceInstance=True staleAfterResolve=Unavailable staleAfterCatalog=Unavailable catalogAudioEntries=981 knownEventListed=True knownEventAmbiguous=False
[ASSET_ACCESSOR_SMOKE] AUDIO_BACK_TO_BACK_PASS order=initial->bank-unloaded->bank-reloaded->back-to-back-cycle-1->back-to-back-cycle-2 backToBackCycles=2 assetAccessorCallsBetweenUnloadAndReload=0 identicalBankHandleCycles=0 priorLifecyclePASS=True bank=BossMusic bankReferencesRestored=True parameterDefinitionsDefensiveCopy=True capabilitiesEstablishedOnly=True
```

In both cycles the native allocator returned different bank and event handles after reload, so the
public smoke itself observed zero identical-handle cycles. The old resources (including the one
from the immediately preceding cycle) nevertheless remained permanently `Unavailable`, while the
fresh resource resolved and its metadata succeeded. The exact-handle reuse case is covered by
the automated lifecycle-policy regression.

A separate diagnostic run confirmed the authoritative signal in the real game. A temporary probe
outside the repository reflected the production lifecycle tracker's internal state; it was
removed from the isolated plugins directory before the final clean run above. Its archived log
is `ticket5-remediation-callback-probe.log`. These are the exact probe lines at each state
change:

```text
[Info   :Asset Accessor Bank Probe 5] CALLBACKPROBE frame=1 registeredSystemCount=0 registeredSystems=[] unloadEpochCount=0 epochs=[]
[Info   :Asset Accessor Bank Probe 5] CALLBACKPROBE frame=889 registeredSystemCount=1 registeredSystems=[0x1FFF1F] unloadEpochCount=0 epochs=[]
[Info   :Asset Accessor Bank Probe 5] CALLBACKPROBE frame=890 registeredSystemCount=1 registeredSystems=[0x1FFF1F] unloadEpochCount=1 epochs=[{system=0x1FFF1F,bank=0x200300,epoch=1}]
[Info   :Asset Accessor Bank Probe 5] CALLBACKPROBE frame=929 registeredSystemCount=1 registeredSystems=[0x1FFF1F] unloadEpochCount=2 epochs=[{system=0x1FFF1F,bank=0x200300,epoch=1},{system=0x1FFF1F,bank=0x23F700,epoch=1}]
[Info   :Asset Accessor Bank Probe 5] CALLBACKPROBE frame=949 registeredSystemCount=1 registeredSystems=[0x1FFF1F] unloadEpochCount=3 epochs=[{system=0x1FFF1F,bank=0x200300,epoch=1},{system=0x1FFF1F,bank=0x23F700,epoch=1},{system=0x1FFF1F,bank=0x240A00,epoch=1}]
```

Registration succeeded once on the real Studio system. Each subsequent unload produced a
`BANK_UNLOAD` callback whose command data was exactly the unloading bank's handle: `0x200300`
for the initial unload, `0x23F700` for cycle 1, and `0x240A00` for cycle 2. Each handle's unload
epoch advanced from zero to one, independently of whether a later load reused that address.
This instrumentation was evidence gathering only; raw handles are not part of the public API.

## Prior context: ticket #3

The earlier ticket #3 isolated smoke reported `known=UnityNHxRoughness`, `missing=Missing`,
`malformed=InvalidIdentifier`, and `sameReference=true`. It also produced ModLog warnings.

This document records only the observations above. It makes no claims about other tickets or
about game runs that have not been observed.
