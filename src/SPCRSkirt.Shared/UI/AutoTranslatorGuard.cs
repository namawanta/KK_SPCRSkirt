using System;
using System.Reflection;
using UnityEngine;

namespace SPCRSkirt.UI
{
    /// <summary>
    /// XUnity.AutoTranslator（XUA）の公式な無効化・有効化メソッドを使い、IMGUI の自動翻訳を抑止するガード。
    /// <c>___XUnityAutoTranslator</c> は <c>Awake</c> では探さず、最初の <c>Begin()</c> で遅延解決する。
    /// <c>DisableAutoTranslator</c> / <c>EnableAutoTranslator</c> のデリゲートをキャッシュするため、毎フレームの GC は発生しない。
    /// 必ずウィンドウのコールバック関数内だけで呼び出すこと（<c>GUILayout.Window</c> / <c>GUI.Window</c> の外側では使わない）。
    /// </summary>
    internal static class AutoTranslatorGuard
    {
        private static bool _resolved;
        private static Action _disable;
        private static Action _enable;
        private static int _depth;

        /// <summary>自動翻訳の抑止を開始する。入れ子で呼び出した場合は、最も外側でだけ XUA を無効化する。</summary>
        /// <returns>抑止を開始できたか。対になる <c>End</c> へそのまま渡す。設定で無効な場合や XUA を利用できない場合は false。</returns>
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

        /// <summary>自動翻訳の抑止を終了する。最も外側の終了時に XUA を有効へ戻す。</summary>
        /// <param name="active">対応する <c>Begin</c> の戻り値。false なら何もしない。</param>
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
                    // ガードの後片付けの失敗で、IMGUI ウィンドウのライフサイクルを壊さない
                }
            }
        }

        /// <summary>
        /// XUA のインスタンスを一度だけ探し、無効化・有効化メソッドをデリゲートへ結び付ける。
        /// GameObject から見つからなければ、プラグイン型の静的メンバー <c>Current</c> から取得する。
        /// </summary>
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
                // 失敗した場合は、下の型による取得へ進む
            }

            // HideFlags.HideAndDontSave により ___XUnityAutoTranslator が GameObject.Find で見つからない場合の代替手段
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
                // AutoTranslator が未導入、または互換性がない。以後はガードを無効のままにする
            }
        }

        /// <summary>対象が引数・戻り値なしの無効化・有効化メソッドを両方持つ場合だけ、デリゲートへ結び付ける。</summary>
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
