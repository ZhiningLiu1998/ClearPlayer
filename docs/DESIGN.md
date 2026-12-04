# No design standard

NoPlayer and NoZip share one visual standard. Its values live in
`src/<App>.App/Styles/NoFoundation.axaml`, which is identical in both repositories; this file
explains them. Each app keeps its own layout and the components only it has.

The standard uses the NoTools design language (`design/apple/spec.md`, Windows values): one accent,
each app's own from the hue of its logo, muted status colours, glass in the chrome only, and every
general preference in one Settings flyout. The values are copied, not shared at run time; the apps depend on
nothing outside their own package.

## Using it

- Add `<StyleInclude Source="/Styles/NoFoundation.axaml" />` as the first entry of
  `Application.Styles`. It loads `FluentTheme` with the NoTools palette, so the app does not load
  Fluent itself.
- Read theme brushes (the Light and Dark keys below) with `DynamicResource`, so they follow the
  theme and live changes. A `StaticResource` to one of them from window or control markup does not
  resolve at load; inside a `Light` or `Dark` dictionary, a `StaticResource` alias to a theme key
  resolves for that theme, as the shared menu aliases and NoPlayer's slider aliases do. Sizes,
  radii, geometry, the fixed accent brushes, `FocusRing` and app-only fixed brushes can use
  `StaticResource`.
- The accent is the one theme value the apps do not share: each keeps its colours in
  `src/<App>.App/Styles/NoBrand.axaml`, which `NoFoundation.axaml` includes and reads (see "Color").
