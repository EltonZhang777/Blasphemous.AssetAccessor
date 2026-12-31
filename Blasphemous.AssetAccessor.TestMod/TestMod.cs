using Blasphemous.ModdingAPI;
using System;
using System.Collections.Generic;
using UnityEngine;

namespace Blasphemous.AssetAccessor.TestMod;

internal sealed class TestMod : BlasMod
{
    private bool _smokeFinished;
    private int _updateCount;

    internal TestMod()
        : base(ModInfo.ModId, ModInfo.ModName, ModInfo.ModAuthor, ModInfo.ModVersion)
    {
    }

    protected override void OnUpdate()
    {
        if (_smokeFinished)
        {
            return;
        }

        _updateCount++;
        Texture2D? candidate;
        string? candidateName;
        if (!TryFindUniqueTexture(out candidate, out candidateName))
        {
            if (_updateCount > 600)
            {
                FinishWithFailure("no live uniquely named Texture2D was discovered within 600 frames");
            }

            return;
        }

        AssetResult<Texture2D> result = AssetAccessorApi.GetTexture("texture:" + candidateName);
        if (result.FailureReason == AssetFailureReason.NotReady)
        {
            if (_updateCount > 600)
            {
                FinishWithFailure("facade remained NotReady after 600 main-thread frames: " + result.Diagnostic);
            }

            return;
        }

        if (!result.IsSuccess)
        {
            FinishWithFailure(
                "known texture lookup failed: identifier=texture:" + candidateName
                + " reason=" + result.FailureReason + " diagnostic=" + result.Diagnostic);
            return;
        }

        if (!ReferenceEquals(result.Value, candidate))
        {
            FinishWithFailure("returned texture was not the resolved UnityEngine.Texture2D reference");
            return;
        }

        string missingIdentifier = "texture:AssetAccessor.SmokeProbe.Missing." + Guid.NewGuid().ToString("N");
        AssetResult<Texture2D> missing = AssetAccessorApi.GetTexture(missingIdentifier);
        if (missing.IsSuccess || missing.FailureReason != AssetFailureReason.Missing)
        {
            FinishWithFailure(
                "missing lookup had unexpected outcome: reason=" + missing.FailureReason
                + " diagnostic=" + missing.Diagnostic);
            return;
        }

        AssetResult<Texture2D> malformed = AssetAccessorApi.GetTexture("texture:");
        if (malformed.IsSuccess || malformed.FailureReason != AssetFailureReason.InvalidIdentifier)
        {
            FinishWithFailure(
                "malformed lookup had unexpected outcome: reason=" + malformed.FailureReason
                + " diagnostic=" + malformed.Diagnostic);
            return;
        }

        _smokeFinished = true;
        ModLog.Info(
            "[ASSET_ACCESSOR_SMOKE] PASS known=" + candidateName
            + " missing=" + missing.FailureReason
            + " malformed=" + malformed.FailureReason
            + " sameReference=true",
            this);
    }

    private void FinishWithFailure(string reason)
    {
        _smokeFinished = true;
        ModLog.Error("[ASSET_ACCESSOR_SMOKE] FAIL " + reason, this);
    }

    private static bool TryFindUniqueTexture(out Texture2D? candidate, out string? candidateName)
    {
        Dictionary<string, Texture2D> unique = new Dictionary<string, Texture2D>(StringComparer.Ordinal);
        HashSet<string> duplicates = new HashSet<string>(StringComparer.Ordinal);
        foreach (Texture2D texture in Resources.FindObjectsOfTypeAll<Texture2D>())
        {
            if (texture == null
                || string.IsNullOrEmpty(texture.name)
                || texture.name.Trim().Length != texture.name.Length
                || duplicates.Contains(texture.name))
            {
                continue;
            }

            if (unique.ContainsKey(texture.name))
            {
                unique.Remove(texture.name);
                duplicates.Add(texture.name);
            }
            else
            {
                unique.Add(texture.name, texture);
            }
        }

        candidate = null;
        candidateName = null;
        foreach (KeyValuePair<string, Texture2D> pair in unique)
        {
            candidate = pair.Value;
            candidateName = pair.Key;
            break;
        }

        return !ReferenceEquals(candidate, null);
    }
}
