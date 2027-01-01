using Blasphemous.ModdingAPI;
using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UI;

namespace Blasphemous.AssetAccessor.TestMod;

internal sealed partial class TestMod : BlasMod
{
    private const int MaxStartupFrames = 1800;
    private const int SettleFramesAfterLevelLoad = 20;
    private const int AttemptIntervalFrames = 5;
    private const int PresentationHeartbeatFrames = 300;

    private bool _levelLoaded;
    private bool _smokeFinished;
    private int _updateCount;
    private int _framesSinceLevelLoaded;
    private int _presentedFrames;
    private GameObject? _overlayRoot;
    private RawImage? _presentedRawImage;
    private Image? _presentedSpriteImage;
    private Texture2D? _presentedTexture;
    private Sprite? _presentedSprite;

    internal TestMod()
        : base(ModInfo.ModId, ModInfo.ModName, ModInfo.ModAuthor, ModInfo.ModVersion)
    {
    }

    protected override void OnLevelLoaded(string oldLevel, string newLevel)
    {
        OnAudioSmokeLevelLoaded(newLevel);

        if (_smokeFinished)
        {
            return;
        }

        _levelLoaded = true;
        _framesSinceLevelLoaded = 0;
        ModLog.Info("[ASSET_ACCESSOR_SMOKE] LEVEL_LOADED level=" + newLevel, this);
    }

    protected override void OnUpdate()
    {
        UpdateAudioSmoke();
        UpdatePlaybackSmoke();

        if (_overlayRoot != null)
        {
            _presentedFrames++;
            if (_presentedFrames == 60
                || (_presentedFrames > 60 && (_presentedFrames % PresentationHeartbeatFrames) == 0))
            {
                LogVisiblePresentation();
            }
        }

        if (_smokeFinished)
        {
            return;
        }

        _updateCount++;
        if (!_levelLoaded)
        {
            if (_updateCount > MaxStartupFrames)
            {
                FinishWithFailure("no level was loaded within " + MaxStartupFrames + " main-thread frames");
            }

            return;
        }

        _framesSinceLevelLoaded++;
        if (_framesSinceLevelLoaded < SettleFramesAfterLevelLoad
            || (_framesSinceLevelLoaded % AttemptIntervalFrames) != 0)
        {
            return;
        }

        if (_updateCount > MaxStartupFrames)
        {
            FinishWithFailure(
                "the visual smoke did not find and verify original visuals within " + MaxStartupFrames + " main-thread frames");
            return;
        }

        try
        {
            RunSmokeAttempt();
        }
        catch (Exception exception)
        {
            FinishWithFailure("unexpected " + exception.GetType().Name + ": " + exception.Message);
        }
    }

    protected override void OnDispose()
    {
        DisposePlaybackSmoke();
        DisposeAudioSmoke();

        if (_overlayRoot != null)
        {
            UnityEngine.Object.Destroy(_overlayRoot);
            _overlayRoot = null;
        }
    }