- Values only one app needs stay in that app, named for their role (for example NoPlayer's
  `SurfaceContentBrush`, NoZip's `FieldBrush`, `DropZoneBrush`, `ScrimBrush`).
- The glass window backdrop is `src/<App>.App/Appearance/WindowBackdrop.cs` (namespace
  `No.Appearance`), with `Appearance/GlassField.cs` for the liquid style, also identical in both
  repositories; see "Window backdrop". So is `Appearance/AppSettings.cs`, the settings file the glass
  and icon choices share, the icon styles and the loader of each app's icons; see "App icons".
- To change the standard, edit both copies of the shared files and this document the same way, then
  render both apps.

## Roles

| | NoPlayer | NoZip |
| --- | --- | --- |
| Theme | Dark only, around a black video canvas | Follows the Windows light or dark setting, including live changes; the title bar follows |
| Layout | Brand row, then video above a control bar that never covers it; play is centered on the window | Brand row, toolbar, file list, status banner, extraction footer. New archive shows the items to add in the list area and Save as in the footer; Close (Esc) returns to the open archive. |
| Small windows | Narrow below 600 px; mini player that stays on top | Compact below 640 px; minimum 480 × 380 |

## Color

| Key | Light | Dark | Use |
| --- | --- | --- | --- |
| `SurfaceBaseBrush` | `#E8E8EA` | `#171717` | Chrome: toolbar, footer, control bar, playlist; dialogs |
| `SurfaceListBrush` | `#F2F2F2` | `#1E1E1E` | Content: the file list |
| `SurfaceElevatedBrush` | `#FFFFFF` | `#262628` | Menus, flyouts, tooltips, cards, banners |
| `SeparatorBrush` | `#14000000` | `#18FFFFFF` | 1 px hairlines; outline of menus, flyouts, cards, keycaps, the drawn window frame, push buttons and fields |
| `StrongLineBrush` | `#AAAAAA` | `#646464` | Outline of a push button or field under the pointer |
| `TextPrimaryBrush` | `#1C1C1E` | `#F2F2F7` | Text and glyphs |
| `TextSecondaryBrush` | `#6C6C70` | `#A1A1A6` | Captions, counts and glyphs on content, cards and flyouts |
| `ChromeSecondaryBrush` | `#4A4A4E` | `#AEAEB3` | Secondary text and glyphs on chrome, glass or not; icon buttons at rest; field placeholders |
| `TextTertiaryBrush` | `#9B9BA0` | `#76767B` | Inactive window titles only |
| `FillHoverBrush` | `#0F1C1C1E` | `#0FF2F2F7` | Hover, 6 % of the text colour |
| `FillPressedBrush` | `#E2E2E2` | `#3C3C3C` | Pressed |
| `FillSelectedBrush` | `#141C1C1E` | `#1AF2F2F7` | Toggled icon buttons, keycaps |
| `SelectionBrush` | NoPlayer `#C4BED4`, NoZip `#CFBEA5` | NoPlayer `#504C60`, NoZip `#5B4C3B` | Selected rows, drop target (the accent mixed into the base, 32 % and 34 %) |
| `AccentBrush` | NoPlayer `#615193`, NoZip `#845002` | NoPlayer `#B0A4DF`, NoZip `#D2A473` | The one accent: primary button, switches that are on, slider and progress fills, focus ring, text actions, checkmarks, toggled glyphs, folders, the current item |
| `OnAccentBrush` | `#FFFFFF` | `#141414` | Text and thumbs on the accent |
| `DangerBrush` | `#A14A46` | `#D98A86` | Error glyphs and messages |
| `SuccessBrush` | `#3F7A5A` | `#7FB08F` | Success glyph |
| `TrackBrush`, `ThumbBrush` | `#C6C6C6`, `#FFFFFF` | `#4E4E4E`, `#E6E6E6` | Slider, progress and switch tracks; slider and switch thumbs |

Color marks state, errors and the one primary action of a view; everything else is neutral. Status
colours are glyphs and short text on opaque surfaces, never backgrounds. The accent takes the hue of the
app's logo, NoPlayer's violet and NoZip's amber, at the OKLCH lightness of the graphite accent it
replaced (`#4A6076` / `#9AB0C4`, L 0.48 and 0.75; chroma 0.105 and 0.085), so the apps differ only in
hue and every contrast stays as it was. Contrast, as in NoTools: text on the selection 9.45 light and
7.40 dark in NoPlayer, 9.37 and 7.40 in NoZip; the accent with its foreground 6.76 and 8.09 in NoPlayer,
6.71 and 8.16 in NoZip; secondary text on content 4.67 and 6.48. The primary button is 88 % opaque under
the pointer.

## Type

- Font: `Segoe UI Variable Text, Segoe UI, Microsoft YaHei UI, Yu Gothic UI, Malgun Gothic,
  Microsoft JhengHei UI, Noto Sans SC` (`ContentControlThemeFontFamily`, also set on every window).
  Windows 10 has no Segoe UI Variable and uses Segoe UI. Characters a font lacks fall back to the next
  one, so file names in other scripts do not show missing glyphs; Microsoft YaHei UI comes first among
  the CJK fonts and also draws Japanese kana and kanji. Chinese names were checked on Windows.
- Sizes: `CaptionFontSize` 12 for captions, times, column headers, keycaps and menu section titles;
  `BodyFontSize` 14 for text, controls, menus and titles; `BrandFontSize` 15 for the app name in the
  brand row only. Titles are SemiBold at the body size; the size and position carry the hierarchy,
  not extra weight.
- Weights: Regular and SemiBold only. Sentence case; an ellipsis marks a command that asks for more
  input. Metadata stands in columns (NoZip's footer parts are an em space apart), never joined
  by `·` or `•`.

## Spacing, shape and size

- Spacing on a 4 px grid (4, 8, 12, 16, 24, 32); window edges 16 px, 12 px in small windows. A few
  insets are set so text lines up with a glyph edge, such as 10 px between a 20 px icon and its text.
- No visible right angle: every shape that stands on its own is rounded. `ControlCornerRadius` 7
  for buttons, fields, header cells and tooltips; `OverlayCornerRadius` 10 for menus,
  flyouts, dialogs, cards and drop zones, with a 4 px inset and `ItemCornerRadius` 6 for the items
  inside, so the corners stay concentric; `ItemCornerRadius` 6 also for list rows: NoPlayer's
  playlist and NoZip's file list; `SwatchCornerRadius` 12 for the 40 px icon swatches and the floating panes of the liquid
  glass; `CompactCornerRadius` 5 for the small buttons inside fields and the choices of a segmented control, whose track has 7;
  4 for keycaps and check boxes; half the thickness (a pill) for switch, slider and progress tracks and
  scroll bar thumbs and tracks; 8 for the window outline on Windows. NoPlayer's play, previous and
  next buttons are round.
- No lines between areas: chrome, content and banners meet flush and are told apart by their fill.
  Hairlines stay inside an area, such as under NoZip's column header and between menu groups.
- Straight on purpose: seams between flush full-width or full-height bands (title bar, brand row,
  toolbar, control bar, banners, list area, playlist) and their T-junctions; the media picture,
  which is never cropped; rows cut by a scroll edge; system-owned UI such as file pickers and native
  caption buttons; and windows that are maximized or full screen, whose edges are the screen's.
- Window outline (`Appearance/WindowCorners.cs`; each window calls `WindowCorners.Attach` in its
  constructor). macOS rounds titled windows itself. On Windows 11 with a hardware graphics adapter
  the app requests rounded corners and Windows draws them with its shadow and native title bar.
  Elsewhere on Windows (Windows 10, software rendering) the app draws the frame: radius 8 with a
  `SeparatorBrush` hairline, and a 32 px title bar with the window icon, the title in
  `CaptionFontSize` (a main window leaves both to its brand row; NoPlayer shows the open file's
  name there) and 46 px minimize, maximize and close buttons with 1.5 px glyphs. Hover and press
  fill a rounded shape inset 4 px, red for Close, while the whole button takes the pointer; an
  inactive window dims its title and glyphs; F1 and dialogs show only Close. The window keeps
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
  items 28 px, settings rows at least 36 px with a 38 × 22 switch, a 26 px segmented control or a 112 px slider
  and its 30 px reading; the icon row under Advanced is 48.
- Brand row, as in NoTools: the main window's first line, under the title bar and never on the
  line of the window buttons or traffic lights. It holds the app's own icon (`Image.brand`, 22 px,
  the frame of the window's `.ico` drawn for that size at the window's scaling) and its name (`TextBlock.brand`, `BrandFontSize` SemiBold) 8 px
  apart, on `BrandRowHeight` 38 px of chrome, and nothing else; it moves the window, and a double
  click maximizes or restores it. The window carries the `brandRow` class: a title bar the app
  draws keeps its drag area and window buttons, and in NoPlayer the open file's name alone, so
  the app name is not shown twice; a native title bar (Windows 11, macOS) keeps the system's
  window title, a platform difference. `Window.Title` and `Icon` still name the window to the
  system. NoPlayer's icon shares the outer glyph edge of its banners and control bar (22 px, 16
  in narrow windows); NoZip's lines up with its toolbar (16 px, 12 in compact windows).

