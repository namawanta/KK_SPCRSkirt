using System;
using System.Reflection;
using UnityEngine;

namespace SPCRSkirt.UI
{
    /// <summary>
    /// Official XUnity.AutoTranslator IMGUI guard.
    /// Resolves ___XUnityAutoTranslator lazily on the first Begin() call (never in Awake),
    /// caches Action delegates for DisableAutoTranslator / EnableAutoTranslator (zero per-frame GC),
    /// and must ONLY be called inside window callback functions (never outside GUILayout.Window / GUI.Window).
    /// </summary>
    internal static class AutoTranslatorGuard
    {
        private static bool _resolved;
        private static Action _disable;
        private static Action _enable;
        private static int _depth;

        public static bool Begin()
        {
            if (SpcrSkirtPlugin.BlockAutoTranslator != null && !SpcrSkirtPlugin.BlockAutoTranslator.Value)
            {
                return false;
            }

            if (!_resolved)
            {
                ResolveOnce();
            }

            if (_disable == null || _enable == null)
            {
                return false;
            }

            if (_depth == 0)
            {
                try
                {
                    _disable();
                }
                catch
                {
                    return false;
                }
            }

            _depth++;
            return true;
        }

        public static void End(bool active)
        {
            if (!active) return;

            if (_depth > 0)
            {
                _depth--;
            }

            if (_depth == 0 && _enable != null)
            {
                try
                {
                    _enable();
                }
                catch
                {
                    // Never allow guard cleanup to break IMGUI window lifecycle.
                }
            }
        }

        private static void ResolveOnce()
        {
            _resolved = true;

            try
            {
                GameObject go = GameObject.Find("___XUnityAutoTranslator");
                if (go != null)
                {
                    Component[] components = go.GetComponents<Component>();
                    if (components != null)
                    {
                        for (int i = 0; i < components.Length; i++)
                        {
                            if (TryBindTarget(components[i]))
                            {
                                return;
                            }
                        }
                    }
                }
            }
            catch
            {
                // Fall through to type fallback below.
            }

            // Fallback in case HideFlags.HideAndDontSave hides ___XUnityAutoTranslator from GameObject.Find.
            try
            {
                Type pluginType = Type.GetType(
                    "XUnity.AutoTranslator.Plugin.Core.AutoTranslationPlugin, XUnity.AutoTranslator.Plugin.Core",
                    false);
                if (pluginType == null) return;

                const BindingFlags staticFlags = BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic;
                object instance = null;

                FieldInfo currentField = pluginType.GetField("Current", staticFlags);
                if (currentField != null)
                {
                    instance = currentField.GetValue(null);
                }
                else
                {
                    PropertyInfo currentProp = pluginType.GetProperty("Current", staticFlags);
                    if (currentProp != null)
                    {
                        instance = currentProp.GetValue(null, null);
                    }
                }

                TryBindTarget(instance);
            }
            catch
            {
                // AutoTranslator not installed or incompatible; stay disabled permanently.
            }
        }

        private static bool TryBindTarget(object target)
        {
            if (target == null) return false;

            const BindingFlags flags = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;
            Type type = target.GetType();
            MethodInfo disableMethod = type.GetMethod("DisableAutoTranslator", flags, null, Type.EmptyTypes, null);
            MethodInfo enableMethod = type.GetMethod("EnableAutoTranslator", flags, null, Type.EmptyTypes, null);

            if (disableMethod == null || enableMethod == null) return false;
            if (disableMethod.ReturnType != typeof(void) || enableMethod.ReturnType != typeof(void)) return false;

            _disable = (Action)Delegate.CreateDelegate(typeof(Action), target, disableMethod);
            _enable = (Action)Delegate.CreateDelegate(typeof(Action), target, enableMethod);
            return _disable != null && _enable != null;
        }
    }
}