    private void RunSmokeAttempt()
    {
        Texture2D? originalTexture;
        string? textureName;
        if (!TryFindKnownOriginalTexture(out originalTexture, out textureName))
        {
            return;
        }

        Sprite? originalSprite;
        string? spriteName;
        if (!TryFindKnownOriginalSprite(out originalSprite, out spriteName))
        {
            return;
        }

        string textureIdentifier = "texture:" + textureName;
        string spriteIdentifier = "sprite:" + spriteName;
        AssetResult<VisualCatalogEntry[]> catalog = AssetAccessorApi.GetVisualCatalog();
        if (catalog.FailureReason == AssetFailureReason.NotReady)
        {
            return;
        }

        if (!catalog.IsSuccess)
        {
            FinishWithFailure(
                "visual catalog lookup failed: reason=" + catalog.FailureReason
                + " diagnostic=" + catalog.Diagnostic);
            return;
        }

        VisualCatalogEntry[] entries = catalog.Value;
        if (entries == null)
        {
            FinishWithFailure("visual catalog succeeded without a result array");
            return;
        }

        if (entries.Length == 0)
        {
            FinishWithFailure("visual catalog was unexpectedly empty after live visuals were found");
            return;
        }

        int textureCount = 0;
        int spriteCount = 0;
        bool foundTexture = false;
        bool foundSprite = false;
        for (int index = 0; index < entries.Length; index++)
        {
            VisualCatalogEntry? entry = entries[index];
            if (entry == null || !IsCanonicalEntry(entry))
            {
                FinishWithFailure("catalog entry at index " + index + " had invalid kind or identifier metadata");
                return;
            }

            if (index > 0 && CompareCatalogEntries(entries[index - 1], entry) > 0)
            {
                FinishWithFailure("catalog entries were not in deterministic kind then ordinal identifier order");
                return;
            }

            if (entry.Kind == VisualAssetKind.Texture)
            {
                textureCount++;
            }
            else
            {
                spriteCount++;
            }

            if (entry.Identifier == textureIdentifier)
            {
                if (entry.Kind != VisualAssetKind.Texture || entry.IsAmbiguous)
                {
                    FinishWithFailure("chosen original texture was not listed as a unique texture catalog entry");
                    return;
                }

                foundTexture = true;
            }

            if (entry.Identifier == spriteIdentifier)
            {
                if (entry.Kind != VisualAssetKind.Sprite || entry.IsAmbiguous)
                {
                    FinishWithFailure("chosen original sprite was not listed as a unique sprite catalog entry");
                    return;
                }

                foundSprite = true;
            }
        }

        if (textureCount == 0 || spriteCount == 0 || !foundTexture || !foundSprite)
        {
            FinishWithFailure(
                "visual catalog did not contain the discovered originals: textures=" + textureCount
                + " sprites=" + spriteCount + " foundTexture=" + foundTexture + " foundSprite=" + foundSprite);
            return;
        }

        ModLog.Info(
            "[ASSET_ACCESSOR_SMOKE] CATALOG total=" + entries.Length
            + " textures=" + textureCount
            + " sprites=" + spriteCount
            + " ordered=true canonical=true",
            this);

        AssetResult<VisualCatalogEntry[]> textureOnly = AssetAccessorApi.GetVisualCatalog(VisualAssetKind.Texture);
        if (!ValidateKindFilter(textureOnly, VisualAssetKind.Texture, textureIdentifier, textureCount, "Texture"))
        {
            return;
        }

        AssetResult<VisualCatalogEntry[]> spriteOnly = AssetAccessorApi.GetVisualCatalog(VisualAssetKind.Sprite);
        if (!ValidateKindFilter(spriteOnly, VisualAssetKind.Sprite, spriteIdentifier, spriteCount, "Sprite"))
        {
            return;
        }

        AssetResult<VisualCatalogEntry[]> emptySearch = AssetAccessorApi.SearchVisualCatalog(string.Empty);
        if (!emptySearch.IsSuccess || emptySearch.Value == null)
        {
            FinishWithFailure(
                "empty catalog search failed: reason=" + emptySearch.FailureReason
                + " diagnostic=" + emptySearch.Diagnostic);
            return;
        }

        if (!SameCatalog(entries, emptySearch.Value))
        {
            FinishWithFailure("empty catalog search did not return the complete current catalog snapshot");
            return;
        }

        AssetResult<VisualCatalogEntry[]> textureSearch = AssetAccessorApi.SearchVisualCatalog(
            textureIdentifier,
            VisualAssetKind.Texture);
        if (!ValidateSearchResult(textureSearch, VisualAssetKind.Texture, textureIdentifier, textureCount, "texture"))
        {
            return;
        }

        AssetResult<VisualCatalogEntry[]> spriteSearch = AssetAccessorApi.SearchVisualCatalog(
            spriteIdentifier,
            VisualAssetKind.Sprite);
        if (!ValidateSearchResult(spriteSearch, VisualAssetKind.Sprite, spriteIdentifier, spriteCount, "sprite"))
        {
            return;
        }

        ModLog.Info(
            "[ASSET_ACCESSOR_SMOKE] SEARCH emptyTotal=" + emptySearch.Value.Length
            + " textureMatches=" + textureSearch.Value.Length
            + " spriteMatches=" + spriteSearch.Value.Length
            + " canonical=true",
            this);

        AssetResult<Texture2D> textureResult = AssetAccessorApi.GetTexture(textureIdentifier);
        if (!textureResult.IsSuccess)
        {
            FinishWithFailure(
                "known original texture lookup failed: identifier=" + textureIdentifier
                + " reason=" + textureResult.FailureReason + " diagnostic=" + textureResult.Diagnostic);
            return;
        }

        if (!ReferenceEquals(textureResult.Value, originalTexture))
        {
            FinishWithFailure("returned Texture2D was not the known original live Unity reference");
            return;
        }

        AssetResult<Sprite> spriteResult = AssetAccessorApi.GetSprite(spriteIdentifier);
        if (!spriteResult.IsSuccess)
        {
            FinishWithFailure(
                "known original sprite lookup failed: identifier=" + spriteIdentifier
                + " reason=" + spriteResult.FailureReason + " diagnostic=" + spriteResult.Diagnostic);
            return;
        }

        if (!ReferenceEquals(spriteResult.Value, originalSprite))
        {
            FinishWithFailure("returned Sprite was not the known original live Unity reference");
            return;
        }

        string missingSuffix = "AssetAccessor.SmokeProbe.Missing." + Guid.NewGuid().ToString("N");
        AssetResult<Texture2D> missingTexture = AssetAccessorApi.GetTexture("texture:" + missingSuffix);
        if (missingTexture.IsSuccess || missingTexture.FailureReason != AssetFailureReason.Missing)
        {
            FinishWithFailure(
                "missing texture lookup had unexpected outcome: reason=" + missingTexture.FailureReason
                + " diagnostic=" + missingTexture.Diagnostic);
            return;
        }

        AssetResult<Texture2D> malformedTexture = AssetAccessorApi.GetTexture("texture:");
        if (malformedTexture.IsSuccess || malformedTexture.FailureReason != AssetFailureReason.InvalidIdentifier)
        {
            FinishWithFailure(
                "malformed texture lookup had unexpected outcome: reason=" + malformedTexture.FailureReason
                + " diagnostic=" + malformedTexture.Diagnostic);
            return;
        }

        AssetResult<Sprite> missingSprite = AssetAccessorApi.GetSprite("sprite:" + missingSuffix);
        if (missingSprite.IsSuccess || missingSprite.FailureReason != AssetFailureReason.Missing)
        {
            FinishWithFailure(
                "missing sprite lookup had unexpected outcome: reason=" + missingSprite.FailureReason
                + " diagnostic=" + missingSprite.Diagnostic);
            return;
        }

        AssetResult<Sprite> malformedSprite = AssetAccessorApi.GetSprite("sprite:");
        if (malformedSprite.IsSuccess || malformedSprite.FailureReason != AssetFailureReason.InvalidIdentifier)
        {
            FinishWithFailure(
                "malformed sprite lookup had unexpected outcome: reason=" + malformedSprite.FailureReason
                + " diagnostic=" + malformedSprite.Diagnostic);
            return;
        }

        AssetResult<Sprite> wrongKindSprite = AssetAccessorApi.GetSprite(textureIdentifier);
        if (wrongKindSprite.IsSuccess || wrongKindSprite.FailureReason != AssetFailureReason.InvalidIdentifier)
        {
            FinishWithFailure(
                "texture identifier passed to GetSprite had unexpected outcome: reason=" + wrongKindSprite.FailureReason
                + " diagnostic=" + wrongKindSprite.Diagnostic);
            return;
        }

        AssetResult<Texture2D> repeatedTexture = AssetAccessorApi.GetTexture(textureIdentifier);
        AssetResult<Sprite> repeatedSprite = AssetAccessorApi.GetSprite(spriteIdentifier);
        if (!repeatedTexture.IsSuccess
            || !ReferenceEquals(repeatedTexture.Value, originalTexture)
            || !repeatedSprite.IsSuccess
            || !ReferenceEquals(repeatedSprite.Value, originalSprite))
        {
            FinishWithFailure("repeated live lookups did not return the same original references");
            return;
        }

        ModLog.Info(
            "[ASSET_ACCESSOR_SMOKE] LOOKUP texture=" + textureIdentifier
            + " sprite=" + spriteIdentifier
            + " textureSameReference=true spriteSameReference=true",
            this);

        RawImage rawImage;
        Image spriteImage;
        GameObject overlay = CreateOverlay(textureResult.Value, spriteResult.Value, out rawImage, out spriteImage);
        if (!ReferenceEquals(rawImage.texture, textureResult.Value)
            || !ReferenceEquals(spriteImage.sprite, spriteResult.Value)
            || !rawImage.enabled
            || !spriteImage.enabled)
        {
            UnityEngine.Object.Destroy(overlay);
            FinishWithFailure("created UI consumers were not visibly bound to the retrieved original references");
            return;
        }

        _overlayRoot = overlay;
        _presentedRawImage = rawImage;
        _presentedSpriteImage = spriteImage;
        _presentedTexture = textureResult.Value;
        _presentedSprite = spriteResult.Value;
        _presentedFrames = 0;
        _smokeFinished = true;

        ModLog.Info(
            "[ASSET_ACCESSOR_SMOKE] PRESENTING texture=" + textureIdentifier
            + " sprite=" + spriteIdentifier
            + " textureConsumer=RawImage.texture spriteConsumer=Image.sprite sustained=true",
            this);
        ModLog.Info(
            "[ASSET_ACCESSOR_SMOKE] PASS known=" + textureName
            + " missing=" + missingTexture.FailureReason
            + " malformed=" + malformedTexture.FailureReason
            + " sameReference=true"
            + " sprite=" + spriteName
            + " spriteMissing=" + missingSprite.FailureReason
            + " spriteMalformed=" + malformedSprite.FailureReason
            + " spriteSameReference=true"
            + " wrongKind=" + wrongKindSprite.FailureReason
            + " catalogTotal=" + entries.Length
            + " textures=" + textureCount
            + " sprites=" + spriteCount
            + " rawImageBound=true imageBound=true",
            this);
    }

