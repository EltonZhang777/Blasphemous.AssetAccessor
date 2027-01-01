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

## Ticket #6: managed event playback with explicit lifecycle

Recorded: 2027-01-01 (Asia/Shanghai).

Two partial in-game observations were made in the isolated temporary Blasphemous 1 copy described
above. The Debug `AssetAccessor.dll` and `Blasphemous.AssetAccessor.TestMod.dll` were copied only
into that copy's `Modding/plugins` directory; the original game install was not modified and
`DeployToGame` was not enabled. Each launch used the isolated executable with the copy as its
working directory, and Space advanced the landing screen. The launched isolated processes were
stopped afterwards. In both runs the existing audio smoke first reported
`AUDIO_BACK_TO_BACK_PASS` and the visual smoke continued its `VISIBLE` heartbeats.

All playback operations in the smoke used the public `AssetAccessorApi` and
`AudioPlaybackHandle` members. A read-only mod-side FMOD probe selected the events and observed
native instance counts and playback states; those raw FMOD observations were not exposed through
the product API. It selected `event:/SFX/Bosses/Isidora/IsidoraTwirl` (one-shot, length 500 ms,
zero baseline instances) and `event:/Boss Music/Laudes` (looping, length 290000 ms, zero baseline
instances).

The first run recorded the following playback lines, with the
`[Message:Asset Accessor Test]` prefix omitted:

```text
[ASSET_ACCESSOR_SMOKE] PLAYBACK_NATIVE_EVENT role=one-shot path=event:/SFX/Bosses/Isidora/IsidoraTwirl oneshot=True lengthMs=500 baselineInstances=0
[ASSET_ACCESSOR_SMOKE] PLAYBACK_NATIVE_EVENT role=loop path=event:/Boss Music/Laudes oneshot=False lengthMs=290000 baselineInstances=0
[ASSET_ACCESSOR_SMOKE] PLAYBACK_CREATE role=one-shot state=Created nativeInstancesBefore=0 nativeInstancesAfter=1 native={instances=1,playing=0,starting=0,sustaining=0,stopping=0,stopped=1,paused=0}
[ASSET_ACCESSOR_SMOKE] PLAYBACK_START role=one-shot result=Success state=Playing
[ASSET_ACCESSOR_SMOKE] PLAYBACK_FAIL reason=one-shot was reported completed but native state was not stopped: {instances=1,playing=0,starting=0,sustaining=0,stopping=1,stopped=0,paused=0}
```

This run exposed a real contract divergence: the facade reported the one-shot as completed while
FMOD still reported `STOPPING`. The adapter previously mapped `STOPPING` to a stopped playback.
It now treats every native state except `STOPPED` as still playing, because `STOPPING` is a
transient wind-down state. The complete failed log is archived outside the repository as
`ticket6-attempt1-stopping-observation.log`.

The second run used the corrected adapter. Its complete log is archived outside the repository as
`ticket6-attempt2-release-observation.log`. The playback lines were:

```text
[ASSET_ACCESSOR_SMOKE] PLAYBACK_NATIVE_EVENT role=one-shot path=event:/SFX/Bosses/Isidora/IsidoraTwirl oneshot=True lengthMs=500 baselineInstances=0
[ASSET_ACCESSOR_SMOKE] PLAYBACK_NATIVE_EVENT role=loop path=event:/Boss Music/Laudes oneshot=False lengthMs=290000 baselineInstances=0
[ASSET_ACCESSOR_SMOKE] PLAYBACK_CREATE role=one-shot state=Created nativeInstancesBefore=0 nativeInstancesAfter=1 native={instances=1,playing=0,starting=0,sustaining=0,stopping=0,stopped=1,paused=0}
[ASSET_ACCESSOR_SMOKE] PLAYBACK_START role=one-shot result=Success state=Playing
[ASSET_ACCESSOR_SMOKE] PLAYBACK_NATURAL_COMPLETION role=one-shot state=Completed elapsedFrames=39 sinceStartFrames=39 native={instances=1,playing=0,starting=0,sustaining=0,stopping=0,stopped=1,paused=0}
[ASSET_ACCESSOR_SMOKE] PLAYBACK_TERMINAL_STATE role=one-shot state=Completed repeatedQuery=Completed start=InvalidState stop=InvalidState pause=InvalidState resume=InvalidState
[ASSET_ACCESSOR_SMOKE] PLAYBACK_FAIL reason=one-shot Release did not remove the native instance: {instances=1,playing=0,starting=0,sustaining=0,stopping=0,stopped=1,paused=0}
```

After the correction, creation produced a non-playing handle with one stopped native instance,
`Start` succeeded, and the handle became `Completed` only when the native state was `STOPPED`.
Repeated queries remained `Completed`, and all incompatible terminal transitions returned
`InvalidState` with product diagnostics. `Release` returned success, but the smoke's
same-frame native-list assertion failed because the stopped instance was still listed. The
harness was changed to observe the native instance list across frames after release; that
revision was exercised by the third run below.

