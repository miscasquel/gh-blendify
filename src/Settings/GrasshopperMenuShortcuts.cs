// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 miscasquel

using System;
using System.Collections;
using System.Collections.Generic;
using System.Reflection;
using System.Windows.Forms;
using Grasshopper;
using Grasshopper.GUI;

namespace Blendify
{
    /// <summary>
    /// Reads the active Grasshopper editor's menu shortcuts for the reference panel and
    /// overlap warnings, so the list does not drift from the user's Grasshopper version.
    /// </summary>
    internal static class GrasshopperMenuShortcuts
    {
        public static IReadOnlyList<VanillaMapping> GetCurrent()
        {
            var result = new List<VanillaMapping>();
            try
            {
                var editor = Instances.DocumentEditor;
                if (editor == null)
                    return result;
                var method = editor.GetType().GetMethod(
                    "GetMenuShortcuts",
                    BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public);
                var shortcuts = method?.Invoke(editor, null) as IEnumerable;
                if (shortcuts == null)
                    return result;

                foreach (object item in shortcuts)
                {
                    if (!(item is GH_MenuShortcut shortcut) || shortcut.Shortcut == Keys.None)
                        continue;
                    var chord = InputMapping.ShortcutChord(shortcut.Shortcut);
                    if (!chord.HasValue)
                        continue;
                    string input = string.IsNullOrWhiteSpace(shortcut.ShortcutText)
                        ? chord.Value.ToDisplayString()
                        : shortcut.ShortcutText;
                    string action = (shortcut.ItemPath ?? string.Empty).Replace("\\", " → ");
                    if (string.IsNullOrWhiteSpace(action))
                        continue;
                    result.Add(new VanillaMapping(input, action, new[] { chord.Value }));
                }
            }
            catch
            {
                // The reference list is optional if Grasshopper internals differ.
            }
            result.Sort((a, b) => string.Compare(a.Action, b.Action, StringComparison.OrdinalIgnoreCase));
            return result;
        }
    }
}
