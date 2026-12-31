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

## Prior context: ticket #3

The earlier ticket #3 isolated smoke reported `known=UnityNHxRoughness`, `missing=Missing`,
`malformed=InvalidIdentifier`, and `sameReference=true`. It also produced ModLog warnings.

This document records only the observations above. It makes no claims about other tickets or
about game runs that have not been observed.