    private bool ValidateKindFilter(
        AssetResult<VisualCatalogEntry[]> result,
        VisualAssetKind expectedKind,
        string requiredIdentifier,
        int expectedCount,
        string kindName)
    {
        if (!result.IsSuccess || result.Value == null)
        {
            FinishWithFailure(
                kindName + " kind filter failed: reason=" + result.FailureReason
                + " diagnostic=" + result.Diagnostic);
            return false;
        }

        if (result.Value.Length != expectedCount)
        {
            FinishWithFailure(
                kindName + " kind filter returned " + result.Value.Length
                + " entries instead of the catalog snapshot count " + expectedCount);
            return false;
        }

        bool foundRequired = false;
        foreach (VisualCatalogEntry entry in result.Value)
        {
            if (entry == null || entry.Kind != expectedKind || !IsCanonicalEntry(entry))
            {
                FinishWithFailure(kindName + " kind filter returned an entry of the wrong kind or identifier");
                return false;
            }

            if (entry.Identifier == requiredIdentifier)
            {
                foundRequired = true;
            }
        }

        if (!foundRequired)
        {
            FinishWithFailure(kindName + " kind filter omitted the known original visual");
            return false;
        }

        ModLog.Info(
            "[ASSET_ACCESSOR_SMOKE] FILTER kind=" + kindName + " entries=" + result.Value.Length + " onlyRequestedKind=true",
            this);
        return true;
    }

