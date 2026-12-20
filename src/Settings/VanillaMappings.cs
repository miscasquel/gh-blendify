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
        public static readonly IReadOnlyList<VanillaMapping> CanvasControls = new[]
        {
            new VanillaMapping("Left drag", "Select, move objects and drag wires",
                new[] { new InputChord(GestureButton.Left, Modifiers.None) }),
            new VanillaMapping("Left double-click", "Open component search",
                new[] { new InputChord(GestureButton.Left, Modifiers.None) }),
            new VanillaMapping("Right click", "Context menu",
                new[] { new InputChord(GestureButton.Right, Modifiers.None) }),
            new VanillaMapping("Right drag", "Pan canvas",
                new[] { new InputChord(GestureButton.Right, Modifiers.None) }),
            new VanillaMapping("Ctrl + Right drag", "Zoom canvas",
                new[] { new InputChord(GestureButton.Right, Modifiers.Control) }),
            new VanillaMapping("Mouse wheel", "Zoom canvas", Array.Empty<InputChord>()),
            new VanillaMapping("Middle click", "Radial menu",
                new[] { new InputChord(GestureButton.Middle, Modifiers.None) }),
            new VanillaMapping("Space", "Radial menu / link search (Rhino 9 wire-drag search)",
                new[] { InputChord.Create(GestureButton.None, Modifiers.None, new[] { 0x20 }) }),
            new VanillaMapping("Alt + wire drop", "Insert Relay on an empty drop (Rhino 9)", Array.Empty<InputChord>()),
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
