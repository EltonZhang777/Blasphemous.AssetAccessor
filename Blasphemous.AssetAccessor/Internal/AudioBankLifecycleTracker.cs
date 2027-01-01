using FMOD;
using System;
using System.Collections.Generic;

namespace Blasphemous.AssetAccessor.Internal;

// Assigns an immutable generation token to each loaded bank instance. FMOD's BANK_UNLOAD
// notification increments the epoch for a bank handle even when the OS reuses that handle for
// a later load, so native handle equality alone never preserves an obsolete generation.
internal sealed class AudioBankLifecycleTracker
{
    private readonly object _gate = new object();
    private readonly HashSet<IntPtr> _registeredSystems = new HashSet<IntPtr>();
    private readonly Dictionary<BankHandleKey, long> _unloadEpochs =
        new Dictionary<BankHandleKey, long>();
    private long _unloadSequence;
    private Dictionary<BankHandleKey, AudioBankGeneration> _generations =
        new Dictionary<BankHandleKey, AudioBankGeneration>();
    private Dictionary<BankHandleKey, AudioBankGeneration> _pendingGenerations;
    private long _pendingDiscoverySequence;

    internal void EnsureRegistered(IntPtr systemHandle, Func<RESULT> register)
    {
        if (systemHandle == IntPtr.Zero)
        {
            throw new ArgumentException("A valid FMOD Studio system handle is required.", nameof(systemHandle));
        }

        if (register == null)
        {
            throw new ArgumentNullException(nameof(register));
        }

        lock (_gate)
        {
            if (_registeredSystems.Contains(systemHandle))
            {
                return;
            }

            RESULT result = register();
            if (result != RESULT.OK)
            {
                throw new InvalidOperationException(
                    "FMOD Studio could not register the bank unload lifecycle observer (result "
                    + result
                    + ").");
            }

            _registeredSystems.Add(systemHandle);
        }
    }

    internal void NotifyBankUnload(IntPtr systemHandle, IntPtr bankHandle)
    {
        if (systemHandle == IntPtr.Zero || bankHandle == IntPtr.Zero)
        {
            return;
        }

        lock (_gate)
        {
            BankHandleKey key = new BankHandleKey(systemHandle, bankHandle);
            long epoch;
            _unloadEpochs.TryGetValue(key, out epoch);
            _unloadEpochs[key] = epoch + 1;
            _unloadSequence++;
        }
    }

    internal void BeginDiscovery()
    {
        lock (_gate)
        {
            _pendingGenerations = new Dictionary<BankHandleKey, AudioBankGeneration>();
            _pendingDiscoverySequence = _unloadSequence;
        }
    }

    internal AudioBankGeneration ObserveBank(
        IntPtr systemHandle,
        Guid bankId,
        IntPtr bankHandle,
        IntPtr[] eventHandles)
    {
        if (eventHandles == null)
        {
            throw new ArgumentNullException(nameof(eventHandles));
        }

        lock (_gate)
        {
            if (_pendingGenerations == null)
            {
                throw new InvalidOperationException("BeginDiscovery must be called before observing banks.");
            }

            BankHandleKey key = new BankHandleKey(systemHandle, bankHandle);
            long unloadEpoch;
            _unloadEpochs.TryGetValue(key, out unloadEpoch);
            AudioBankGeneration existing;
            if (!_pendingGenerations.TryGetValue(key, out existing)
                && !_generations.TryGetValue(key, out existing))
            {
                existing = null;
            }

            AudioBankGeneration generation = existing != null
                && existing.Matches(bankId, unloadEpoch, eventHandles)
                    ? existing
                    : new AudioBankGeneration(systemHandle, bankId, bankHandle, unloadEpoch, eventHandles);
            _pendingGenerations[key] = generation;
            return generation;
        }
    }

    internal bool CommitDiscovery()
    {
        lock (_gate)
        {
            if (_pendingGenerations == null)
            {
                throw new InvalidOperationException("BeginDiscovery must be called before committing a discovery.");
            }

            if (_pendingDiscoverySequence != _unloadSequence)
            {
                // A bank unloaded while the caller was reading native data. Do not install a
                // snapshot that may mix pre-unload and post-unload observations; the caller
                // fails conservatively and can rediscover on a later call.
                _pendingGenerations = null;
                return false;
            }

            _generations = _pendingGenerations;
            _pendingGenerations = null;
            return true;
        }
    }

    internal bool IsCurrent(AudioBankGeneration generation)
    {
        if (generation == null)
        {
            return false;
        }

        lock (_gate)
        {
            BankHandleKey key = new BankHandleKey(generation.SystemHandle, generation.BankHandle);
            AudioBankGeneration committed;
            if (!_generations.TryGetValue(key, out committed) || !ReferenceEquals(committed, generation))
            {
                return false;
            }

            long unloadEpoch;
            _unloadEpochs.TryGetValue(key, out unloadEpoch);
            return unloadEpoch == generation.UnloadEpoch;
        }
    }

    private struct BankHandleKey : IEquatable<BankHandleKey>
    {
        private readonly IntPtr _systemHandle;
        private readonly IntPtr _bankHandle;

        public BankHandleKey(IntPtr systemHandle, IntPtr bankHandle)
        {
            _systemHandle = systemHandle;
            _bankHandle = bankHandle;
        }

        public bool Equals(BankHandleKey other)
        {
            return _systemHandle == other._systemHandle && _bankHandle == other._bankHandle;
        }

        public override bool Equals(object obj)
        {
            return obj is BankHandleKey && Equals((BankHandleKey)obj);
        }

        public override int GetHashCode()
        {
            return (_systemHandle.GetHashCode() * 397) ^ _bankHandle.GetHashCode();
        }
    }
}

internal sealed class AudioBankGeneration
{
    private readonly IntPtr[] _eventHandles;

    internal AudioBankGeneration(
        IntPtr systemHandle,
        Guid bankId,
        IntPtr bankHandle,
        long unloadEpoch,
        IntPtr[] eventHandles)
    {
        SystemHandle = systemHandle;
        BankId = bankId;
        BankHandle = bankHandle;
        UnloadEpoch = unloadEpoch;
        _eventHandles = new IntPtr[eventHandles.Length];
        Array.Copy(eventHandles, _eventHandles, eventHandles.Length);
    }

    internal IntPtr SystemHandle { get; }

    internal Guid BankId { get; }

    internal IntPtr BankHandle { get; }

    internal long UnloadEpoch { get; }

    internal bool Matches(Guid bankId, long unloadEpoch, IntPtr[] eventHandles)
    {
        if (BankId != bankId || UnloadEpoch != unloadEpoch || _eventHandles.Length != eventHandles.Length)
        {
            return false;
        }

        for (int index = 0; index < _eventHandles.Length; index++)
        {
            if (_eventHandles[index] != eventHandles[index])
            {
                return false;
            }
        }

        return true;
    }
}