    private bool ValidateSearchResult(
        AssetResult<VisualCatalogEntry[]> result,
        VisualAssetKind expectedKind,
        string searchText,
        int fullKindCount,
        string kindName)
    {
        if (!result.IsSuccess || result.Value == null)
        {
            FinishWithFailure(
                kindName + " catalog search failed: reason=" + result.FailureReason
                + " diagnostic=" + result.Diagnostic);
            return false;
        }

        if (result.Value.Length == 0 || result.Value.Length > fullKindCount)
        {
            FinishWithFailure(
                kindName + " catalog search returned an invalid match count: " + result.Value.Length
                + " of " + fullKindCount + " " + kindName + " entries");
            return false;
        }

        bool foundRequired = false;
        foreach (VisualCatalogEntry entry in result.Value)
        {
            if (entry == null
                || entry.Kind != expectedKind
                || !IsCanonicalEntry(entry)
                || entry.Identifier.IndexOf(searchText, StringComparison.Ordinal) < 0)
            {
                FinishWithFailure(kindName + " catalog search returned a non-matching or non-canonical entry");
                return false;
            }

            if (entry.Identifier == searchText)
            {
                foundRequired = true;
            }
        }

        if (!foundRequired)
        {
            FinishWithFailure(kindName + " catalog search omitted the exact canonical identifier match");
            return false;
        }

        return true;
    }

    private static bool IsCanonicalEntry(VisualCatalogEntry entry)
    {
        if (string.IsNullOrEmpty(entry.Identifier))
        {
            return false;
        }

        if (entry.Kind == VisualAssetKind.Texture)
        {
            return entry.Identifier.StartsWith("texture:", StringComparison.Ordinal)
                && entry.Identifier.Length > "texture:".Length;
        }

        if (entry.Kind == VisualAssetKind.Sprite)
        {
            return entry.Identifier.StartsWith("sprite:", StringComparison.Ordinal)
                && entry.Identifier.Length > "sprite:".Length;
        }

        return false;
    }

