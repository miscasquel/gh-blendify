// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 miscasquel

using System;
using System.Collections;
using System.Drawing;
using System.Reflection;
using System.Windows.Forms;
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
        private readonly ConstructorInfo _clusterHit;
        private readonly FieldInfo _itemHeight;
        private readonly FieldInfo _implied;
        private readonly PropertyInfo _selectedIndex;
        private readonly MethodInfo _nativeTextChanged;
        private readonly MethodInfo _createImpliedObject;

        private PopupBridge(
            PropertyInfo hitList,
            PropertyInfo proxy,
            PropertyInfo cluster,
            PropertyInfo weight,
            PropertyInfo region,
            ConstructorInfo proxyHit,
            ConstructorInfo clusterHit,
            FieldInfo itemHeight,
            FieldInfo implied,
            PropertyInfo selectedIndex,
            MethodInfo nativeTextChanged,
            MethodInfo createImpliedObject)
        {
            _hitList = hitList;
            _proxy = proxy;
            _cluster = cluster;
            _weight = weight;
            _region = region;
            _proxyHit = proxyHit;
            _clusterHit = clusterHit;
            _itemHeight = itemHeight;
            _implied = implied;
            _selectedIndex = selectedIndex;
            _nativeTextChanged = nativeTextChanged;
            _createImpliedObject = createImpliedObject;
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

                var proxyHit = FindHitConstructor(hitType, typeof(IGH_ObjectProxy), flags);
                if (proxyHit == null)
                    return null;
                var clusterHit = FindHitConstructor(hitType, typeof(GH_Cluster), flags);

                var itemHeight = dialogType.GetField(
                    "ItemHeight", BindingFlags.Static | BindingFlags.NonPublic);
                if (itemHeight == null || itemHeight.FieldType != typeof(int))
                    return null;

                var nativeTextChanged = dialogType.GetMethod(
                    "txtSearch_TextChanged",
                    flags,
                    null,
                    new[] { typeof(object), typeof(EventArgs) },
                    null);
                var createImpliedObject = dialogType.GetMethod(
                    "CreateImpliedObject",
                    flags,
                    null,
                    new[] { typeof(string) },
                    null);

                return new PopupBridge(
                    hitList,
                    proxy,
                    cluster,
                    weight,
                    region,
                    proxyHit,
                    clusterHit,
                    itemHeight,
                    dialogType.GetField("m_implied", flags),
                    dialogType.GetProperty("SelectedIndex", flags),
                    nativeTextChanged,
                    createImpliedObject);
            }
            catch
            {
                return null;
            }
        }

        private static ConstructorInfo FindHitConstructor(
            Type hitType, Type secondParameterType, BindingFlags flags)
        {
            foreach (var candidate in hitType.GetConstructors(flags))
            {
                var parameters = candidate.GetParameters();
                if (parameters.Length == 2
                    && parameters[0].ParameterType == typeof(double)
                    && parameters[1].ParameterType == secondParameterType)
                    return candidate;
            }
            return null;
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

        /// <summary>Creates a Grasshopper popup hit for an object proxy.</summary>
        public object CreateProxyHit(double weight, IGH_ObjectProxy proxy)
            => _proxyHit.Invoke(new object[] { weight, proxy });

        /// <summary>Creates a Grasshopper popup hit for a cluster, or null if unavailable.</summary>
        public object CreateClusterHit(double weight, GH_Cluster cluster)
        {
            if (_clusterHit == null || cluster == null)
                return null;
            try
            {
                return _clusterHit.Invoke(new object[] { weight, cluster });
            }
            catch
            {
                return null;
            }
        }

        public int ItemHeight => (int)_itemHeight.GetValue(null);

        public bool IsImplied(GH_PopupSearchDialog dialog)
            => _implied != null && _implied.GetValue(dialog) != null;

        /// <summary>Stores or clears the dialog's implied-object field.</summary>
        public void SetImplied(GH_PopupSearchDialog dialog, IGH_DocumentObject implied)
        {
            if (dialog == null || _implied == null)
                return;
            try
            {
                _implied.SetValue(dialog, implied);
            }
            catch
            {
            }
        }

        private EventHandler NativeTextChangedHandler(GH_PopupSearchDialog dialog)
        {
            if (dialog == null || _nativeTextChanged == null)
                return null;
            try
            {
                return (EventHandler)Delegate.CreateDelegate(
                    typeof(EventHandler), dialog, _nativeTextChanged);
            }
            catch
            {
                return null;
            }
        }

        /// <summary>
        /// Detaches Grasshopper's synchronous text-changed handler. Returns false when
        /// the bridge lacks the native handler or implied-object helper.
        /// </summary>
        public bool SuppressNativeTextChanged(GH_PopupSearchDialog dialog, TextBox searchBox)
        {
            if (searchBox == null
                || _createImpliedObject == null
                || _implied == null
                || _implied.IsInitOnly
                || _implied.IsLiteral
                || _clusterHit == null)
                return false;
            var handler = NativeTextChangedHandler(dialog);
            if (handler == null)
                return false;
            try
            {
                searchBox.TextChanged -= handler;
                return true;
            }
            catch
            {
                return false;
            }
        }

        /// <summary>Restores the native text-changed handler when Blendify falls back to stock search.</summary>
        public bool RestoreNativeTextChanged(GH_PopupSearchDialog dialog, TextBox searchBox)
        {
            if (searchBox == null)
                return false;
            var handler = NativeTextChangedHandler(dialog);
            if (handler == null)
                return false;
            try
            {
                searchBox.TextChanged += handler;
                return true;
            }
            catch
            {
                return false;
            }
        }

        /// <summary>
        /// Invokes Grasshopper's implied-object parser without any UI access; returns
        /// null when unavailable or parsing fails.
        /// </summary>
        public IGH_DocumentObject CreateImpliedObject(GH_PopupSearchDialog dialog, string text)
        {
            if (dialog == null || _createImpliedObject == null)
                return null;
            try
            {
                return _createImpliedObject.Invoke(dialog, new object[] { text }) as IGH_DocumentObject;
            }
            catch
            {
                return null;
            }
        }

        public void SelectFirst(GH_PopupSearchDialog dialog)
        {
            if (_selectedIndex != null && _selectedIndex.CanWrite)
                _selectedIndex.SetValue(dialog, 0, null);
        }
    }
}
