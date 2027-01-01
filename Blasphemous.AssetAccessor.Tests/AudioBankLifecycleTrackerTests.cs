using Blasphemous.AssetAccessor.Internal;
using FMOD;
using System;
using Xunit;

namespace Blasphemous.AssetAccessor.Tests;

public sealed class AudioBankLifecycleTrackerTests
{
    private static readonly IntPtr SystemHandle = new IntPtr(0x100);
    private static readonly IntPtr BankHandle = new IntPtr(0x200);
    private static readonly Guid BankId = new Guid("a741f1ca-adf4-42cd-8e0e-d36b59d75183");
    private static readonly IntPtr[] EventHandles = { new IntPtr(0x301), new IntPtr(0x302) };

    [Fact]
    public void UnloadNotificationCreatesNewGenerationForIdenticalHandlesWithoutAnInterveningLookup()
    {
        AudioBankLifecycleTracker tracker = new AudioBankLifecycleTracker();
        tracker.EnsureRegistered(SystemHandle, () => RESULT.OK);

        tracker.BeginDiscovery();
        AudioBankGeneration first = tracker.ObserveBank(
            SystemHandle,
            BankId,
            BankHandle,
            new[] { EventHandles[0], EventHandles[1] });
        tracker.CommitDiscovery();

        // Models FMOD's BANK_UNLOAD notification between a resource lookup and the reload.
        // No accessor discovery or metadata call occurs between the unload and reload here.
        tracker.NotifyBankUnload(SystemHandle, BankHandle);
        tracker.BeginDiscovery();
        AudioBankGeneration second = tracker.ObserveBank(
            SystemHandle,
            BankId,
            new IntPtr(BankHandle.ToInt64()),
            new[] { new IntPtr(EventHandles[0].ToInt64()), new IntPtr(EventHandles[1].ToInt64()) });
        tracker.CommitDiscovery();

        Assert.NotSame(first, second);
        Assert.Equal(0, first.UnloadEpoch);
        Assert.Equal(1, second.UnloadEpoch);
        Assert.Equal(BankId, second.BankId);
        Assert.Equal(SystemHandle, second.SystemHandle);
        Assert.Equal(BankHandle, second.BankHandle);
        Assert.Equal(BankHandle, first.BankHandle);
    }

    [Fact]
    public void RegistrationRunsOncePerSystemAndIsNotResetByDiscovery()
    {
        AudioBankLifecycleTracker tracker = new AudioBankLifecycleTracker();
        int registrations = 0;

        tracker.EnsureRegistered(SystemHandle, () =>
        {
            registrations++;
            return RESULT.OK;
        });
        tracker.EnsureRegistered(SystemHandle, () =>
        {
            registrations++;
            return RESULT.OK;
        });
        tracker.BeginDiscovery();
        AudioBankGeneration first = tracker.ObserveBank(SystemHandle, BankId, BankHandle, EventHandles);
        tracker.CommitDiscovery();
        tracker.EnsureRegistered(SystemHandle, () =>
        {
            registrations++;
            return RESULT.OK;
        });
        tracker.BeginDiscovery();
        AudioBankGeneration second = tracker.ObserveBank(SystemHandle, BankId, BankHandle, EventHandles);

        Assert.Equal(1, registrations);
        Assert.Same(first, second);
    }

    [Fact]
    public void FailedRegistrationThrowsAndCanBeRetried()
    {
        AudioBankLifecycleTracker tracker = new AudioBankLifecycleTracker();
        int registrations = 0;

        InvalidOperationException failure = Assert.Throws<InvalidOperationException>(() =>
            tracker.EnsureRegistered(SystemHandle, () =>
            {
                registrations++;
                return RESULT.ERR_INTERNAL;
            }));
        tracker.EnsureRegistered(SystemHandle, () =>
        {
            registrations++;
            return RESULT.OK;
        });
        tracker.EnsureRegistered(SystemHandle, () =>
        {
            registrations++;
            return RESULT.OK;
        });

        Assert.Contains("ERR_INTERNAL", failure.Message, StringComparison.Ordinal);
        Assert.Equal(2, registrations);
    }

