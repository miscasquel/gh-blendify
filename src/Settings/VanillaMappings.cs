// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 miscasquel

using System;
using System.Collections.Generic;

namespace Blendify
{
    internal readonly record struct VanillaMapping(string Input, string Action, InputChord[] Chords);

    /// <summary>Stock Grasshopper canvas controls for overlap reference only.</summary>
    internal static class VanillaMappings
    {
        private static VanillaMapping M(string input, string action, params InputChord[] chords)
            => new VanillaMapping(input, action, chords);

        public static readonly IReadOnlyList<VanillaMapping> CanvasControls = new[]
        {
            M("Left drag", "Select, move objects and drag wires", new InputChord(GestureButton.Left, Modifiers.None)),
            M("Left double-click", "Open component search", new InputChord(GestureButton.Left, Modifiers.None)),
            M("Right click", "Context menu", new InputChord(GestureButton.Right, Modifiers.None)),
            M("Right drag", "Pan canvas", new InputChord(GestureButton.Right, Modifiers.None)),
            M("Ctrl + Right drag", "Zoom canvas", new InputChord(GestureButton.Right, Modifiers.Control)),
            M("Mouse wheel", "Zoom canvas"),
            M("Middle click", "Radial menu", new InputChord(GestureButton.Middle, Modifiers.None)),
            M("Space", "Radial menu / link search (Rhino 9 wire-drag search)",
                InputChord.Create(GestureButton.None, Modifiers.None, new[] { 0x20 })),
            M("Alt + wire drop", "Insert Relay on an empty drop (Rhino 9)"),
        };

        public static string FindOverlap(InputChord chord, IEnumerable<VanillaMapping> mappings)
        {
            if (!chord.IsBound || mappings == null) return null;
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
    }
}
