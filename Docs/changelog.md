# Changelog

What's new in the game, shown in the game, written for players. Decision records:
[2026-12-04-chronicle](adr/2026-12-04-chronicle.md) (the page, then called "Chronicle"),
[2026-12-24-changelog-name](adr/2026-12-24-changelog-name.md) (the name).

## Where players see it

- VR help panel (in game and in the main menu): tab "Changelog" (`Docs/vr-help-panels.md`).
- Game profile menu (VR + Flat, only shown when 2+ games/mods are installed): button "What's new". No game is chosen
  there yet, so the texts are English and there are no pictures.
- A red seal (`ChangelogSeal`) on the Gothic-Unity logo (main menu and in-game menu), on the Changelog tab and on the
  "What's new" button while the newest release wasn't opened. No pop-up.

## How it works

1. `ChangelogService` (ProjectScope, `Init()` in `BootstrapService.InitPhase1`) reads
   `StreamingAssets/Changelog/changelog.json` once (`ChangelogFileDomain` -> `ChangelogParser`; on Android through
   `StreamingAssetReader`) and the player's seen state (`ChangelogSeenDomain`).
2. `GetReleases()` gives the releases, newest first, in `GameStateService.Language` (English where a language is
   missing or no game is chosen yet), with the icons resolved for the running game. Built anew on every call - only
   when the page opens or flips.
3. The page (`ChangelogPage`) opens on the newest release and calls `MarkNewestSeen()`.
4. **Seen rule** (one place: `ChangelogSeenDomain.IsUnseen` / `MarkSeen`, called only by the service): the player file
   stores the id of the newest release the player opened. `HasUnseen` = the newest id in the file isn't the stored
   one. Paging back to an older release changes nothing. A change raises `GlobalEventDispatcher.ChangelogSeenChanged`;
   the seals read `HasUnseen` then.
5. **Player file** `<persistentDataPath>/Changelog.json` (`{ "LastSeenReleaseId": "0.4.0" }`): the same for every
   game and mod, not in save games, written at once through `PlayerFileWriter` (temp file + rename). Missing: nothing
   seen. Unreadable: kept as `Changelog.json.unreadable`, nothing seen.

## File format

`Assets/StreamingAssets/Changelog/changelog.json`:

```json
{
  "version": 1,
  "categories": [
    {
      "id": "improved",
      "title": { "en": "Sharpened", "de": "Geschärft" },
      "subtitle": { "en": "Made better", "de": "Verbessert" },
      "icon": { "items": ["ItMiHammer", "ItMi_Hammer"], "texture": "SOME_TEXTURE.TGA" }
    }
  ],
  "releases": [
    {
      "id": "0.4.0",
      "date": "2026-12",
      "title": { "en": "The Smith's Hammer", "de": "Der Schmiedehammer" },
      "sections": [
        { "category": "improved", "entries": [ { "en": "Caves, mines and temples echo now.", "de": "..." } ] }
      ]
    }
  ]
}
```

- Every text is a language map with any of our locales (`cs`, `de`, `en`, `es`, `fr`, `it`, `pl`, `ru`). English is
  the fallback, so `en` is required in practice; EN and DE are written with each release, the community adds the rest.
- `releases` newest first: the first one is "the newest" for the seen rule. `id` is the version, unique.
- `subtitle` and `icon` are optional. Icon: the first of `items` that exists in the running game's scripts (G1 and G2
  name items differently), else `texture`, else no picture. Nothing before a game is chosen. Same icon format as
  the achievements (`Models/Icons/GameIcon`, parsed by `Domain/Icons/GameIconParser`, resolved by
  `ZenKitVmExtension.FirstExistingInstance`): `item` (one name) works too.
- What doesn't parse (a category, a release, a section with an unknown category) is skipped with a warning
  (`LogCat.Changelog`); the rest shows.
