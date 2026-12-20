// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 miscasquel

using System;
using System.Collections.Generic;

namespace Blendify
{
    internal readonly record struct VanillaMapping(string Input, string Action, InputChord[] Chords);

    /// <summary>
    /// Stock Grasshopper canvas controls, shown for overlap reference only. Menu shortcuts
    /// are read from the active Grasshopper editor rather than hard-coded.
    /// </summary>
    internal static class VanillaMappings
    {
        public static readonly IReadOnlyList<VanillaMapping> CanvasControls = CreateCanvasControls();

        public static string FindOverlap(InputChord chord, IEnumerable<VanillaMapping> mappings)
        {
            if (!chord.IsBound || mappings == null)
                return null;
            var matches = new List<string>();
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
            return matches.Count == 0 ? null : string.Join("; ", matches);
        }

        private static InputChord Mouse(GestureButton button, Modifiers modifiers)
            => new InputChord(button, modifiers);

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
                new VanillaMapping(
                    "Space",
                    "Open radial menu / link search; Rhino 9 also opens link search while dragging a wire",
                    Chords(InputChord.Create(GestureButton.None, Modifiers.None, new[] { 0x20 }))),
                new VanillaMapping("Alt + wire drop", "Insert Relay on an empty drop (Rhino 9)", NoChords()),
            };
        }
    }
}