## App icons

Each app has three icons, chosen in Settings: Simple (the default), Dot and Pixel. They change only the
icon; the interface keeps the simple design. Each is one ICO in `Assets/AppIcons/<app>-<style>.ico`
(`simple`, `dot`, `pixel`) with frames 16, 20, 22, 24, 28, 32, 33, 40, 44, 48, 64 and 256, generated
by `Assets/AppIcons/render.js` from the brand SVGs beside it and never drawn at run time. Up to 48 px
each frame is fitted to its pixel grid, and Simple is drawn from `<app>-simple-small.svg`, the same
tile and glyph without blur, shadow and highlight; dots closer than 2 px join into lines. The window
takes the ICO, so Windows picks the frame for the title bar, Alt+Tab and the taskbar. The brand row
(22: 22, 28, 33 and 44 px at 100 to 200 %), the swatches (32: 32, 40, 48, 64), the update window's 40 px
icon and an app-drawn title bar's 16 px icon show the frame drawn for their size at the window's
scaling (`AppIconAssets.GetBitmap`), again when the window moves to a screen with another scaling,
instead of scaling the 256 frame down. A choice
applies at once to the window, the taskbar and the brand row, and dialogs opened afterwards. The
executable keeps the Simple icon, so Explorer and pinned shortcuts show Simple whatever is chosen.

## Icons

Each app's `Controls/Icon.cs` (the same code) strokes `Data` at 1.5 px with round caps and joins
and fills `FillData` without an outline, scaled from `DesignSize` (default 20). Glyphs are drawn
on a 20-unit grid, so one unit is one pixel at 100 %: straight strokes sit on n.25 or n.75, and
filled shapes keep their straight edges on whole units where the shape allows. Smaller marks use their own grid at their own size (16, 14, 12).
`IconInfo`, `IconError`, `IconClose` and `IconSettings` (the NoTools gear) are shared; a meaning that
already has a glyph reuses it.

## States

| State | Look |
| --- | --- |
| Hover, pressed | `FillHoverBrush`, `FillPressedBrush`; push buttons and fields also take `StrongLineBrush` |
| Selected row | `SelectionBrush`, also under the pointer; hover never covers the selection |
| Toggled icon button | `FillSelectedBrush`, glyph in `AccentBrush` |
| Switch | Track `TrackBrush` with a `ThumbBrush` thumb; on: `AccentBrush` track, `OnAccentBrush` thumb |
| Segmented control | Track `FillSelectedBrush`; the chosen choice on `SegmentSelectedBrush` with a `SeparatorBrush` hairline |
| Slider | 4 px `TrackBrush` pill with the value in `AccentBrush`; 12 px thumb, `AccentBrush` in light, `ThumbBrush` in dark |
| Disabled | The resting look at 40 % opacity; a label beside a disabled field dims with it |
| Primary button | `AccentBrush` with `OnAccentBrush` text |