- Categories: `new` Newly forged, `improved` Sharpened, `fixed` Meatbugs squashed (icon: the meatbug, G1
  `ItAt_Meatbug_01`, G2 `ItAt_Meatbugflesh`), optional `faster` Swifter and `known` Still lurking in the dark.

## Adding a release

1. Add a release object at the top of `releases` with the new version as `id`, a date and a title.
2. Write the entries for players, in Gothic's voice, "du" in German. An entry for one game only says so in its text:
   "(Gothic 2)". Keep them to one or two lines - they're read in a headset.
3. Run the EditMode tests (`ChangelogTest.ShippedFileParsesCompletelyWithEnglishAndGerman`).

Every player sees the seal again once the new release is in the file.

## The page

`Prefabs/UI/Changelog/ChangelogPage` (VR: referenced by `VRHelpCorePageTab`), adapters `Adapters/UI/Changelog/`:
`ChangelogPage` (header: headline, release title in gold, version + date dimmed, older/newer buttons; the list) and
`ChangelogSectionView` (category icon, bold title, smaller dimmed subtitle, entry lines). Each entry is a bullet with
a hanging indent (`_bullet`, `_bulletIndentEm`: TMP `<indent>`, wrapped lines align with the text). One release at a
time.

**Paging** by measured heights, not line counts: when a release is shown, `ChangelogPage` walks its sections and
fills each page up to the list's height - the header's height (`Header` LayoutElement), each entry's TMP preferred
height at the list's width (`ChangelogSectionView.MeasureEntry`, the entry template, no layout pass) and the layout
groups' spacing. A section that doesn't fit continues on the next page under its header again; a page holds at least
one entry. The page starts are kept and measured again one frame later (Gothic's font sprites measure right only
then). Bigger fonts or spacing in the prefab need no code change. Gothic's up/down arrows (`UiPageArrow`) sit right of
the list. Before a game is chosen Gothic's arrows aren't loaded: the page uses `_fallbackArrowUp/Down` if set, else
`UiPageArrow` draws a gold triangle. No Update; measured on open and on a release change, filled on a flip. Item
icons are requested for the shown sections only (`ItemIconService`) and swapped in on `ItemIconReady`.

Game profile menu (`GameProfileMenu.prefab`): a `WhatsNewButton` below the columns (seal at its right edge) and
a nested, inactive `ChangelogPage` instance right of the columns (`Columns/ChangelogAnchor`, ignored by the layout,
turned 30° around Y towards the player like a triptych wing). While it's open the menu moves
`GameProfileMenu._changelogShift` (0.3 m) to the left, so columns and Changelog are centered in front of the player.
There the instance overrides every text's font with `LiberationSans SDF` (the page's own font is filled with
Gothic's glyphs, not loaded yet) and adds a dark background; the menu canvas' `GraphicRaycaster` takes its clicks.
`_fallbackArrowUp/Down` are empty (no free arrow picture in the repo): the arrows there are `UiPageArrow`'s drawn
triangles.

Texts the page sets itself (string table `Gothic-UI`): `changelog.tab` (headline), `changelog.older`,
`changelog.newer`. The profile menu button uses `changelog.whatsnew`.

## Shared pieces (also used by achievements)

| Piece | Place | Does |
|---|---|---|
| `LocalizedText` | `Models/Localization/` | a text in several languages, English fallback |
| `LocalizedTextParser` | `Domain/Localization/` | a JSON language map to a `LocalizedText` |
| `StreamingAssetReader` | `Domain/Files/` | reads a StreamingAssets text file, also inside the Android APK |
| `PlayerFileWriter` | `Domain/Files/` | writes a player file atomically (temp + rename, Android fallback), keeps unreadable files aside |
| `GameIconView` | `Adapters/UI/Icons/` | draws an item picture, else a texture, else hides - only what it's given |
| `UiPageArrow` | `Adapters/UI/` | Gothic's page arrow as a UI picture + button |
