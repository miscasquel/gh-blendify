# Blendify

Blender-style mouse controls for the Grasshopper canvas (Rhino 8 / 9, Windows and Linux using wine).

## What it does

| Gesture | Behaviour |
| --- | --- |
| **Middle mouse drag** | Pan the canvas (replaces GH's MMB radial menu; space bar still opens it). |
| **Shift + right-drag across wires** | On release, insert one Relay per distinct source output among the wires the stroke crosses. Each relay is placed at the midpoint of the stroke/wire intersections for its source and reroutes that source's swept links through itself (one undo step). A trail and wire highlights preview the relays while dragging; a plain Shift+RMB click does nothing. |
| **Ctrl + right-drag across wires** | Cut every wire the stroke crosses (single undo step). |
| **Drag a wire from a socket and release without connecting** | Open the component search filtered to components and parameters with a compatible output (when dragged from an input) or input (when dragged from an output), showing suggestions immediately without typing, prioritising exact socket-type matches, matching socket aliases (name/nickname) and core Grasshopper components; the created component is auto-connected to the best weighted compatible socket. |
| **Drag a node with free outputs onto a wire** | Insert/splice it into a wire its bounding box intersects. Eligible wires highlight while dragging; the eligible wire closest to the cursor is highlighted and used on drop. The wire's source feeds the free node input best matching its data only when none of the node's inputs are connected, and the node's output best matching the wire's target replaces the wire's target source. Otherwise the old source is left unconnected. |

With Grasshopper's Profiler widget enabled (*Display → Canvas Widgets → Profiler*),
Blendify replaces its speech-balloon tags with compact, color-coded solve-time labels
above components and a `Σ` total below groups. Parameters such as sliders and panels are
not labelled.

Everything else stays stock Grasshopper: right-click menus, wheel zoom, left-drag
selection, double-click search, `Ctrl+Z` undo (all Blendify edits are undoable).

## Status

- All gestures listed above are implemented and were exercised by hand in Rhino 8; the
  plugin compiles against the Rhino 8 Grasshopper assemblies.
- API surface, gesture set and internals may change without notice; this is still early
  software.

## Philosophy

This is a personal, opinionated project, published openly in case someone finds it
useful. It deliberately replaces a few stock Grasshopper gestures with Blender-style ones
(see Notes). Feature requests are welcome.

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

## Notes

- `MMB click` no longer opens Grasshopper's radial menu (all MMB input belongs to pan).
- `Ctrl + RMB` no longer zooms; use the mouse wheel (or plain `RMB drag` to pan).
- The link-search popup is Grasshopper's own search dialog, but Blendify filters its hit
  list to candidates with a compatible socket on the side the wire needs: outputs when
  dragging from an input, inputs when dragging from an output. The popup opens with a
  suggested list of those compatible objects before anything is typed (ordered by the
  same socket/core priority, then alphabetically); typing narrows the list as usual.
  Types must match exactly or
  be assignable in the wire's direction (generic sockets and unknown types also match);
  exact types outrank compatible ones, socket aliases (matching parameter name or
  nickname, case-insensitive) add a 1.5× boost without outranking an exact type, and core
  Grasshopper libraries add another 1.5×. Auto-connect picks the highest-weighted
  compatible socket and wires it automatically. Hits are ordered with Grasshopper's match
  weight boosted by the same socket-type, alias and core-library weights; clusters and
  user objects count as non-core.
- The link-search popup opens whenever a wire drag ends without Grasshopper making a
  connection, even when the release is over a group or another wire. Releasing outside the
  canvas or cancelling with `Esc` does not open it.
- Wire auto-insert applies to exactly one selected top-level component or parameter whose
  outputs are all unconnected. A wire is eligible only when its curve intersects the
  dragged node's bounding box; the eligible wire closest to the cursor is highlighted and
  receives the insertion. If none of the node's inputs are connected, the wire's old
  source feeds the highest-weighted free input. If any input is already wired, its
  inputs are left untouched and only the downstream side is reconnected through the
  output most compatible with the wire target, leaving the old source unconnected; the
  cable is effectively cut upstream. Hold `Alt` on release to suppress the automatic
  connection. Dragging a multi-object selection never auto-inserts.
- In Rhino 9, `Space` during a wire drag and `Alt`+drop are handled by Grasshopper itself;
  Blendify stays out of those paths.
- A Shift+RMB relay is created per distinct source output, so streams from different
  outputs are not merged. The relay is placed at the midpoint of that output's
  stroke/wire intersections.
- Shift+RMB only inserts relays while dragging; a click with no movement does nothing.
- With the Profiler widget visible, Blendify replaces its balloons with a tiny `ms` label
  above each component: neutral gray below `0.05 ms`, green below `5 ms`, amber below
  `50 ms` and red from `50 ms` up. Sliders, panels and other parameters are not labelled.
  Groups show a `Σ` label with the sum of the solve times of the components inside them,
  including nested groups. Native profiler tags are suppressed while Blendify is loaded,
  and the Profiler widget itself remains the on/off switch. Labels are skipped in canvas
  thumbnails and image exports.

## Build

Requires the .NET SDK (7 or newer).

```
dotnet build -c Release
```

The plugin is produced at `bin/Release/Blendify.gha`. It is compiled against the
Grasshopper 8 API and loads in Rhino 8 and Rhino 9. Rhino assemblies are never copied
next to the plugin.

On non-Windows machines the project can still be compiled for verification because
`EnableWindowsTargeting` is set.

Geometry and socket-matching tests need the .NET 8 SDK and run without Rhino:

```
dotnet run --project tests/Blendify.Tests -c Release
```

## Layout

```
src/
  BlendifyPriority.cs          assembly bootstrap (GH_AssemblyPriority)
  CanvasHooks.cs               attaches a CanvasState to every GH_Canvas
  CanvasState.cs               gesture routing + search popups
  LinkSearchFilter.cs          filters link-search hits by socket compatibility
  GhOps.cs                     wire queries, insertion, connect/cut with undo
  WireGeometry.cs              pure wire curve, bounds and stroke hit geometry
  SocketMatching.cs            directed socket compatibility and search-result priority
  MmbInputFilter.cs            claims MMB before Grasshopper's canvas handler
  MmbCanvasValidator.cs        suppresses GH's MMB canvas menu as a backstop
  ProfilerOverlay.cs           compact solve-time labels over components and groups
  Interactions/
    MmbPanInteraction.cs       Blender-style middle-mouse pan
    WireStrokeInteraction.cs   shared wire-sweep stroke/highlight lifecycle
    RelayInteraction.cs        Shift+RMB reroute insertion
    WireCutInteraction.cs      Ctrl+RMB wire cutting
tests/
  Blendify.Tests/              dependency-free geometry and socket tests
```

## Credits

Socket-alias (name or nickname) matching in socket selection and link-search ranking was
inspired by [WireSensei](https://github.com/taqialdean/WireSensei) by Taqieddin.

## License

GPL-3.0-or-later — see [LICENSE](LICENSE).