Shared classes: `Button.icon` and `ToggleButton.icon` (with `Button.icon.small`), `Button.push`,
`Button.primary`, `Button.link`, `Button.row`, the `NoSwitchRow`, `NoDisclosureRow`, `NoIconChoice` and
`NoSegment` themes (rows carry the `row` class), `Border.segments`, `Grid.settingRow`, `Slider.setting`,
`TextBlock.reading`, `Ellipse.badge`, and the `settings` flyout presenter class.

## Keyboard focus

`FocusRing` is a 2 px `AccentBrush` ring 1 px outside the control with radius + 3 (10 for the
7 px controls; `ItemFocusRing`, 9, for the rows of a flyout, which carry the `row` class), not
clipped by the parent. It is set for `Button`, `ToggleButton`, `ListBoxItem`, `CheckBox`, `TextBox`
and `Slider`, and Avalonia shows it only after keyboard navigation, never after a click. A row whose
highlight is inset makes the highlight its own bounds, so the ring follows it. NoPlayer's round
transport buttons use the same ring with radius 21 and 25. A focused field shows its accent outline
however it was focused, since that is where typing goes.

## Feedback

A banner is one row on `SurfaceElevatedBrush`, flush with its neighbours: a 20 px status glyph, the
message (14 px, wraps), an optional text action (`Button.link`) and a dismiss button
(`Button.icon.small` with `IconClose`). The glyph carries the kind; the background is the same for all.

| Kind | Glyph | Used for |
| --- | --- | --- |
| Info | `IconInfo`, `TextSecondaryBrush` | Confirmations and outcomes that are neither success nor failure, such as an extraction that wrote no files |
| Success | NoZip's check in a circle, `SuccessBrush` | Work that completed and wrote files, or a test that found no errors |
| Error | `IconError`, `DangerBrush` | Failures; the banner stays until it is dismissed or replaced |

An empty view says so in one line of `TextSecondaryBrush` text, without a large glyph or a second
line: NoZip shows “Drop an archive to open it”, “No results” or “This folder is empty”.

NoPlayer shows banners above the video and closes info banners after a few seconds; NoZip
shows them below the list. A one-click destructive action offers Undo in its banner.

## Menus and tooltips

Opaque `SurfaceElevatedBrush` with a `SeparatorBrush` outline, never glass: menus and flyouts have
radius 10 and a 4 px inset, 28 px items with radius 6 and hairline separators; tooltips have radius 7.
Avalonia draws a pop-up in a window of its own that ends at the menu's edge, so pop-ups carry no
shadow (the NoTools WPF menus have a light one); the in-window password card has the NoTools shadow. Disabled
menu items are shown at 40 %. NoPlayer marks the current choice with an `AccentBrush` checkmark and
shows dimmed section titles.

## Settings

Every general preference sits in one Settings flyout behind `Button.icon` `SettingsButton` with
`IconSettings`. The flyout uses the `settings` presenter class and holds rows 260 px wide; groups are
12 px apart, without titles. Opening it moves focus to the first row that can take it; Esc, a click
outside or the button again closes it. A row that a system setting disables keeps its place at 40 %,
and one line of `CaptionFontSize` `TextSecondaryBrush` text under it says why.

| | NoPlayer | NoZip |
| --- | --- | --- |
| Place | Start of the control row, so it fits every window width; the flyout opens upward | End of the toolbar; the flyout opens downward |
| Rows | Glass, Strength; then Keyboard shortcuts (F1), Updates, Advanced | Glass, Strength; then Updates, Advanced |
| Hidden | In the mini player and in full screen (G and F1 still work); Updates without an update service | Updates without an update service; Settings itself stays |

Glass is a `Grid.settingRow` with a `Border.segments` of two `NoSegment` radio buttons, Frosted and Liquid:
a click or Space chooses, the arrow keys move and choose, and Tab enters at the chosen one, which also
takes focus when Settings opens. Strength is a `Grid.settingRow` with a `Slider.setting` from 0 to 100
and its `TextBlock.reading`, the number or Off at 0; the whole row dims to 40 % while the glass is ruled
out, and the reason line under it says why. Both are described under "Window backdrop". Updates is a
`Button.row` with its state at the end in `CaptionFontSize` `TextSecondaryBrush` and an `Ellipse.badge`
while an update waits; the gear then carries the same dot at its top right. A click or Enter closes
Settings and opens the update window, which the update view owns.

