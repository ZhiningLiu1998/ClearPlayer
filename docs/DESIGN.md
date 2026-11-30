# Clear design standard

ClearPlayer and ClearArchive share one visual standard. Its values live in
`src/<App>.App/Styles/ClearFoundation.axaml`, which is identical in both repositories; this file
explains them. Each app keeps its own layout and the components only it has.

## Using it

- Add `<StyleInclude Source="/Styles/ClearFoundation.axaml" />` as the first entry of
  `Application.Styles`. It loads `FluentTheme` with the Clear palette, so the app does not load
  Fluent itself.
- Read theme brushes (the Light and Dark keys below) with `DynamicResource`, so they follow the
  theme and live changes. A `StaticResource` to one of them from window or control markup does not
  resolve at load; inside a `Light` or `Dark` dictionary, a `StaticResource` alias to a theme key
  resolves for that theme, as the shared menu aliases and ClearPlayer's slider aliases do. Sizes,
  radii, geometry, the fixed accent brushes, `FocusRing` and app-only fixed brushes can use
  `StaticResource`.
- Values only one app needs stay in that app, named for their role (for example ClearPlayer's
  `SurfaceContentBrush`, ClearArchive's `FieldBrush`, `FolderBrush`, `DropZoneBrush`, `ScrimBrush`).
- To change the standard, edit both copies of the resource file and this document the same way, then
  render both apps.

## Roles

| | ClearPlayer | ClearArchive |
| --- | --- | --- |
| Theme | Dark only, around a black video canvas | Follows the Windows light or dark setting, including live changes; the title bar follows |
| Layout | Video above a control bar that never covers it; play is centered on the window | Toolbar, file list, status banner, extraction footer |
| Small windows | Narrow below 600 px; mini player that stays on top | Compact below 640 px; minimum 480 × 380 |

## Color

| Key | Light | Dark | Use |
| --- | --- | --- | --- |
| `SurfaceBaseBrush` | `#F5F5F7` | `#141416` | Window chrome, toolbars, control bar, dialogs |
| `SurfaceListBrush` | `#FFFFFF` | `#19191C` | Lists and side panels |
| `SurfaceElevatedBrush` | `#FFFFFF` | `#2A2A2E` | Menus, tooltips, cards |
| `BannerInfoBrush` | `#EEF2F9` | `#2A2A2E` | Info and success banners |
| `BannerDangerBrush` | `#FCEBEA` | `#33191C` | Error banners |
| `SeparatorBrush` | `#1A000000` | `#17FFFFFF` | 1 px hairlines |
| `ElevatedBorderBrush` | `#24000000` | `#1FFFFFFF` | Outline of menus, tooltips, cards, keycaps |
| `TextPrimaryBrush` | `#1D1D20` | `#F2F2F5` | Text and glyphs |
| `TextSecondaryBrush` | `#606068` | `#A1A1A8` | Captions, times, counts, info glyphs |
| `TextTertiaryBrush` | `#A1A1A8` | `#6E6E76` | Disabled text and glyphs only |
| `IconSecondaryBrush` | `#48484E` | `#D1D1D6` | Icon buttons at rest |
| `FillHoverBrush` | `#0A000000` | `#12FFFFFF` | Hover |
| `FillPressedBrush` | `#14000000` | `#1FFFFFFF` | Pressed |
| `FillSelectedBrush` | `#0F000000` | `#1AFFFFFF` | Toggled icon buttons, keycaps |
| `SelectionBrush` | `#242F6FE0` | `#384C8DFF` | Selected rows, drop target |
| `SelectionHoverBrush` | `#302F6FE0` | `#484C8DFF` | Selected row under the pointer |
| `AccentTextBrush` | `#2F6FE0` | `#8AB4FF` | Text actions, checkmarks, toggled glyphs, current item |
| `DangerBrush` | `#D93025` | `#FF6B6B` | Error glyphs and messages |
| `SuccessBrush` | `#1E8E3E` | `#57C470` | Success glyph |
| `TrackBrush`, `TrackFillBrush` | `#1F000000`, `#1D1D20` | `#2EFFFFFF`, `#F2F2F5` | Slider and progress tracks |
| `PushBrush`, `PushHoverBrush`, `PushPressedBrush` | `#FFFFFF`, `#F7F7F9`, `#ECECEF` | `#14FFFFFF`, `#1FFFFFFF`, `#29FFFFFF` | Push buttons |
| `PushBorderBrush` | `#24000000` | none | Push button outline |
| `DisabledBorderBrush` | `#1F000000` | `#1AFFFFFF` | Outline of disabled buttons and fields |

The same in both themes: `AccentBrush` `#4C8DFF` (focus ring, drop outline), `AccentFillBrush`
`#2F6FE0` with `AccentFillHoverBrush` `#2A64CC` and `AccentFillPressedBrush` `#2559B6`, and
`OnAccentBrush` white. Filled buttons darken on hover and press, so white text keeps at least
4.7:1. Color marks state, errors and the one primary action of a view; everything else is neutral.

## Type

- Font: `Segoe UI, Microsoft YaHei UI, Yu Gothic UI, Malgun Gothic, Microsoft JhengHei UI`
  (`ContentControlThemeFontFamily`, also set on every window). Characters a font lacks fall back to
  the next one, so file names in other scripts do not show missing glyphs; Microsoft YaHei UI comes
  first and also draws Japanese kana and kanji. Chinese names were checked on Windows.
- Sizes: `CaptionFontSize` 12 for captions, times, column headers, keycaps and menu section titles;
  `BodyFontSize` 13 for text, controls and menus; `TitleFontSize` 15 SemiBold for titles.
- Weights: Regular and SemiBold only. Sentence case; an ellipsis marks a command that asks for more
  input.

## Spacing, shape and size

- Spacing on a 4 px grid (4, 8, 12, 16, 24, 32); window edges 16 px, 12 px in small windows. A few
  insets are set so text lines up with a glyph edge, such as 10 px between a 20 px icon and its text.
- Radius: `ControlCornerRadius` 6 for buttons, fields, rows, menu items and tooltips;
  `OverlayCornerRadius` 10 for menus, dialogs and cards; 4 for keycaps. ClearPlayer's play, previous
  and next buttons are round.
- Icon buttons 32 px, small icon buttons 28 px, both with 20 px icons. Push and primary buttons 32 px
  high, at least 80 px wide, 16 px side padding. Text actions 28 px high. List rows 32 px, menu
  items 28 px.

## Icons

Each app's `Controls/Icon.cs` (the same code) strokes `Data` at 1.5 px with round caps and joins
and fills `FillData` without an outline, scaled from `DesignSize` (default 20). Glyphs are drawn
on a 20-unit grid, so one unit is one pixel at 100 %: straight strokes sit on n.25 or n.75, and
filled shapes keep their straight edges on whole units where the shape allows. Smaller marks use their own grid at their own size (16, 14, 12).
`IconInfo`, `IconError` and `IconClose` are shared; a meaning that already has a glyph reuses it.

## States

| State | Look |
| --- | --- |
| Hover, pressed | `FillHoverBrush`, `FillPressedBrush` |
| Selected row | `SelectionBrush`; `SelectionHoverBrush` under the pointer; hover alone stays neutral |
| Toggled icon button | `FillSelectedBrush`, glyph in `AccentTextBrush` |
| Disabled | `TextTertiaryBrush`, no fill; push and primary buttons and fields keep a `DisabledBorderBrush` hairline |
| Primary button | `AccentFillBrush` with `OnAccentBrush` SemiBold text |

Shared classes: `Button.icon` and `ToggleButton.icon` (with `Button.icon.small`), `Button.push`,
`Button.primary` and `Button.link`.

## Keyboard focus

`FocusRing` is a 2 px `AccentBrush` ring just outside the control with radius + 2 (8 for the
6 px controls), not clipped by the parent. It is set for `Button`, `ToggleButton`, `ListBoxItem`,
`CheckBox`, `TextBox` and `Slider`, and Avalonia shows it only after keyboard navigation. A row whose
highlight is inset makes the highlight its own bounds, so the ring follows it. ClearPlayer's round
transport buttons use the same ring with radius 20 and 24.

## Feedback

A banner is one row: a 20 px status glyph, the message (13 px, wraps), an optional text action
(`Button.link`) and a dismiss button (`Button.icon.small` with `IconClose`).

| Kind | Glyph | Background | Used for |
| --- | --- | --- | --- |
| Info | `IconInfo`, `TextSecondaryBrush` | `BannerInfoBrush` | Confirmations and outcomes that are neither success nor failure, such as an extraction that wrote no files |
| Success | ClearArchive's check in a circle, `SuccessBrush` | `BannerInfoBrush` | Work that completed and wrote files |
| Error | `IconError`, `DangerBrush` | `BannerDangerBrush` | Failures; the banner stays until it is dismissed or replaced |

ClearPlayer shows banners above the video and closes info banners after a few seconds; ClearArchive
shows them below the list. A one-click destructive action offers Undo in its banner.

## Menus and tooltips

`SurfaceElevatedBrush` with an `ElevatedBorderBrush` outline: menus have radius 10 and a 4 px inset,
28 px items with radius 6 and hairline separators; tooltips have radius 6. ClearPlayer marks the
current choice with an `AccentTextBrush` checkmark and shows dimmed section titles.

## Small windows

Small windows reduce spacing and hide secondary controls before anything else; every function stays
reachable through a visible control or a shortcut. ClearPlayer below 600 px uses 12 px edges and
28 px option buttons and hides the volume slider; the mini player also hides speed, audio and
subtitles, and playlist (their keys still work). ClearArchive below 640 px hides the packed and
modified columns, shortens the path and gives the overwrite option and the actions their own row.
