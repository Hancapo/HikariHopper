# Working on HikariHopper

A Windows desktop tool for modders, in C# with Avalonia. It should feel like a native program made by a careful developer, not a web page in a window.

## Before any UI work

1. **Look at what there is.** `src/Hikari.Avalonia` holds the theme and every control and layout. See them all, live:

   ```powershell
   dotnet run --project tools/ControlGallery -c Release
   ```

   Or in words, all of them or those for something: what each is for, its forms and the files that use it.

   ```powershell
   dotnet run --project tools/ControlGallery -- --list menu
   ```

   Or as one picture per page, in a folder that exists:

   ```powershell
   $env:HIKARI_TEST_PICTURES = "C:\pictures"
   dotnet run --project tests -- --filter-class "*ControlGalleryTests"
   ```

2. **Find the nearest screen in the app and follow it:** its control, its sizes, its order.
3. **Nothing fits? Show a mockup first.** A new control, layout or style is agreed on before it's built. Mock it with the real controls, beside a real screen, and offer options to pick from.

## What to use

| For | Use |
| --- | --- |
| A question | `QuestionSheet`: an icon, the question, and what comes of it where that isn't plain |
| A few fields to fill in | `DialogSheet`, with its buttons at the right, the one that acts last |
| What is read or looked through | `ModalSheet` |
| A page of settings | `SettingsPage`, with a `SettingsSection` for each thing they're about and a `SettingsRow` for each setting |
| Several pages in a sheet | `SideRail` at its left |
| A section's name | `SectionHeading` |
| A list in a panel | `PanelList`, with a `FilterBar` over it, and a `PropertiesSplit` when what's picked has properties |
| A panel at the foot of a view | `BottomDrawer` |
| An object's properties | `InspectorSheet`, filled with `InspectorParts` and `InspectorFold`s |
| A button | `ChromeToolButton`: `Raised` is plain, `Primary` what the dialog is for, `Destructive` what can't be undone |
| A toolbar's buttons | `ToolWell` for each group, 8 px apart; `ToolStrip` over a 3D view |
| On or off | `OnOffSwitch` in settings, `SquareCheckBox` in lists and properties |
| One of two or three | `SegmentedSwitch` |
| One of more | `FlatComboBox`, or `PickerField` over a 3D view; `ChoiceWell` when a dialog is for that |
| A number | `ScrubField`, or `WholeNumberField` for whole ones |
| Text | `FlatTextField`, or `KeptTextField` when it's checked and kept with Enter |
| A menu | `RetroMenu`, or `MenuRows` in a `DropdownWindow` over a 3D view |
| An icon | `LucideIcon`, by name |

All of it is in one namespace: `using Hikari;` in C#, `xmlns:h="using:Hikari"` in XAML. In C#, write `Hikari.Theme` in full: `Theme` alone is a property every control has.

Avalonia's own `Button`, `TextBox`, `ComboBox` and the like aren't used directly.

### Checked by the build

`tools/Hikari.Analyzers` fails the app's build, in C# and in XAML, and says what to use instead:

| Rule | On |
| --- | --- |
| `HK001` | a control of Avalonia's that the library has its own for |
| `HK002` | a literal colour |
| `HK003` | a literal font or font size |
| `HK004` | a literal corner |
| `HK005` | a literal height of a `ChromeToolButton` |

What is right as a literal, as a picture of the sun, is excepted where it is, with the reason; without one it's `HK000`. An exception isn't a way round a token that's missing: that is added to `Hikari.Theme`.

```csharp
#pragma warning disable HK002 // the system's pointer, in its colours
```

```xml
<!-- HK003: the app's own name, larger than any title in it -->
```

## The look

- **Wells and raised segments.** What is typed in or chosen from is sunken (`InsetBg`); what is pressed is raised (`ChromeRaised`). A dark one-pixel seam parts things.
- **Everything from `Hikari.Theme`:** colours, fonts, sizes and corners. No literal colour, font size or radius in a view.
- **Colour means something.** Green is a selection or the main action, blue is what is on, red is an error or what can't be undone. Nothing is coloured to decorate.
- **Two fonts.** Archivo for the interface; Space Mono for names, numbers, paths and keys.
- **Panels beside a view.** On `SidebarBg`, with rows of 24 px (`PanelRowHeight`) and names in Space Mono at `SmallFontSize`. What is picked has `SelectionWash` and `SelectionRing`, what is pointed at `HoverChrome`.
- **Dense.** Rows are 26 px, and so are fields and the buttons in panels and beside fields (`ButtonHeight`). A dialog's footer and Settings have buttons of 28 (`DialogButtonHeight`); inside a row, a field or a heading they're 20 (`SmallButtonHeight`). In a bar they're 24 (`BarButtonHeight`), or what the bar says. Rare things are folded, and a fact is said once.
- **No label a field doesn't need.** What's in it, its placeholder or its icon says what it is: a name field holds a name. A label is for what those can't say ("Quality"). The automation name always says it.

## Rejected, not to be proposed again

- Pills, fully round shapes and phone-style toggles.
- Cards, tiles or banners that aren't the library's.
- Dots, underlines or count badges to say a button is on: its raised or sunken state says it.
- A box inside a box, as a list with its own frame inside a dropdown.
- Keyboard shortcuts in tooltips. They go beside menu items and in Help > Keyboard shortcuts.

## Words

- Short, technical and impersonal. Never "you", a question or an aside.
- Sentence case, with `…` on what opens a dialog. Small capitals only head a section.
- A tooltip only where the name or the icon doesn't say it all.
- What can't be used now is shown disabled, with why where it isn't plain.

## Changing the library

- `src/Hikari.Avalonia` knows no game, no file and no part of the app. What needs one of those belongs in `src/Views`.
- A new control goes in the gallery (`tools/ControlGallery/Pages`), in each of its forms; a test fails until it does.
- Every control works from the keyboard and has an automation name.

## Checking

- Look at a picture of the change next to what was there before. That it lays out without errors doesn't mean it looks right.
- Run the tests of what changed while working, and the whole suite once at the end.
- Building and testing are in the [README](README.md); adding a game is in [ADDING_A_GAME.md](ADDING_A_GAME.md).
- Commits follow Conventional Commits. Each change is a branch and a pull request of its own.