Advanced is the last row: a `NoDisclosureRow` toggle with a chevron at its end, collapsed each time
Settings opens. Expanded, it shows one row, as tall as its swatches with 4 px above and below: the
label Icon and three `NoIconChoice` swatches, Simple, Dot and Pixel, 4 px apart. A swatch is 40 × 40
with radius 12 and the 32 px icon; the chosen one has a 2 px `AccentBrush` ring inside its edge, and
the pointer adds `FillHoverBrush`. Each swatch's name is its tooltip and accessible name; nothing is
written under them. Tab enters the swatches at the chosen one, arrow keys move and choose, wrapping
at the ends, and Space or Enter choose; a click chooses. Keyboard focus shows the 2 px ring 1 px
outside the swatch, radius 15. A choice applies at once and is saved; when the save fails, the
previous icon stays and one `CaptionFontSize` `DangerBrush` line under the row says so until a save
succeeds. Keys typed in Settings go to its rows, never to the player's shortcuts.

## Window backdrop

An optional glass shows the blurred windows and desktop behind a main window. It uses the system
compositor through Avalonia's window transparency: acrylic on Windows 11 (build 22000 and later) and
the behind-window effect view on macOS. There is no blur inside the app, no refraction, no screen
capture and no animation; dialogs stay opaque.

- Chrome takes the glass, content does not. Frosted, the default style: the brand row, NoPlayer's
  control bar and playlist and NoZip's toolbar and footer take `GlassBaseBrush`. Liquid: the control
  bar and the playlist, or the toolbar and the footer, float as panes 8 px from the window's edges with
  radius 12 and a 1 px `GlassRimBrush` edge, brighter at the top, while the glass shows; the brand row
  and the ground around the panes are solid (`GlassField`, with a `SeparatorBrush` hairline at each
  pane). NoPlayer's full screen keeps its flush strip. The video canvas, the file list, banners, cards,
  fields, menus, flyouts and tooltips keep their opaque surfaces in both styles, and every state keeps
  its usual token on top of the tint. Text on chrome is `TextPrimaryBrush` or `ChromeSecondaryBrush`,
  never `TextSecondaryBrush` or a status colour. The liquid style is a look made of the same system
  blur, panes and a static edge; it does not bend light the way macOS 26's Liquid Glass does.
- Strength runs from 0, no glass, to 100, the default. The chrome colour keeps 1 − strength × 0.30 of
  its opacity, as the NoTools sidebar: 82 % at 60, 70 % at 100. While the glass shows, the window
  holds its own `GlassBaseBrush`, `ChromeSecondaryBrush` and `GlassAccentBrush`, deepened toward
  `TextPrimaryBrush` just enough to keep 4.5:1 for chrome secondary text and 3:1 for the accent glyph of
  a toggled button over a black or a white desktop right under the tint; without it they are removed
  and the theme's brushes apply.
- `WindowBackdrop.Attach(window, opaqueBackgroundKey, settings, policy)` in the window constructor
  requests the blur and adds the `glass` class to the window only when the strength is above 0 and the
  platform reports a blur level; the `liquid` class follows the style alone. Styles under
  `:is(Window).glass` switch the chrome to the tints and `:is(Window).liquid` to the panes; a property
  they replace must be set by a style, not locally.
- Without glass the window is exactly the opaque design, in either style. That covers strength 0, full
  screen, high contrast, Windows transparency effects turned off or macOS Reduce transparency turned
  on, energy saver or Low Power Mode, a remote session, Windows 10, and any platform that does not
  report a blur. On Windows it also covers a window shown by a software adapter. The adapter that
  drives the window's monitor decides, so a hardware GPU without outputs does not count, and the
  Microsoft Basic Render Driver (`0x1414:0x8C`) counts as software whatever its flags; there
  Avalonia still reports acrylic, but nothing behind the window shows. When the adapters cannot be
  read, or none drives the monitor, the capability is unknown and the glass stays off as well. The
  adapters and their monitors are read once per process: moving the window to a monitor of another
  adapter applies at the next activation, and a newly connected monitor or adapter after a restart.
  A hardware adapter only allows the request; it does not guarantee that the glass is visible or how
  much it costs. Turning it off removes the native effect (`Transparent` on Windows, `None` on macOS),
  and the fallback background is the theme surface, never white.