    [Fact]
    public void UnloadSignalOnlyInvalidatesItsOwnSystemAndBankHandle()
    {
        AudioBankLifecycleTracker tracker = new AudioBankLifecycleTracker();
        tracker.EnsureRegistered(SystemHandle, () => RESULT.OK);
        tracker.BeginDiscovery();
        AudioBankGeneration first = tracker.ObserveBank(SystemHandle, BankId, BankHandle, EventHandles);
        tracker.CommitDiscovery();

        tracker.NotifyBankUnload(SystemHandle, new IntPtr(0x201));
        tracker.NotifyBankUnload(new IntPtr(0x101), BankHandle);
        tracker.BeginDiscovery();
        AudioBankGeneration unchanged = tracker.ObserveBank(SystemHandle, BankId, BankHandle, EventHandles);
        tracker.CommitDiscovery();
        Assert.Same(first, unchanged);

        tracker.NotifyBankUnload(new IntPtr(SystemHandle.ToInt64()), new IntPtr(BankHandle.ToInt64()));
        tracker.BeginDiscovery();
        AudioBankGeneration changed = tracker.ObserveBank(SystemHandle, BankId, BankHandle, EventHandles);
        tracker.CommitDiscovery();
        Assert.NotSame(first, changed);
        Assert.Equal(1, changed.UnloadEpoch);
    }

    [Fact]
    public void DifferentHandlesOrEventFingerprintsCreateNewGenerations()
    {
        AudioBankLifecycleTracker tracker = new AudioBankLifecycleTracker();
        tracker.EnsureRegistered(SystemHandle, () => RESULT.OK);
        tracker.BeginDiscovery();
        AudioBankGeneration first = tracker.ObserveBank(SystemHandle, BankId, BankHandle, EventHandles);
        tracker.CommitDiscovery();

        tracker.BeginDiscovery();
        AudioBankGeneration newBankHandle = tracker.ObserveBank(
            SystemHandle,
            BankId,
            new IntPtr(0x202),
            EventHandles);
        tracker.CommitDiscovery();
        tracker.BeginDiscovery();
        AudioBankGeneration newEventHandle = tracker.ObserveBank(
            SystemHandle,
            BankId,
            BankHandle,
            new[] { EventHandles[0], new IntPtr(0x303) });
        tracker.CommitDiscovery();

        Assert.NotSame(first, newBankHandle);
        Assert.Equal(0, newBankHandle.UnloadEpoch);
        Assert.NotSame(first, newEventHandle);
        Assert.NotSame(newBankHandle, newEventHandle);
        Assert.Equal(0, newEventHandle.UnloadEpoch);
    }

    [Fact]
    public void RepeatedUnloadNotificationsKeepIncreasingTheEpoch()
    {
        AudioBankLifecycleTracker tracker = new AudioBankLifecycleTracker();
        tracker.EnsureRegistered(SystemHandle, () => RESULT.OK);
        tracker.NotifyBankUnload(SystemHandle, BankHandle);
        tracker.NotifyBankUnload(SystemHandle, BankHandle);
        tracker.NotifyBankUnload(SystemHandle, BankHandle);
        tracker.BeginDiscovery();

        AudioBankGeneration generation = tracker.ObserveBank(SystemHandle, BankId, BankHandle, EventHandles);

        Assert.Equal(3, generation.UnloadEpoch);
    }

    [Fact]
    public void UncommittedDiscoveryDoesNotBecomeThePreviousGeneration()
    {
        AudioBankLifecycleTracker tracker = new AudioBankLifecycleTracker();
        tracker.EnsureRegistered(SystemHandle, () => RESULT.OK);
        tracker.BeginDiscovery();
        AudioBankGeneration first = tracker.ObserveBank(SystemHandle, BankId, BankHandle, EventHandles);
        tracker.CommitDiscovery();

        tracker.NotifyBankUnload(SystemHandle, BankHandle);
        tracker.BeginDiscovery();
        tracker.ObserveBank(SystemHandle, BankId, BankHandle, EventHandles);
        // Simulates a discovery that failed before commit, followed by a successful rediscovery.
        tracker.BeginDiscovery();
        AudioBankGeneration recovered = tracker.ObserveBank(SystemHandle, BankId, BankHandle, EventHandles);

        Assert.NotSame(first, recovered);
        Assert.Equal(1, recovered.UnloadEpoch);
    }

