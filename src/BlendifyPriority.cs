// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 miscasquel

using Grasshopper;
using Grasshopper.Kernel;

namespace Blendify
{
    /// <summary>Assembly bootstrap: the earliest point where we can hook the canvas.</summary>
    public class BlendifyPriority : GH_AssemblyPriority
    {
        public override GH_LoadingInstruction PriorityLoad()
        {
            BlendifySettings.Load();
            SearchEngine.EnsureStarted();
            try
            {
                if (Instances.IsComponentServer)
                {
                    Instances.ComponentServer.GHAFileLoaded +=
                        (s, e) => SearchEngine.NotifyComponentServerChanged();
                }
            }
            catch
            {
            }
            Instances.CanvasCreated += CanvasHooks.Attach;
            // The editor may already exist when the plugin is (re)loaded.
            CanvasHooks.Attach(Instances.ActiveCanvas);
            return GH_LoadingInstruction.Proceed;
        }
    }
}
