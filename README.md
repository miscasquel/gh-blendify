# Blendify

Blender-style mouse and keyboard controls for the Grasshopper canvas
(Rhino 8 / 9, Windows and Linux via Wine).

> **Media placeholder — `docs/media/hero.gif`**: short clip showing the headline
> gestures (pan, relay insert, wire cut, wire-drop search).

## Overview

Blendify brings Blender-style mouse and keyboard behaviour to the Grasshopper canvas:
middle-mouse panning, stroke-based wire cutting and relay insertion, cursor-relative
component search, and compact profiler labels.

This is a personal, opinionated project, published openly in case someone finds it
useful. It deliberately replaces a few stock Grasshopper gestures with Blender-style
ones (see [Features](#features)); feature requests are welcome. Everything not described
here stays stock Grasshopper: right-click menus, wheel zoom, left-drag selection,
double-click search, and `Ctrl+Z` undo (all Blendify edits are undoable).

### What it does

#### Middle-mouse pan

Drag with the middle mouse button to pan the canvas. Replaces Grasshopper's MMB radial
menu; the space bar still opens it.

> **Media placeholder — `docs/media/pan.gif`**

#### Relay insertion

Hold `Shift` and right-drag across wires: on release, one Relay is inserted per distinct
source output and the swept links are rerouted through it.

> **Media placeholder — `docs/media/relay.gif`**

#### Wire cutting

Hold `Ctrl` and right-drag across wires to cut every wire the stroke crosses.

> **Media placeholder — `docs/media/cut.gif`**

#### Cut with reconnect

`Ctrl+X` (or *Edit → Cut*) removes the selected components and parameters and reconnects
their wires using the best-matching incoming sources.

![reconnect](docs/media/reconnect.gif)

#### Link search on wire drop

Drag a wire from a socket and release without connecting to open a component search
already filtered and ranked for the socket's type; the created component connects
automatically.

> **Media placeholder — `docs/media/search.gif`**

#### Insert onto wire

Drag a node with free outputs onto a wire to splice it in. Short wires also trigger a
canvas split to make room.

> **Media placeholder — `docs/media/insert.gif`**

#### Compact profiler labels

With Grasshopper's Profiler widget enabled, Blendify replaces its speech balloons with
small, color-coded solve-time labels above components and `Σ` totals on groups.

> **Media placeholder — `docs/media/profiler.gif`**

## Features

### Pan and stock gestures

- `MMB drag` pans the canvas. `MMB click` no longer opens Grasshopper's radial menu (all
  MMB input belongs to pan; the space bar still opens it).
- `Ctrl + RMB` no longer zooms; use the mouse wheel (or plain `RMB drag` to pan).
- The pan binding is rebindable under [Settings → Keymap](#settings).

### Relay insertion

- Hold `Shift` and right-drag across wires. On release, one Relay is inserted per
  distinct source output among the wires the stroke crosses; streams from different
  outputs are not merged.
- Each relay is placed at the midpoint of the stroke/wire intersections for its source
  and reroutes that source's swept links through itself, in one undo step.
- A trail and wire highlights preview the relays while dragging. Relays are only
  inserted while dragging; a plain `Shift+RMB` click with no movement does nothing.
- Default binding: `Shift+RMB`, rebindable under [Settings → Keymap](#settings).

### Wire cutting

- Hold `Ctrl` and right-drag across wires to cut every wire the stroke crosses, in a
  single undo step.
- Highlight and trail colours are configurable under [Settings](#settings).
- Default binding: `Ctrl+RMB`, rebindable under [Settings → Keymap](#settings).

### Cut with reconnect

- `Ctrl+X` and *Edit → Cut* replace Grasshopper's cut-to-clipboard when only components
  and parameters are selected.
- They remove the selected nodes and reconnect their wires: incoming sources are ranked
  for each outgoing target by socket compatibility (exact, assignable/castable, generic,
  then incompatible fallback). Ties keep the higher input, and one source may feed
  several outgoing wires. The whole edit is one undo step.
- Selections containing other objects keep Grasshopper's stock cut behaviour.

### Link search on wire drop

- The link-search popup is Grasshopper's own search dialog, with Blendify ranking and
  filtering its hit list. It opens whenever a wire drag ends without Grasshopper making
  a connection, even when the release is over a group or another wire. Releasing
  outside the canvas or cancelling with `Esc` does not open it.
- Before anything is typed, the popup suggests components with a compatible socket on
  the side the wire needs: outputs when dragging from an input, inputs when dragging
  from an output. Typing searches all components, including ones whose sockets are not
  compatible, and implied syntax such as `"` for a panel, `/2` for a division or a bare
  number for a number slider is always shown.
- Types that match exactly, can be assigned in the wire's direction, or can be cast
  between goo types (for example a Colour Swatch feeding a material input) outrank
  incompatible fallback matches; generic sockets and unknown types also match. Exact
  types outrank compatible ones, socket aliases (matching parameter name or nickname,
  case-insensitive) give an extra boost without outranking an exact type, and core
  Grasshopper libraries get another boost. Incompatible matches stay available at the
  fallback weight. Hits are ordered with Grasshopper's match weight boosted by the same
  socket-type, alias and core-library weights; clusters and user objects count as
  non-core. The search multipliers are configurable under
  [Settings → Search ranking](#settings) and are also used when picking sockets for
  insertion and auto-connect.
- Auto-connect picks the highest-weighted socket and wires it automatically, falling
  back to the best incompatible socket when no compatible socket exists. Wire-drop
  search and auto-connect of the created component can each be switched off under
  [Settings → Behaviour](#settings).
- At Grasshopper startup Blendify checks the saved search index with a cheap in-memory
  install identity, then parses and validates `Blendify.search-index.bin` on the
  background search worker, so normal cached startup is not blocked by index loading.
  The first launch after installing or updating Blendify, or after changes to Rhino,
  Grasshopper, installed libraries or custom nodes, may freeze Grasshopper while the
  index is rebuilt synchronously. The index and goo-conversion results are reused
  across sessions while the installation is unchanged. Changes to plugins or user
  objects while Grasshopper is running are picked up next session. Search ranking and
  wire-drag prefetching also run on the background worker; dragging a wire prefetches
  compatible suggestions so releasing it opens the popup already populated.

### Insert onto wire

- Wire auto-insert applies to exactly one selected top-level component or parameter
  whose outputs are all unconnected. A wire is eligible only when its curve intersects
  the dragged node's bounding box; the eligible wire closest to the cursor is
  highlighted while dragging and receives the insertion on drop.
- If none of the node's inputs are connected, the wire's old source feeds the most
  primary compatible free input (required, without persistent default values and
  preferring stream access). If any input is already wired, its inputs are left
  untouched, leaving the old source unconnected; the cable is effectively cut upstream.
- The downstream side is reconnected through the free output paired with the active
  input channel when one can be identified (matching label, type or socket index), and
  otherwise through the output most compatible with the wire target. Generic `IGH_Goo`
  sockets are treated as wildcards, not exact type matches. Dragging a multi-object
  selection never auto-inserts.
- Hold `Alt` on release to suppress the automatic connection. The suppress modifier is
  configurable under [Settings → Keymap](#settings).
- When the wire being inserted on is horizontally shorter than 1.3 times the inserted
  node's width, every non-group object whose pivot is right of the inserted node shifts
  right by the inserted node's width, mirroring Grasshopper's `Alt+LMB` canvas split,
  and the inserted node is centred on the midpoint between the wire grips. Group
  outlines follow their moved members. The shift, centring and rewiring share one undo
  step.
- Auto-insert and canvas push on short-wire insertion can each be switched off under
  [Settings → Behaviour](#settings).

### Compact profiler labels

- With the Profiler widget visible, Blendify replaces its balloons with a tiny `ms`
  label above each component, color-coded by solve time (neutral gray, green, amber,
  red; thresholds and label size under [Settings → Profiler](#settings)).
- Sliders, panels and other parameters are not labelled. Groups show a `Σ` label with
  the sum of the solve times of the components inside them, including nested groups.
  Native profiler tags are suppressed while the compact labels are enabled, and the
  Profiler widget itself remains the on/off switch. Labels are skipped in canvas
  thumbnails and image exports.
- Compact profiler labels can be switched off under [Settings → Behaviour](#settings).

### Platform notes

- In Rhino 9, `Space` during a wire drag and `Alt`+drop are handled by Grasshopper
  itself; Blendify stays out of those paths.

## Settings

Blendify adds a **Blendify** category to Grasshopper's Settings window (*File →
Preferences…*). It lets you rebind the mouse gestures, change the modifier held to
suppress auto-connect, toggle the automatic behaviours, recolour the relay/cut/insertion
highlights and trails, tune the compact profiler label size and thresholds and adjust the
socket/search ranking weights. Changes apply immediately and are stored in Grasshopper's
settings folder (`Blendify.preferences`). The defaults are the gestures and values
described below.

![](docs/media/settings.png)

- **Behaviour**: auto-insert, canvas push on short-wire insertion, unconnected wire-drop
  search, auto-connect of the component created by that search, and compact profiler
  labels can each be switched off. Also holds the relay, cut and insertion highlight and
  trail colours.
- **Keymap**: rebind pan, relay and cut to any combination of keyboard keys, one mouse
  button and modifiers. Defaults are `MMB drag` for pan, `Shift+RMB` for relay and
  `Ctrl+RMB` for cut. Clicking *Change* records the inputs held together live and saves
  the binding when all inputs are released (`Esc` cancels). Keyboard-only chords run
  while the chord is held during a left-mouse drag; mouse bindings may also require
  held keys. When several bindings could match, the one requiring more keyboard keys
  wins; equally specific overlapping bindings are rejected. Bindings match modifiers
  exactly and are applied live: for example `Ctrl+Shift+RMB` is its own unbound chord
  unless assigned, and clearing the pan binding returns plain MMB to Grasshopper's
  radial menu. A keyboard-only binding such as `K` triggers while the chord is held and
  the left mouse button drags on the canvas; a binding such as `K+RMB` requires both the
  key and the mouse button. Binding plain left or right mouse therefore replaces
  Grasshopper selection/insertion or the context menu for that input. Binding a mouse
  button that Grasshopper normally uses replaces that stock input while the chord is
  active, and *Clear* returns it to Grasshopper. The suppress-auto-connect setting
  (default `Alt`) is modifier-only and configurable from the `Ctrl`/`Shift`/`Alt`
  checkboxes.
- **Profiler**: label size (in points, default `6`, matching Grasshopper's small font)
  and colour thresholds (in ms) for the compact labels. Default thresholds are `0.05`,
  `5` and `50` ms: neutral gray below `0.05`, green below `5`, amber below `50` and red
  from `50` up.
- **Search ranking**: multipliers for exact types, compatible types, incompatible
  fallback types, socket alias matches and core Grasshopper libraries; defaults are
  `2.0`, `1.0`, `0.5`, `1.5` and `1.5`.

## Install

Download `Blendify.gha` from the
[latest release](https://github.com/miscasquel/gh-blendify/releases/latest) — no
compiler or .NET SDK needed.

1. Close Rhino.
2. If Windows marked the download as blocked, right-click the file → *Properties* →
   tick *Unblock* → *OK*.
3. Copy `Blendify.gha` into Grasshopper's libraries folder:

   ```
   %APPDATA%\Grasshopper\Libraries\Blendify.gha
   ```

4. Start Rhino; Blendify loads automatically. (In Grasshopper, *File → Special Folders
   → Components Folder* opens the same folder.)

`Blendify.gha` is a single plugin assembly; it uses the Grasshopper assemblies that ship
with Rhino, so there is nothing else to install.

## For developers

### Status

- All gestures listed above are implemented and were exercised by hand in Rhino 8; the
  plugin compiles against the Rhino 8 Grasshopper assemblies.
- API surface, gesture set and internals may change without notice; this is still early
  software.

### Build

Requires the .NET SDK (7 or newer).

```
dotnet build -c Release
```

The plugin is produced at `bin/Release/Blendify.gha`. It is compiled against the
Grasshopper 8 API and loads in Rhino 8 and Rhino 9. Rhino assemblies are never copied
next to the plugin.

On non-Windows machines the project can still be compiled for verification because
`EnableWindowsTargeting` is set.

### Tests

Geometry and socket-matching tests need the .NET 8 SDK and run without Rhino:

```
dotnet run --project tests/Blendify.Tests -c Release
```

### Layout

```
src/
  BlendifyPriority.cs          assembly bootstrap (GH_AssemblyPriority)
  CanvasHooks.cs               attaches a CanvasState to every GH_Canvas
  CanvasState.cs               gesture routing + wire-drag suggestion prefetch
  PopupBridge.cs               guarded reflection bridge to GH_PopupSearchDialog internals
  LinkSearchFilter.cs          applies prepared/background search results to the popup
  SearchEngine.cs              background index load/build, ranking and prepared suggestions
  SearchIndexFile.cs           persisted search-index binary format and validation
  SearchIndexStore.cs          search-index file, install identity and type keys
  GhOps.cs                     wire queries, insertion, connect/cut with undo
  WireGeometry.cs              pure wire curve, bounds and stroke hit geometry
  InsertOffset.cs              pure wire-insertion canvas split calculation
  InsertionRouting.cs          pure through-channel input/output socket pairing
  SocketMatching.cs            directed socket compatibility and search-result priority
  MmbInputFilter.cs            claims MMB before Grasshopper's canvas handler
  MmbCanvasValidator.cs        suppresses GH's MMB canvas menu as a backstop
  ProfilerOverlay.cs           compact solve-time labels over components and groups
  Settings/
    BlendifyOptions.cs         preference model, action metadata, normalization
    InputChord.cs              chord types, numeric key codes and parsing
    InputMapping.cs            WinForms/physical input mapping and display names
    BlendifySettings.cs        settings lifecycle and change broadcast
    SettingsStore.cs           key=value file format, atomic write, tolerant parse
    SettingsCategory.cs        native Grasshopper Settings category and frontends
    SettingsUi.cs              shared settings base, layout and live-update plumbing
    CaptureSession.cs          pure capture event forwarding and completion state
    KeymapSettingsControl.cs   gesture bindings, capture surface and suppress modifier
    OptionsSettingsControls.cs behaviour, colour, profiler and search panels
  Interactions/
    IGestureInteraction.cs     shared marker for keymap-started interactions
    PanInteraction.cs          configurable mouse-chord pan
    WireStrokeInteraction.cs   shared wire-sweep stroke/highlight lifecycle
    RelayInteraction.cs        configurable reroute insertion sweep
    WireCutInteraction.cs      configurable wire cutting sweep
tests/
  Blendify.Tests/              dependency-free geometry, socket and options tests
```

## Credits

Blendify's gesture set is modelled on [Blender](https://www.blender.org/) (the Blender
Foundation and its contributors) — in particular Blender's middle-mouse pan, wire-cut and
insert-on-wire interactions. It is an independent project and is not affiliated with or
endorsed by the Blender Foundation.

Socket-alias (name or nickname) matching in socket selection and link-search ranking was
inspired by [WireSensei](https://github.com/taqialdean/WireSensei) by Taqieddin.

## License

GPL-3.0-or-later — see [LICENSE](LICENSE).