    private static bool SameCatalog(VisualCatalogEntry[] expected, VisualCatalogEntry[] actual)
    {
        if (expected.Length != actual.Length)
        {
            return false;
        }

        for (int index = 0; index < expected.Length; index++)
        {
            VisualCatalogEntry left = expected[index];
            VisualCatalogEntry right = actual[index];
            if (left == null
                || right == null
                || left.Kind != right.Kind
                || left.Identifier != right.Identifier
                || left.IsAmbiguous != right.IsAmbiguous)
            {
                return false;
            }
        }

        return true;
    }

    private static int CompareCatalogEntries(VisualCatalogEntry left, VisualCatalogEntry right)
    {
        int kindComparison = string.CompareOrdinal(GetKindPrefix(left.Kind), GetKindPrefix(right.Kind));
        if (kindComparison != 0)
        {
            return kindComparison;
        }

        return string.CompareOrdinal(left.Identifier, right.Identifier);
    }

    private static string GetKindPrefix(VisualAssetKind kind)
    {
        return kind == VisualAssetKind.Sprite ? "sprite:" : "texture:";
    }

    private static bool TryFindKnownOriginalTexture(out Texture2D? candidate, out string? candidateName)
    {
        Dictionary<string, Texture2D> unique = new Dictionary<string, Texture2D>(StringComparer.Ordinal);
        HashSet<string> duplicates = new HashSet<string>(StringComparer.Ordinal);
        foreach (Texture2D texture in Resources.FindObjectsOfTypeAll<Texture2D>())
        {
            if (texture == null)
            {
                continue;
            }

            string name = texture.name;
            if (!IsSelectableName(name, duplicates))
            {
                continue;
            }

            if (unique.ContainsKey(name))
            {
                unique.Remove(name);
                duplicates.Add(name);
            }
            else
            {
                unique.Add(name, texture);
            }
        }

        candidate = null;
        candidateName = null;
        long bestArea = 0;
        foreach (KeyValuePair<string, Texture2D> pair in unique)
        {
            Texture2D texture = pair.Value;
            if (texture == null
                || pair.Key.StartsWith("Unity", StringComparison.Ordinal)
                || texture.width < 64
                || texture.height < 64)
            {
                continue;
            }

            long area = (long)texture.width * texture.height;
            if (candidateName == null
                || area > bestArea
                || (area == bestArea && string.CompareOrdinal(pair.Key, candidateName) < 0))
            {
                candidate = texture;
                candidateName = pair.Key;
                bestArea = area;
            }
        }

        return !ReferenceEquals(candidate, null);
    }

    private static bool TryFindKnownOriginalSprite(out Sprite? candidate, out string? candidateName)
    {
        Dictionary<string, Sprite> unique = new Dictionary<string, Sprite>(StringComparer.Ordinal);
        HashSet<string> duplicates = new HashSet<string>(StringComparer.Ordinal);
        foreach (Sprite sprite in Resources.FindObjectsOfTypeAll<Sprite>())
        {
            if (sprite == null)
            {
                continue;
            }

            string name = sprite.name;
            if (!IsSelectableName(name, duplicates))
            {
                continue;
            }

            if (unique.ContainsKey(name))
            {
                unique.Remove(name);
                duplicates.Add(name);
            }
            else
            {
                unique.Add(name, sprite);
            }
        }

        candidate = null;
        candidateName = null;
        long bestArea = 0;
        foreach (KeyValuePair<string, Sprite> pair in unique)
        {
            Sprite sprite = pair.Value;
            if (sprite == null
                || pair.Key.StartsWith("Unity", StringComparison.Ordinal)
                || sprite.texture == null)
            {
                continue;
            }

            Rect rect = sprite.rect;
            if (rect.width < 32f || rect.height < 32f)
            {
                continue;
            }

            long area = (long)rect.width * (long)rect.height;
            if (candidateName == null
                || area > bestArea
                || (area == bestArea && string.CompareOrdinal(pair.Key, candidateName) < 0))
            {
                candidate = sprite;
                candidateName = pair.Key;
                bestArea = area;
            }
        }

        return !ReferenceEquals(candidate, null);
    }

