// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 miscasquel

using System;
using System.Collections.Generic;

namespace Blendify
{
    internal readonly record struct VanillaMapping(string Input, string Action, InputChord[] Chords);

    /// <summary>
    /// Stock Grasshopper canvas controls and default menu shortcuts, shown for overlap
    /// reference only. These are not remappable through Blendify; some inputs overlap
    /// Blendify's defaults intentionally.
    /// </summary>
    internal static class VanillaMappings
    {
        public static readonly IReadOnlyList<VanillaMapping> CanvasControls = CreateCanvasControls();
        public static readonly IReadOnlyList<VanillaMapping> MenuShortcuts = CreateMenuShortcuts();

        public static string FindOverlap(InputChord chord)
        {
            if (!chord.IsBound)
                return null;
            var matches = new List<string>();
            CollectOverlaps(CanvasControls, chord, matches);
            CollectOverlaps(MenuShortcuts, chord, matches);
            return matches.Count == 0 ? null : string.Join("; ", matches);
        }

        private static void CollectOverlaps(
            IReadOnlyList<VanillaMapping> mappings,
            InputChord chord,
            List<string> matches)
        {
            foreach (var mapping in mappings)
            {
                foreach (var candidate in mapping.Chords)
                {
                    if (candidate == chord && !matches.Contains(mapping.Action))
                    {
                        matches.Add(mapping.Action);
                        break;
                    }
                }
            }
        }

        private static InputChord Mouse(GestureButton button, Modifiers modifiers)
            => new InputChord(button, modifiers);

        private static InputChord Keys(Modifiers modifiers, params int[] virtualKeys)
            => InputChord.Create(GestureButton.None, modifiers, virtualKeys);

        private static InputChord[] Chords(params InputChord[] chords) => chords;

        private static InputChord[] NoChords() => Array.Empty<InputChord>();

        private static IReadOnlyList<VanillaMapping> CreateCanvasControls()
        {
            return new[]
            {
                new VanillaMapping("Left drag", "Select, move objects and drag wires",
                    Chords(Mouse(GestureButton.Left, Modifiers.None))),
                new VanillaMapping("Left double-click", "Open component search",
                    Chords(Mouse(GestureButton.Left, Modifiers.None))),
                new VanillaMapping("Right click", "Context menu",
                    Chords(Mouse(GestureButton.Right, Modifiers.None))),
                new VanillaMapping("Right drag", "Pan canvas",
                    Chords(Mouse(GestureButton.Right, Modifiers.None))),
                new VanillaMapping("Ctrl + Right drag", "Zoom canvas",
                    Chords(Mouse(GestureButton.Right, Modifiers.Control))),
                new VanillaMapping("Mouse wheel", "Zoom canvas", NoChords()),
                new VanillaMapping("Middle click", "Radial menu",
                    Chords(Mouse(GestureButton.Middle, Modifiers.None))),
                new VanillaMapping("Space", "Open radial menu / link search; Rhino 9 also opens link search while dragging a wire",
                    Chords(Keys(Modifiers.None, 0x20))),
                new VanillaMapping("Alt + wire drop", "Insert Relay on an empty drop (Rhino 9)", NoChords()),
            };
        }

        private static IReadOnlyList<VanillaMapping> CreateMenuShortcuts()
        {
            const Modifiers Ctrl = Modifiers.Control;
            const Modifiers Shift = Modifiers.Shift;
            const Modifiers Alt = Modifiers.Alt;
            return new[]
            {
                new VanillaMapping("Ctrl+N / Ctrl+O / Ctrl+S", "New / open / save document",
                    Chords(Keys(Ctrl, 0x4E), Keys(Ctrl, 0x4F), Keys(Ctrl, 0x53))),
                new VanillaMapping("Ctrl+Shift+S", "Save document as",
                    Chords(Keys(Ctrl | Shift, 0x53))),
                new VanillaMapping("Ctrl+Shift+P", "Grasshopper preferences",
                    Chords(Keys(Ctrl | Shift, 0x50))),
                new VanillaMapping("Ctrl+W", "Close document",
                    Chords(Keys(Ctrl, 0x57))),
                new VanillaMapping("Ctrl+Z / Ctrl+Y", "Undo / redo",
                    Chords(Keys(Ctrl, 0x5A), Keys(Ctrl, 0x59))),
                new VanillaMapping("Ctrl+X / Ctrl+C / Ctrl+V", "Cut / copy / paste",
                    Chords(Keys(Ctrl, 0x58), Keys(Ctrl, 0x43), Keys(Ctrl, 0x56))),
                new VanillaMapping("Ctrl+Shift+V / Ctrl+Alt+V", "Paste in center / paste in place",
                    Chords(Keys(Ctrl | Shift, 0x56), Keys(Ctrl | Alt, 0x56))),
                new VanillaMapping("Delete", "Delete selected objects",
                    Chords(Keys(Modifiers.None, 0x2E))),
                new VanillaMapping("Ctrl+A / Ctrl+D", "Select all / deselect all",
                    Chords(Keys(Ctrl, 0x41), Keys(Ctrl, 0x44))),
                new VanillaMapping("Ctrl+Shift+I", "Invert selection",
                    Chords(Keys(Ctrl | Shift, 0x49))),
                new VanillaMapping("Ctrl+Shift+A / Ctrl+Shift+Left / Right", "Grow selection / grow upstream or downstream",
                    Chords(Keys(Ctrl | Shift, 0x41), Keys(Ctrl | Shift, 0x25), Keys(Ctrl | Shift, 0x27))),
                new VanillaMapping("Ctrl+G / Ctrl+Shift+G", "Group / ungroup",
                    Chords(Keys(Ctrl, 0x47), Keys(Ctrl | Shift, 0x47))),
                new VanillaMapping("Ctrl+B / Ctrl+F / Ctrl+Shift+B / F", "Put to back / bring to front / move backward or forward",
                    Chords(Keys(Ctrl, 0x42), Keys(Ctrl, 0x46), Keys(Ctrl | Shift, 0x42), Keys(Ctrl | Shift, 0x46))),
                new VanillaMapping("F3 / F4", "Find / create",
                    Chords(Keys(Modifiers.None, 0x72), Keys(Modifiers.None, 0x73))),
                new VanillaMapping("F5 / F6", "Recompute / clear",
                    Chords(Keys(Modifiers.None, 0x74), Keys(Modifiers.None, 0x75))),
                new VanillaMapping("F1", "Preview boundary",
                    Chords(Keys(Modifiers.None, 0x70))),
                new VanillaMapping("Ctrl+1 / Ctrl+2 / Ctrl+3", "No / wireframe / shaded preview",
                    Chords(Keys(Ctrl, 0x31), Keys(Ctrl, 0x32), Keys(Ctrl, 0x33))),
                new VanillaMapping("Ctrl+Q / Ctrl+E", "Toggle preview / toggle enable",
                    Chords(Keys(Ctrl, 0x51), Keys(Ctrl, 0x45))),
                new VanillaMapping("Insert", "Bake selected objects",
                    Chords(Keys(Modifiers.None, 0x2D))),
            };
        }
    }
}
