using System;
using System.Collections.Generic;
using KKAPI.Utilities;
using UnityEngine;

namespace SPCRSkirt.UI
{
    internal struct DropdownOption
    {
        public string Value;
        public string Label;
        public bool IsSelected;

        public DropdownOption(string value, string label, bool isSelected)
        {
            Value = value ?? string.Empty;
            Label = label ?? string.Empty;
            IsSelected = isSelected;
        }
    }

    /// <summary>
    /// Scrollable IMGUI dropdown rendered in a topmost overlay GUI.Window so it is never clipped
    /// by parent ScrollViews or window bounds, and scales smoothly to 50-100+ groups.
    /// Zero allocation when closed (options are only queried on open).
    /// </summary>
    internal sealed class GuiDropdown
    {
        private const float ItemHeight = 22f;
        private const float PopupPadding = 8f;
        private const float MaxPopupHeight = 240f;

        private string _openKey;
        private Rect _anchorScreenRect;
        private Rect _popupRect;
        private IList<DropdownOption> _cachedOptions;
        private Action<string> _onSelected;
        private Vector2 _scrollPos;
        private bool _openedThisFrame;
        private SpcrSkirtTheme _activeTheme;
        private readonly Dictionary<string, Rect> _lastLocalRects = new Dictionary<string, Rect>(StringComparer.Ordinal);

        public bool IsOpen => !string.IsNullOrEmpty(_openKey) && _cachedOptions != null;
        public Rect PopupRect => _popupRect;

        public void Close()
        {
            _openKey = null;
            _cachedOptions = null;
            _onSelected = null;
            _openedThisFrame = false;
            _popupRect = Rect.zero;
        }

        public bool DrawButton(
            string key,
            string displayLabel,
            Func<IList<DropdownOption>> getOptions,
            Action<string> onSelected,
            float width,
            GUIStyle buttonStyle)
        {
            Event preEv = Event.current;
            Vector2 preMouse = preEv != null ? preEv.mousePosition : Vector2.zero;

            string text = string.IsNullOrEmpty(displayLabel) ? "--" : displayLabel;
            string caption = text + " ▾";

            bool clicked = width > 0f
                ? GUILayout.Button(caption, buttonStyle, GUILayout.Width(width))
                : GUILayout.Button(caption, buttonStyle, GUILayout.MinWidth(40f), GUILayout.ExpandWidth(true));

            Rect localRect = GUILayoutUtility.GetLastRect();
            if (preEv != null && preEv.type == EventType.Repaint && localRect.width > 2f && localRect.height > 2f)
            {
                _lastLocalRects[key] = localRect;
            }

            if (clicked)
            {
                if (string.Equals(_openKey, key, StringComparison.Ordinal))
                {
                    Close();
                }
                else
                {
                    Rect anchorLocal;
                    if (!_lastLocalRects.TryGetValue(key, out anchorLocal) || anchorLocal.width <= 2f)
                    {
                        anchorLocal = localRect;
                    }
                    Vector2 screenPos;
                    if (preEv != null)
                    {
                        Vector2 screenMouse = new Vector2(Input.mousePosition.x, Screen.height - Input.mousePosition.y);
                        Vector2 localToScreen = screenMouse - preMouse;
                        screenPos = new Vector2(anchorLocal.x + localToScreen.x, anchorLocal.y + localToScreen.y);
                    }
                    else
                    {
                        screenPos = GUIUtility.GUIToScreenPoint(new Vector2(anchorLocal.x, anchorLocal.y));
                    }
                    _anchorScreenRect = new Rect(screenPos.x, screenPos.y, anchorLocal.width, anchorLocal.height);
                    _cachedOptions = getOptions != null ? getOptions() : null;
                    if (_cachedOptions != null && _cachedOptions.Count > 0)
                    {
                        _openKey = key;
                        _onSelected = onSelected;
                        _scrollPos = Vector2.zero;
                        _openedThisFrame = true;
                    }
                    else
                    {
                        Close();
                    }
                }
                return true;
            }

            return false;
        }