    private static bool IsSelectableName(string? name, HashSet<string> duplicates)
    {
        if (name == null || name.Length == 0)
        {
            return false;
        }

        return name.Trim().Length == name.Length && !duplicates.Contains(name);
    }

    private static GameObject CreateOverlay(
        Texture2D texture,
        Sprite sprite,
        out RawImage rawImage,
        out Image spriteImage)
    {
        GameObject canvasObject = new GameObject(
            "AssetAccessorSmokeOverlay",
            typeof(RectTransform),
            typeof(Canvas),
            typeof(CanvasScaler));
        Canvas canvas = canvasObject.GetComponent<Canvas>();
        canvas.renderMode = RenderMode.ScreenSpaceOverlay;
        canvas.sortingOrder = 32000;
        CanvasScaler scaler = canvasObject.GetComponent<CanvasScaler>();
        scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
        scaler.referenceResolution = new Vector2(1280f, 720f);
        scaler.screenMatchMode = CanvasScaler.ScreenMatchMode.Expand;

        GameObject backdropObject = new GameObject("Backdrop", typeof(RectTransform), typeof(Image));
        RectTransform backdropRect = (RectTransform)backdropObject.transform;
        backdropRect.SetParent(canvasObject.transform, false);
        backdropRect.anchorMin = Vector2.zero;
        backdropRect.anchorMax = Vector2.one;
        backdropRect.pivot = new Vector2(0.5f, 0.5f);
        backdropRect.offsetMin = Vector2.zero;
        backdropRect.offsetMax = Vector2.zero;
        Image backdrop = backdropObject.GetComponent<Image>();
        backdrop.color = new Color(0.025f, 0.025f, 0.035f, 0.90f);
        backdrop.raycastTarget = false;

        Color captionColor = new Color(0.97f, 0.89f, 0.69f, 1f);
        Color secondaryColor = new Color(0.78f, 0.80f, 0.84f, 1f);
        Font? font = null;
        try
        {
            font = Resources.GetBuiltinResource<Font>("Arial.ttf");
        }
        catch
        {
            font = null;
        }

        CreateLabel(
            "Title",
            canvasObject.transform,
            new Vector2(0f, 324f),
            new Vector2(1200f, 44f),
            "ASSET ACCESSOR SMOKE - LIVE ORIGINAL VISUALS",
            28,
            FontStyle.Bold,
            captionColor,
            font);
        CreateLabel(
            "Subtitle",
            canvasObject.transform,
            new Vector2(0f, 288f),
            new Vector2(1200f, 30f),
            "production catalog + search + typed lookup -> ordinary Unity UI",
            18,
            FontStyle.Normal,
            secondaryColor,
            font);
        CreateLabel(
            "TextureHeader",
            canvasObject.transform,
            new Vector2(-315f, 246f),
            new Vector2(580f, 32f),
            "ORIGINAL TEXTURE2D -> RawImage.texture",
            20,
            FontStyle.Bold,
            captionColor,
            font);
        CreateLabel(
            "SpriteHeader",
            canvasObject.transform,
            new Vector2(315f, 246f),
            new Vector2(580f, 32f),
            "ORIGINAL SPRITE -> Image.sprite",
            20,
            FontStyle.Bold,
            captionColor,
            font);

        RectTransform textureBox = CreateRectTransform(
            "TexturePanel",
            canvasObject.transform,
            new Vector2(-315f, -10f),
            new Vector2(590f, 456f));
        Image texturePanel = textureBox.gameObject.AddComponent<Image>();
        texturePanel.color = new Color(0.10f, 0.105f, 0.14f, 0.98f);
        texturePanel.raycastTarget = false;

        RectTransform spriteBox = CreateRectTransform(
            "SpritePanel",
            canvasObject.transform,
            new Vector2(315f, -10f),
            new Vector2(590f, 456f));
        Image spritePanel = spriteBox.gameObject.AddComponent<Image>();
        spritePanel.color = new Color(0.10f, 0.105f, 0.14f, 0.98f);
        spritePanel.raycastTarget = false;

        RectTransform texturePreview = CreateRectTransform(
            "TexturePreview",
            textureBox,
            Vector2.zero,
            FitSize(texture.width, texture.height, 550f, 416f));
        rawImage = texturePreview.gameObject.AddComponent<RawImage>();
        rawImage.texture = texture;
        rawImage.color = Color.white;
        rawImage.raycastTarget = false;

        RectTransform spritePreview = CreateRectTransform(
            "SpritePreview",
            spriteBox,
            Vector2.zero,
            FitSize(sprite.rect.width, sprite.rect.height, 550f, 416f));
        spriteImage = spritePreview.gameObject.AddComponent<Image>();
        spriteImage.sprite = sprite;
        spriteImage.color = Color.white;
        spriteImage.preserveAspect = true;
        spriteImage.raycastTarget = false;

        CreateLabel(
            "TextureIdentifier",
            canvasObject.transform,
            new Vector2(-315f, -264f),
            new Vector2(590f, 42f),
            "texture:" + texture.name,
            17,
            FontStyle.Normal,
            captionColor,
            font,
            true);
        CreateLabel(
            "SpriteIdentifier",
            canvasObject.transform,
            new Vector2(315f, -264f),
            new Vector2(590f, 42f),
            "sprite:" + sprite.name,
            17,
            FontStyle.Normal,
            captionColor,
            font,
            true);
        CreateLabel(
            "Footer",
            canvasObject.transform,
            new Vector2(0f, -316f),
            new Vector2(1200f, 30f),
            "Live original references verified by identity; catalog entries and search results retain canonical identifiers.",
            16,
            FontStyle.Normal,
            secondaryColor,
            font);

        UnityEngine.Object.DontDestroyOnLoad(canvasObject);
        return canvasObject;
    }