- The controls are the Glass and Strength rows in Settings (`GlassFrostedChoice`, `GlassLiquidChoice`,
  `GlassStrengthSlider`, `GlassStrengthReading`), with `FrostedGlassReason` and `GlassSaveError` under
  them; `BindControls(frosted, liquid, strength, reading, reason, saveError)` gives them their names,
  state and text. The slider shows a strength at once while it moves and keeps it when a drag ends,
  0.6 s after the last key or click on the track, when Settings closes, or when the window closes.
  While a system setting or the platform rules the glass out, the strength is disabled and the reason
  line, and the slider's help text for assistive technology, say why; the style stays available,
  since the liquid shapes need no blur. Unlike the NoTools spec, which follows the system setting only,
  the apps keep both choices so a saved one is never lost. NoPlayer's G turns the glass off and back on
  at the last strength kept (`Preferred`). The older switch (`BindSwitch`) keeps its behaviour.
- Saving. Each app saves in `%LOCALAPPDATA%\<App>\settings.json`, only when a choice changes:
  `glassIntensity` (a whole number from 0 to 100) together with `frostedGlass` (whether it is above 0,
  which earlier versions read), and `glassStyle` (`frosted` or `liquid`). On load nothing is written:
  a saved `glassIntensity` wins; without it an earlier `frostedGlass` of false reads as 0, and anything
  else, including a new user, as 100; a missing or unknown `glassStyle` reads as frosted. Values that
  cannot be used are left as they are. When a save fails, the saved strength or style shows again and
  one `CaptionFontSize` `DangerBrush` line, "Couldn't save the glass setting", stays until a save
  succeeds. The icon choice is the `iconStyle` key of the same file (`simple`, `dot` or `pixel`;
  anything else reads as `simple` and is left as it is). Saving one key keeps the others. While that
  file does not exist, the app reads the file of its earlier names, `LarryPlayer` then `ClearPlayer`
  (NoZip: `LarryZip` then `ClearArchive`): the first that exists counts, even when it cannot be read,
  and none of them is ever changed or deleted. The first save starts from that file's keys, so a
  choice saved under an earlier name is kept.
- System settings are read at start, on activation, on theme or contrast changes and, on Windows, on
  settings, power-saving and session messages; macOS picks up changes at the next activation. The
  native effect is requested only while the window is shown and not full screen; showing it again
  requests the effect with the saved choice, a minimized window keeps its request, and a closed window
  reads no more settings. The controls update only when the state changes.

| Key | Light | Dark |
| --- | --- | --- |
| `GlassBaseBrush` | `#B3E8E8EA` (70 %, strength 100) | `#B3171717` (70 %) |
| `GlassAccentBrush` | `AccentBrush`, deepened on glass | `AccentBrush`, deepened on glass |
| `GlassRimBrush` | `#B3FFFFFF` to `#26FFFFFF`, top to bottom | `#2EFFFFFF` to `#0DFFFFFF` |
| `SegmentSelectedBrush` | `#FFFFFF` | `#48484A` |

In the worst case (a white backdrop behind a dark window, a black one behind a light window, alpha
compositing in sRGB) text on the tint keeps 9.17 light and 9.15 dark at strength 60 and 6.67 and 5.90 at
100. `ChromeSecondaryBrush` keeps 4.75 and 4.62 at 60 and is deepened to `#38383B` and `#D7D7DC` at 100
(4.58 and 4.59). The accent glyph of a toggled button keeps 3.16 and 3.37 at 60 in NoPlayer (3.13 and
3.40 in NoZip) and is deepened at 100 to `#4C4170` and `#C7BFE7` (3.14 and 3.01; NoZip `#65400A` and
`#DDBFA1`, 3.14 and 3.01). `TextSecondaryBrush` would fall to 2.82 and 3.97 at 60,
which is why chrome uses its own secondary tone. Accent text on a light tint over black stays below
4.5:1, so light glass chrome carries accent only as glyphs.

## Small windows

Small windows reduce spacing and hide secondary controls before anything else; every function stays
reachable through a visible control or a shortcut, and Settings stays visible at every normal window
size. NoPlayer below 600 px uses 12 px edges and 28 px option buttons and hides the volume slider;
the mini player hides the brand row, Settings, speed, audio and subtitles, and playlist (their keys
still work), and full screen hides the brand row as well. NoZip below 640 px hides the packed and
modified columns, shortens the path and gives the overwrite option and the actions their own row.
NoZip below 640 px also shows only the icons of New archive, Add files and Add folder, and hides Test
(Ctrl+T and the list menu still test).