    [Fact]
    public void UnityCallbackRoutesTheBankUnloadCommandDataToTheStronglyHeldObserver()
    {
        IntPtr systemHandle = new IntPtr(0x900);
        IntPtr bankHandle = new IntPtr(0x901);
        IntPtr[] eventHandles = { new IntPtr(0x902) };
        FMOD.Studio.SYSTEM_CALLBACK callback = UnityAudioBankLifecycle.Callback;

        Assert.NotNull(callback);
        Assert.Same(callback, UnityAudioBankLifecycle.Callback);
        AudioBankLifecycleTracker tracker = UnityAudioBankLifecycle.Tracker;
        tracker.BeginDiscovery();
        AudioBankGeneration first = tracker.ObserveBank(
            systemHandle,
            BankId,
            bankHandle,
            eventHandles);
        tracker.CommitDiscovery();

        RESULT otherEvent = callback(
            systemHandle,
            FMOD.Studio.SYSTEM_CALLBACK_TYPE.PREUPDATE,
            bankHandle,
            IntPtr.Zero);
        tracker.BeginDiscovery();
        AudioBankGeneration unchanged = tracker.ObserveBank(
            systemHandle,
            BankId,
            bankHandle,
            eventHandles);
        tracker.CommitDiscovery();
        Assert.Equal(RESULT.OK, otherEvent);
        Assert.Same(first, unchanged);

        RESULT unloadEvent = callback(
            systemHandle,
            FMOD.Studio.SYSTEM_CALLBACK_TYPE.BANK_UNLOAD,
            bankHandle,
            IntPtr.Zero);
        tracker.BeginDiscovery();
        AudioBankGeneration afterUnload = tracker.ObserveBank(
            systemHandle,
            BankId,
            bankHandle,
            eventHandles);
        tracker.CommitDiscovery();

        Assert.Equal(RESULT.OK, unloadEvent);
        Assert.NotSame(first, afterUnload);
        Assert.Equal(first.UnloadEpoch + 1, afterUnload.UnloadEpoch);
    }

    [Fact]
    public void UnloadDuringDiscoveryPreventsTheRacySnapshotFromBeingCommitted()
    {
        IntPtr systemHandle = new IntPtr(0xA00);
        IntPtr bankHandle = new IntPtr(0xA01);
        IntPtr[] eventHandles = { new IntPtr(0xA02) };
        AudioBankLifecycleTracker tracker = new AudioBankLifecycleTracker();
        tracker.EnsureRegistered(systemHandle, () => RESULT.OK);
        tracker.BeginDiscovery();
        AudioBankGeneration first = tracker.ObserveBank(
            systemHandle,
            BankId,
            bankHandle,
            eventHandles);
        Assert.True(tracker.CommitDiscovery());

        tracker.BeginDiscovery();
        tracker.ObserveBank(systemHandle, BankId, bankHandle, eventHandles);
        tracker.NotifyBankUnload(systemHandle, bankHandle);
        bool committed = tracker.CommitDiscovery();
        tracker.BeginDiscovery();
        AudioBankGeneration recovered = tracker.ObserveBank(
            systemHandle,
            BankId,
            bankHandle,
            eventHandles);
        Assert.True(tracker.CommitDiscovery());

        Assert.False(committed);
        Assert.NotSame(first, recovered);
        Assert.Equal(first.UnloadEpoch + 1, recovered.UnloadEpoch);
    }

    [Fact]
    public void PlaybackGenerationIsCurrentOnlyWhileItsExactCommittedGenerationRemainsLoaded()
    {
        IntPtr systemHandle = new IntPtr(0xB00);
        IntPtr bankHandle = new IntPtr(0xB01);
        IntPtr[] eventHandles = { new IntPtr(0xB02) };
        AudioBankLifecycleTracker tracker = new AudioBankLifecycleTracker();
        tracker.EnsureRegistered(systemHandle, () => RESULT.OK);

        Assert.False(tracker.IsCurrent(null!));

        tracker.BeginDiscovery();
        AudioBankGeneration pending = tracker.ObserveBank(systemHandle, BankId, bankHandle, eventHandles);
        Assert.False(tracker.IsCurrent(pending));
        Assert.True(tracker.CommitDiscovery());
        Assert.True(tracker.IsCurrent(pending));

        tracker.NotifyBankUnload(systemHandle, bankHandle);
        Assert.False(tracker.IsCurrent(pending));

        // A reload can reuse both native handles; the old generation must never become current again.
        tracker.BeginDiscovery();
        AudioBankGeneration reloaded = tracker.ObserveBank(systemHandle, BankId, bankHandle, eventHandles);
        Assert.False(tracker.IsCurrent(pending));
        Assert.False(tracker.IsCurrent(reloaded));
        Assert.True(tracker.CommitDiscovery());
        Assert.False(tracker.IsCurrent(pending));
        Assert.True(tracker.IsCurrent(reloaded));
        Assert.NotSame(pending, reloaded);
    }
}