        public void DrawOverlay(int overlayWindowId, SpcrSkirtTheme theme)
        {
            if (!IsOpen || theme == null) return;

            Event ev = Event.current;
            if (ev.type == EventType.KeyDown && ev.keyCode == KeyCode.Escape)
            {
                Close();
                ev.Use();
                return;
            }

            int count = _cachedOptions.Count;
            float popupW = Mathf.Max(_anchorScreenRect.width, 150f);
            float contentH = count * ItemHeight + PopupPadding;
            float popupH = Mathf.Min(contentH, MaxPopupHeight);

            float x = Mathf.Clamp(_anchorScreenRect.x, 8f, Mathf.Max(8f, Screen.width - popupW - 8f));
            float y = _anchorScreenRect.yMax + 2f;
            if (y + popupH > Screen.height - 8f)
            {
                float aboveY = _anchorScreenRect.y - popupH - 2f;
                y = aboveY >= 8f ? aboveY : Mathf.Clamp(Screen.height - popupH - 8f, 8f, Screen.height - 8f);
            }

            _popupRect = new Rect(x, y, popupW, popupH);

            if (ev.type == EventType.MouseDown && !_openedThisFrame)
            {
                if (!_popupRect.Contains(ev.mousePosition) && !_anchorScreenRect.Contains(ev.mousePosition))
                {
                    Close();
                    return;
                }
            }
            else if (ev.type == EventType.ScrollWheel && !_openedThisFrame)
            {
                if (!_popupRect.Contains(ev.mousePosition))
                {
                    Close();
                    return;
                }
            }

            if (ev.type == EventType.Repaint)
            {
                _openedThisFrame = false;
            }

            _activeTheme = theme;
            _popupRect = GUI.Window(overlayWindowId, _popupRect, DrawPopupWindow, string.Empty, theme.DropdownPopupStyle);
            GUI.BringWindowToFront(overlayWindowId);
            IMGUIUtils.EatInputInRect(_popupRect);
        }

        private void DrawPopupWindow(int id)
        {
            bool xuaBlocked = AutoTranslatorGuard.Begin();
            try
            {
                if (_cachedOptions == null || _activeTheme == null) return;

                var pad = _activeTheme.DropdownPopupStyle != null
                    ? _activeTheme.DropdownPopupStyle.padding
                    : new RectOffset(4, 4, 4, 4);

                float padL = pad.left;
                float padR = pad.right;
                float padT = pad.top;
                float padB = pad.bottom;

                Rect viewRect = new Rect(
                    padL,
                    padT,
                    Mathf.Max(40f, _popupRect.width - padL - padR),
                    Mathf.Max(20f, _popupRect.height - padT - padB));

                int count = _cachedOptions.Count;
                float totalContentH = count * ItemHeight;
                bool needsScroll = totalContentH > viewRect.height + 0.5f;
                float scrollbarW = needsScroll ? 14f : 0f;
                float itemW = Mathf.Max(40f, viewRect.width - scrollbarW);

                Rect contentRect = new Rect(0f, 0f, itemW, totalContentH);
                _scrollPos = GUI.BeginScrollView(viewRect, _scrollPos, contentRect, false, needsScroll);

                for (int i = 0; i < count; i++)
                {
                    var opt = _cachedOptions[i];
                    var style = opt.IsSelected ? _activeTheme.DropdownItemSelectedStyle : _activeTheme.DropdownItemStyle;
                    Rect btnRect = new Rect(0f, i * ItemHeight, itemW, ItemHeight - 2f);
                    if (GUI.Button(btnRect, opt.Label, style))
                    {
                        var callback = _onSelected;
                        string selectedVal = opt.Value;
                        Close();
                        callback?.Invoke(selectedVal);
                        break;
                    }
                }

                GUI.EndScrollView();
            }
            finally
            {
                AutoTranslatorGuard.End(xuaBlocked);
            }
        }
    }
}
