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
- The frosted window backdrop is `src/<App>.App/Appearance/WindowBackdrop.cs` (namespace
  `Clear.Appearance`), also identical in both repositories; see "Window backdrop".
- To change the standard, edit both copies of the shared files and this document the same way, then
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
- No visible right angle: every shape that stands on its own is rounded. `ControlCornerRadius` 6
  for buttons, fields, rows, menu items, header cells and tooltips; `OverlayCornerRadius` 10 for
  menus, dialogs, cards and drop zones; 4 for keycaps; half the thickness (a pill) for slider tracks,
  progress fills and scroll bar thumbs and tracks; 8 for the window outline on Windows. ClearPlayer's
  play, previous and next buttons are round, and a focus ring is the shape's radius + 2.
- Straight on purpose: seams between flush full-width or full-height bands (title bar, toolbar,
  control bar, banners, list area, sidebar) and their T-junctions; the media picture, which is never
  cropped; rows cut by a scroll edge; system-owned UI such as file pickers and native caption
  buttons; and windows that are maximized or full screen, whose edges are the screen's.
- Window outline (`Appearance/WindowCorners.cs`; each window calls `WindowCorners.Attach` in its
  constructor). macOS rounds titled windows itself. On Windows 11 with a hardware graphics adapter
  the app requests rounded corners and Windows draws them with its shadow and native title bar.
  Elsewhere on Windows (Windows 10, software rendering) the app draws the frame: radius 8 with an
  `ElevatedBorderBrush` hairline, and a 32 px title bar with the window icon, the title in
  `CaptionFontSize` and 46 px minimize, maximize and close buttons with 1.5 px glyphs. Hover and
  press fill a radius-6 shape inset 4 px, red for Close, while the whole button takes the pointer;
  an inactive window dims its title and glyphs; F1 and dialogs show only Close. The window keeps
  its native styles, and the title bar and buttons answer Windows' hit test as the caption and as
  minimize, maximize and close; in a restored window Close is handled by the app below the top
  resize rows, so its hover, press and click have no seam. Like a native window, it resizes from its
  visible edge, the hairline, and from transparent strips just outside the left, right and bottom
  edges, so content up to the frame keeps the pointer; the top edge resizes from the frame's top
  rows. Dragging, double-click, snapping, Win+Arrow,
  Alt+Space, resizing from every edge and the taskbar behave as usual, and Windows 11 shows snap
  layouts. Maximized and full-screen windows are flush with the screen, and full screen has no
  title bar. A window region is not used: it turns off the frame Windows draws, and Avalonia's
  composited windows cannot paint a caption in its place.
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

## Window backdrop

An optional frosted glass shows the blurred windows and desktop behind a main window. It uses the
system compositor through Avalonia's window transparency: acrylic on Windows 11 (build 22000 and
later) and the behind-window effect view on macOS. There is no blur inside the app, no screen
capture and no animation; dialogs stay opaque.

- Chrome takes the frost, content does not: ClearPlayer's control bar (`GlassBaseBrush`) and playlist
  (`GlassListBrush`); ClearArchive's toolbar and footer (`GlassBaseBrush`). The video canvas, the
  file list, banners, cards, fields, menus and tooltips keep their opaque surfaces, and every state
  keeps its usual token on top of the tint.
- `WindowBackdrop.Attach(window, opaqueBackgroundKey, settings, policy)` in the window constructor
  requests the blur and adds the `glass` class to the window only when the platform reports a blur
  level. Styles under `:is(Window).glass` switch the chrome to the tints; a background they replace
  must be set by a style, not locally.
- Without frost the window is exactly the opaque design. That covers the switch turned off, full
  screen, high contrast, Windows transparency effects turned off or macOS Reduce transparency turned
  on, energy saver or Low Power Mode, a remote session, Windows 10, and any platform that does not
  report a blur. On Windows it also covers a window shown by a software adapter. The adapter that
  drives the window's monitor decides, so a hardware GPU without outputs does not count, and the
  Microsoft Basic Render Driver (`0x1414:0x8C`) counts as software whatever its flags; there
  Avalonia still reports acrylic, but nothing behind the window shows. When the adapters cannot be
  read, or none drives the monitor, the capability is unknown and the frost stays off as well. The
  adapters and their monitors are read once per process: moving the window to a monitor of another
  adapter applies at the next activation, and a newly connected monitor or adapter after a restart.
  A hardware adapter only allows the request; it does not guarantee that the frost is visible or how
  much it costs. Turning it off
  removes the native effect (`Transparent` on Windows, `None` on macOS), and the fallback background
  is the theme surface, never white.
- The switch is one `ToggleButton.icon` named `FrostedGlassButton` with `IconFrostedGlass`;
  `BindSwitch` gives it its name and state. It is hidden where the frost can never work (Windows 10,
  a platform without blur) and disabled, with the reason as its tooltip, while a system setting turns
  it off. The choice is on by default and saved per app in `%LOCALAPPDATA%\<App>\settings.json`
  only when it changes. System settings are read at start, on activation, on theme or contrast
  changes and, on Windows, on settings, power-saving and session messages; macOS picks up changes at
  the next activation. The native effect is requested only while the window is shown and not full
  screen; showing it again requests the effect with the saved choice, a minimized window keeps its
  request, and a closed window reads no more settings. The switch updates only when its state changes.

| Key | Light | Dark |
| --- | --- | --- |
| `GlassBaseBrush` | `#EBF5F5F7` (92 %) | `#D9141416` (85 %) |
| `GlassListBrush` | `#EBFFFFFF` (92 %) | `#E619191C` (90 %) |

The tints are the lightest that keep, in the worst case (a white backdrop behind a dark window, a
black one behind a light window, alpha compositing in sRGB), secondary text at 4.5:1 and the accent
glyph of a toggled button at 3:1 also under its hover and pressed fills: secondary text on dark base
4.63, dark list 5.16, light base 4.81, light list 5.23; toggled glyph under the pressed fill 3.89 dark
and 3.05 light; primary text at rest 10.6 or more. `AccentTextBrush` text on a light tint over black stays
below 4.5:1, so light frosted chrome carries accent only as glyphs.

## Small windows

Small windows reduce spacing and hide secondary controls before anything else; every function stays
reachable through a visible control or a shortcut. ClearPlayer hides the frosted glass switch below
640 px, in the mini player and in full screen (key G); below 600 px it uses 12 px edges and 28 px
option buttons and hides the volume slider; the mini player also hides speed, audio and subtitles,
and playlist (their keys still work). ClearArchive below 640 px hides the packed and
modified columns, shortens the path and gives the overwrite option and the actions their own row.