    private static RectTransform CreateRectTransform(
        string name,
        Transform parent,
        Vector2 anchoredPosition,
        Vector2 size)
    {
        GameObject gameObject = new GameObject(name, typeof(RectTransform));
        RectTransform rect = (RectTransform)gameObject.transform;
        rect.SetParent(parent, false);
        rect.anchorMin = new Vector2(0.5f, 0.5f);
        rect.anchorMax = new Vector2(0.5f, 0.5f);
        rect.pivot = new Vector2(0.5f, 0.5f);
        rect.anchoredPosition = anchoredPosition;
        rect.sizeDelta = size;
        return rect;
    }

    private static Text CreateLabel(
        string name,
        Transform parent,
        Vector2 anchoredPosition,
        Vector2 size,
        string text,
        int fontSize,
        FontStyle fontStyle,
        Color color,
        Font? font,
        bool bestFit = false)
    {
        RectTransform rect = CreateRectTransform(name, parent, anchoredPosition, size);
        Text label = rect.gameObject.AddComponent<Text>();
        if (font != null)
        {
            label.font = font;
        }

        label.text = text;
        label.fontSize = fontSize;
        label.fontStyle = fontStyle;
        label.color = color;
        label.alignment = TextAnchor.MiddleCenter;
        label.horizontalOverflow = HorizontalWrapMode.Wrap;
        label.verticalOverflow = VerticalWrapMode.Overflow;
        label.supportRichText = false;
        label.raycastTarget = false;
        if (bestFit)
        {
            label.resizeTextForBestFit = true;
            label.resizeTextMinSize = 10;
            label.resizeTextMaxSize = fontSize;
        }

        return label;
    }

    private static Vector2 FitSize(float width, float height, float maxWidth, float maxHeight)
    {
        if (width <= 0f || height <= 0f)
        {
            return new Vector2(maxWidth, maxHeight);
        }

        float aspect = width / height;
        if (aspect >= maxWidth / maxHeight)
        {
            return new Vector2(maxWidth, maxWidth / aspect);
        }

        return new Vector2(maxHeight * aspect, maxHeight);
    }

    private void LogVisiblePresentation()
    {
        bool rawImageBound = _presentedRawImage != null
            && ReferenceEquals(_presentedRawImage.texture, _presentedTexture);
        bool imageBound = _presentedSpriteImage != null
            && ReferenceEquals(_presentedSpriteImage.sprite, _presentedSprite);
        ModLog.Info(
            "[ASSET_ACCESSOR_SMOKE] VISIBLE frames=" + _presentedFrames
            + " rawImageBound=" + (rawImageBound ? "true" : "false")
            + " imageBound=" + (imageBound ? "true" : "false"),
            this);
    }

    private void FinishWithFailure(string reason)
    {
        if (_smokeFinished)
        {
            return;
        }

        _smokeFinished = true;
        if (_overlayRoot != null)
        {
            UnityEngine.Object.Destroy(_overlayRoot);
            _overlayRoot = null;
        }

        ModLog.Error("[ASSET_ACCESSOR_SMOKE] FAIL " + reason, this);
    }
}
