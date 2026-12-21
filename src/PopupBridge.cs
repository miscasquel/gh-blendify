// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 miscasquel

using System;
using System.Collections;
using System.Drawing;
using System.Reflection;
using Grasshopper;
using Grasshopper.GUI.Canvas;
using Grasshopper.Kernel;
using Grasshopper.Kernel.Special;

namespace Blendify
{
    /// <summary>
    /// Guarded reflection bridge to the private internals of Grasshopper's
    /// <see cref="GH_PopupSearchDialog"/>. <see cref="Current"/> is null when the
    /// reflected members are unavailable, so callers can fall back to the stock popup.
    /// </summary>
    internal sealed class PopupBridge
    {
        public static PopupBridge Current { get; } = TryCreate();

        private readonly PropertyInfo _hitList;
        private readonly PropertyInfo _proxy;
        private readonly PropertyInfo _cluster;
        private readonly PropertyInfo _weight;
        private readonly PropertyInfo _region;
        private readonly ConstructorInfo _proxyHit;
        private readonly FieldInfo _itemHeight;
        private readonly FieldInfo _implied;
        private readonly PropertyInfo _selectedIndex;

        private PopupBridge(
            PropertyInfo hitList,
            PropertyInfo proxy,
            PropertyInfo cluster,
            PropertyInfo weight,
            PropertyInfo region,
            ConstructorInfo proxyHit,
            FieldInfo itemHeight,
            FieldInfo implied,
            PropertyInfo selectedIndex)
        {
            _hitList = hitList;
            _proxy = proxy;
            _cluster = cluster;
            _weight = weight;
            _region = region;
            _proxyHit = proxyHit;
            _itemHeight = itemHeight;
            _implied = implied;
            _selectedIndex = selectedIndex;
        }

        public static PopupBridge TryCreate()
        {
            try
            {
                const BindingFlags flags =
                    BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;
                var dialogType = typeof(GH_PopupSearchDialog);
                var hitList = dialogType.GetProperty("HitList", flags);
                var listType = hitList?.PropertyType;
                if (listType == null || !listType.IsGenericType)
                    return null;

                var hitType = listType.GetGenericArguments()[0];
                var proxy = hitType.GetProperty("Proxy", flags);
                var cluster = hitType.GetProperty("Cluster", flags);
                var weight = hitType.GetProperty("Weight", flags);
                var region = hitType.GetProperty("Region", flags);
                if (proxy == null || cluster == null || weight == null || region == null || !region.CanWrite)
                    return null;

                ConstructorInfo proxyHit = null;
                foreach (var candidate in hitType.GetConstructors(flags))
                {
                    var parameters = candidate.GetParameters();
                    if (parameters.Length == 2
                        && parameters[0].ParameterType == typeof(double)
                        && parameters[1].ParameterType == typeof(IGH_ObjectProxy))
                    {
                        proxyHit = candidate;
                        break;
                    }
                }
                if (proxyHit == null)
                    return null;

                var itemHeight = dialogType.GetField(
                    "ItemHeight", BindingFlags.Static | BindingFlags.NonPublic);
                if (itemHeight == null || itemHeight.FieldType != typeof(int))
                    return null;

                return new PopupBridge(
                    hitList,
                    proxy,
                    cluster,
                    weight,
                    region,
                    proxyHit,
                    itemHeight,
                    dialogType.GetField("m_implied", flags),
                    dialogType.GetProperty("SelectedIndex", flags));
            }
            catch
            {
                return null;
            }
        }

        public IList GetHitList(GH_PopupSearchDialog dialog)
            => _hitList.GetValue(dialog, null) as IList;

        public IGH_ObjectProxy GetProxy(object hit)
            => _proxy.GetValue(hit, null) as IGH_ObjectProxy;

        public GH_Cluster GetCluster(object hit)
            => _cluster.GetValue(hit, null) as GH_Cluster;

        public double GetWeight(object hit)
            => (double)_weight.GetValue(hit, null);

        public void SetRegion(object hit, Rectangle region)
            => _region.SetValue(hit, region, null);

        public object CreateProxyHit(double weight, IGH_ObjectProxy proxy)
            => _proxyHit.Invoke(new object[] { weight, proxy });

        public int ItemHeight => (int)_itemHeight.GetValue(null);

        public bool IsImplied(GH_PopupSearchDialog dialog)
            => _implied != null && _implied.GetValue(dialog) != null;

        public void SelectFirst(GH_PopupSearchDialog dialog)
        {
            if (_selectedIndex != null && _selectedIndex.CanWrite)
                _selectedIndex.SetValue(dialog, 0, null);
        }
    }
}