The third run used the configured Blasphemous modding-helper test profile and its Debug package
deployed through the helper CLI (session `bd64dfebbdf9444fb4f02c3f14f0f78a`, process `30996`). The
smoke again reported `AUDIO_BACK_TO_BACK_PASS`; the product visual smoke also reported `PASS`.
This run reached the playback check without manual input. Its complete log is archived outside
the repository as `ticket6-profile-run-pid30996-log.txt`. The playback lines showed:

```text
[ASSET_ACCESSOR_SMOKE] PLAYBACK_NATURAL_COMPLETION role=one-shot state=Completed elapsedFrames=40 sinceStartFrames=40 native={instances=1,playing=0,starting=0,sustaining=0,stopping=0,stopped=1,paused=0}
[ASSET_ACCESSOR_SMOKE] PLAYBACK_NATIVE_RELEASE_OBSERVED role=OneShotReleased expectedInstances=0 settledAfterFrames=2 native={instances=0,playing=0,starting=0,sustaining=0,stopping=0,stopped=0,paused=0}
[ASSET_ACCESSOR_SMOKE] PLAYBACK_RELEASE role=one-shot stateBefore=Completed result=Success value=True nativeInstancesAfter=0
[ASSET_ACCESSOR_SMOKE] PLAYBACK_RELEASED_MISUSE role=one-shot state=ObjectDisposedException secondRelease=ObjectDisposedException
[ASSET_ACCESSOR_SMOKE] PLAYBACK_ONE_SHOT_PASS path=event:/SFX/Bosses/Isidora/IsidoraTwirl
[ASSET_ACCESSOR_SMOKE] PLAYBACK_MULTI_CREATE role=loop count=2 states=Created,Created noStart=True nativeInstancesBefore=0 nativeInstancesAfter=2 native={instances=2,playing=0,starting=0,sustaining=0,stopping=0,stopped=2,paused=0}
[ASSET_ACCESSOR_SMOKE] PLAYBACK_MULTI_START role=loop handles=2 states=Playing,Playing
[ASSET_ACCESSOR_SMOKE] PLAYBACK_LOOP_NATIVE phase=after-start handles=2 native={instances=2,playing=2,starting=0,sustaining=0,stopping=0,stopped=0,paused=0}
[ASSET_ACCESSOR_SMOKE] PLAYBACK_PAUSE role=loop handle=A result=Success stateA=Paused stateB=Playing native={instances=2,playing=2,starting=0,sustaining=0,stopping=0,stopped=0,paused=1}
[ASSET_ACCESSOR_SMOKE] PLAYBACK_RESUME role=loop handle=A result=Success stateA=Playing stateB=Playing native={instances=2,playing=2,starting=0,sustaining=0,stopping=0,stopped=0,paused=0}
[ASSET_ACCESSOR_SMOKE] PLAYBACK_FAIL reason=loop Stop did not stop only handle A: {instances=2,playing=1,starting=0,sustaining=0,stopping=1,stopped=0,paused=0}
```

This run established the played one-shot and multi-handle independence through pause/resume in
the real game. The harness's immediate post-`Stop` native assertion was too strict: public
`Stop` returned `Stopped`, repeated `GetState` returned `Stopped`, and loop B remained `Playing`,
while FMOD still reported handle A as `STOPPING` in the same frame. As with natural completion,
`STOPPED` arrives only on a later Studio update. The harness now waits up to 120 main-thread
frames for one native instance to reach `STOPPED` while keeping the other active, and also waits
for the freshly reloaded generation's released handle to leave the native instance list before
starting disposal checks. Product code did not require a change for this observation.

The fourth run used the same configured test profile and Debug package through the helper CLI
after explicit user approval for that single launch (session
`6ee85cea8b77425e9bc414ad803adf53`, process `28100`). The package was deployed over the profile's
existing Asset Accessor test mod; no game copy was created and no other launch was made. The run
reached the automated smoke without manual input. Its complete BepInEx and Unity logs were
archived outside the repository as `ticket6-profile-success-pid28100-bepinex.log` and
`ticket6-profile-success-pid28100-unity.log`. The product visual smoke and the audio catalog
smoke again reported `PASS` and `AUDIO_BACK_TO_BACK_PASS` before playback checks. With the
`[Message:Asset Accessor Test]` prefix omitted, the decisive playback lines were:

```text
[ASSET_ACCESSOR_SMOKE] PLAYBACK_NATURAL_COMPLETION role=one-shot state=Completed elapsedFrames=40 sinceStartFrames=40 native={instances=1,playing=0,starting=0,sustaining=0,stopping=0,stopped=1,paused=0}
[ASSET_ACCESSOR_SMOKE] PLAYBACK_NATIVE_RELEASE_OBSERVED role=OneShotReleased expectedInstances=0 settledAfterFrames=1 native={instances=0,playing=0,starting=0,sustaining=0,stopping=0,stopped=0,paused=0}
[ASSET_ACCESSOR_SMOKE] PLAYBACK_ONE_SHOT_PASS path=event:/SFX/Bosses/Isidora/IsidoraTwirl
[ASSET_ACCESSOR_SMOKE] PLAYBACK_STOP role=loop handle=A result=Success stateA=Stopped stateB=Playing settledAfterFrames=1 native={instances=2,playing=1,starting=0,sustaining=0,stopping=0,stopped=1,paused=0}
[ASSET_ACCESSOR_SMOKE] PLAYBACK_NATIVE_RELEASE_OBSERVED role=LoopAReleased expectedInstances=1 settledAfterFrames=2 native={instances=1,playing=1,starting=0,sustaining=0,stopping=0,stopped=0,paused=0}
[ASSET_ACCESSOR_SMOKE] PLAYBACK_NATIVE_RELEASE_OBSERVED role=LoopBReleased expectedInstances=0 settledAfterFrames=1 native={instances=0,playing=0,starting=0,sustaining=0,stopping=0,stopped=0,paused=0}
[ASSET_ACCESSOR_SMOKE] PLAYBACK_NATIVE_RELEASE_OBSERVED role=PausedReleased expectedInstances=0 settledAfterFrames=2 native={instances=0,playing=0,starting=0,sustaining=0,stopping=0,stopped=0,paused=0}
[ASSET_ACCESSOR_SMOKE] PLAYBACK_NATIVE_RELEASE_OBSERVED role=CreatedReleased expectedInstances=0 settledAfterFrames=1 native={instances=0,playing=0,starting=0,sustaining=0,stopping=0,stopped=0,paused=0}
[ASSET_ACCESSOR_SMOKE] PLAYBACK_LOOP_PASS path=event:/Boss Music/Laudes pauseResumeStopIndependent=True releaseStates=playing,paused,created
[ASSET_ACCESSOR_SMOKE] PLAYBACK_BANK_LOSS_CONTROL role=playing start=Unavailable stop=Unavailable pause=Unavailable resume=Unavailable state=Unavailable
[ASSET_ACCESSOR_SMOKE] PLAYBACK_BANK_LOSS_CONTROL role=paused start=Unavailable stop=Unavailable pause=Unavailable resume=Unavailable state=Unavailable
[ASSET_ACCESSOR_SMOKE] PLAYBACK_BANK_LOSS_CONTROL role=stale start=Unavailable stop=Unavailable pause=Unavailable resume=Unavailable state=Unavailable
[ASSET_ACCESSOR_SMOKE] PLAYBACK_BANK_RELOAD_STALE_CHECK lookup=Success freshResource=True staleState=Unavailable staleRelease=Success staleStateAfterRelease=ObjectDisposedException freshHandleCreated=True freshHandleReleased=True
[ASSET_ACCESSOR_SMOKE] PLAYBACK_BANK_LOSS_PASS bank=BossMusic unloadedWithoutNativeStateUse=True oldHandleReleased=True
[ASSET_ACCESSOR_SMOKE] PLAYBACK_DISPOSAL_OBSERVED trigger=AssetAccessorService.Shutdown remainingHandles=3 nativeInstancesBefore=3 nativeInstancesAfter=0 playingState=ObjectDisposedException pausedState=ObjectDisposedException createdState=ObjectDisposedException releasedHandleRelease=ObjectDisposedException createAfterDispose=NotReady
[ASSET_ACCESSOR_SMOKE] PLAYBACK_PASS order=one-shot-natural-completion->loop-pause-resume-stop-release->bank-loss-reload->disposal handlesReleased=nativeInstancesRestored; one-shotPath=event:/SFX/Bosses/Isidora/IsidoraTwirl loopPath=event:/Boss Music/Laudes
```

This passing run established natural one-shot completion with terminal-transition rejection and
released-handle misuse handling; loop multi-handle independence through pause, resume, and stop;
release from created, playing, paused, and stopped states; safe unavailable results and eventual
release for handles from an unloaded bank generation, including a freshly reloaded generation;
and disposal releasing all native instances while invalidating remaining handles. Both public
visual and audio catalog smoke checks also passed, and the final native instance count was zero.
This completes the observed ticket #6 playback smoke with no deferred failure. The tracked
profile process was stopped after the logs were archived.

After that passing run, a post-smoke specification review identified a backend-failure path
that the successful smoke did not exercise: a native Stop throwing during Release while the
bank was still loaded had been followed by a native Release attempt. The service now returns
`BackendFailure` without attempting native release and leaves the handle unreleased so a later
Release can retry; if the bank becomes unavailable instead, cleanup succeeds without stale
native access. A native release failure after a successful stop still releases the handle.
Accessor disposal marks every remaining managed handle released even when native Stop fails.
These failure-injection paths are covered by fake-runtime automated tests only; no additional
in-game run was performed to re-exercise them. The passing observations above predate this
remediation and are retained unchanged.

## Prior context: ticket #3

The earlier ticket #3 isolated smoke reported `known=UnityNHxRoughness`, `missing=Missing`,
`malformed=InvalidIdentifier`, and `sameReference=true`. It also produced ModLog warnings.

This document records only the observations above. It makes no claims about other tickets or
about game runs that have not been observed.
