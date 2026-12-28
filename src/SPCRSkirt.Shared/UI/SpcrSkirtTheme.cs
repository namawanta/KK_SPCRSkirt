using System;
using System.Collections.Generic;
using UnityEngine;

namespace SPCRSkirt.UI
{
    /// <summary>
    /// IMGUI ウィンドウで使う配色・スタイル・テクスチャと、共通の描画部品をまとめたテーマ。
    /// 生成したスキンとテクスチャは自身で所有し、<c>Dispose</c> でまとめて破棄する。
    /// </summary>
    internal sealed class SpcrSkirtTheme : IDisposable
    {
        /// <summary>ライトテーマか。false ならダークテーマ。</summary>
        public bool IsLight { get; private set; }

        /// <summary>ウィンドウの背景色。</summary>
        public Color WindowBg { get; private set; }
        /// <summary>ヘッダーとフッターの背景色。</summary>
        public Color HeaderBg { get; private set; }
        /// <summary>カードの背景色。</summary>
        public Color CardBg { get; private set; }
        /// <summary>カードの枠線の色。</summary>
        public Color CardBorder { get; private set; }
        /// <summary>カード内に置くサブカードの背景色。</summary>
        public Color SubCardBg { get; private set; }
        /// <summary>サブカードの枠線の色。</summary>
        public Color SubCardBorder { get; private set; }
        /// <summary>選択中の項目の背景色。</summary>
        public Color SelectedBg { get; private set; }
        /// <summary>選択中の項目の枠線の色。</summary>
        public Color SelectedBorder { get; private set; }
        /// <summary>主要な操作や ON 状態に使う基調色。</summary>
        public Color Primary { get; private set; }
        /// <summary>基調色のボタンにマウスを重ねたときの色。</summary>
        public Color PrimaryHover { get; private set; }
        /// <summary>基調色の上に載せる文字の色。</summary>
        public Color PrimaryText { get; private set; }
        /// <summary>標準の文字色。</summary>
        public Color TextPrimary { get; private set; }
        /// <summary>補助的な文字の色。</summary>
        public Color TextSecondary { get; private set; }
        /// <summary>控えめに表示する文字の色。</summary>
        public Color TextMuted { get; private set; }
        /// <summary>入力欄の背景色。</summary>
        public Color InputBg { get; private set; }
        /// <summary>入力欄の枠線の色。</summary>
        public Color InputBorder { get; private set; }
        /// <summary>スライダーの溝の色。</summary>
        public Color TrackBg { get; private set; }
        /// <summary>スライダーの値までの塗りの色。</summary>
        public Color TrackFill { get; private set; }
        /// <summary>スライダーのつまみの色。</summary>
        public Color ThumbColor { get; private set; }
        /// <summary>スライダーのつまみの枠線の色。</summary>
        public Color ThumbBorder { get; private set; }
        /// <summary>OFF 状態のトグルスイッチの色。</summary>
        public Color ToggleOffBg { get; private set; }
        /// <summary>削除やミュートなど、注意が必要な要素の背景色。</summary>
        public Color DangerBg { get; private set; }
        /// <summary>注意が必要な要素にマウスを重ねたときの背景色。</summary>
        public Color DangerHover { get; private set; }
        /// <summary>注意が必要な要素の文字色。</summary>
        public Color DangerText { get; private set; }
        /// <summary>注意が必要な要素の枠線の色。</summary>
        public Color DangerBorder { get; private set; }
        /// <summary>警告表示の背景色。</summary>
        public Color WarningBg { get; private set; }
        /// <summary>警告表示の文字色。</summary>
        public Color WarningText { get; private set; }
        /// <summary>警告表示の枠線の色。</summary>
        public Color WarningBorder { get; private set; }
        /// <summary>バッジの背景色。</summary>
        public Color BadgeBg { get; private set; }
        /// <summary>バッジの文字色。</summary>
        public Color BadgeText { get; private set; }
        /// <summary>区切り線の色。</summary>
        public Color Divider { get; private set; }

        /// <summary>元のスキンを複製し、このテーマのスタイルを適用したスキン。</summary>
        public GUISkin Skin { get; private set; }
        /// <summary>ウィンドウ本体のスタイル。タイトル文字は透明にして表示しない。</summary>
        public GUIStyle WindowStyle { get; private set; }
        /// <summary>標準サイズのヘッダーバーのスタイル。</summary>
        public GUIStyle HeaderBarStyle { get; private set; }
        /// <summary>セクションを囲むカードのスタイル。</summary>
        public GUIStyle CardStyle { get; private set; }
        /// <summary>カード内に置くサブカードのスタイル。</summary>
        public GUIStyle SubCardStyle { get; private set; }
        /// <summary>選択されていないスロットカードのスタイル。</summary>
        public GUIStyle SlotNormalStyle { get; private set; }
        /// <summary>選択中のスロットカードのスタイル。</summary>
        public GUIStyle SlotSelectedStyle { get; private set; }
        /// <summary>統計値を表示するタイルのスタイル。</summary>
        public GUIStyle StatTileStyle { get; private set; }
        /// <summary>警告バナーのスタイル。</summary>
        public GUIStyle WarningBannerStyle { get; private set; }
        /// <summary>操作ヒントを表示するバーのスタイル。</summary>
        public GUIStyle HintBarStyle { get; private set; }
        /// <summary>ウィンドウ下部のフッターのスタイル。</summary>
        public GUIStyle FooterStyle { get; private set; }
        /// <summary>タブの並びを囲む枠のスタイル。</summary>
        public GUIStyle TabContainerStyle { get; private set; }
        /// <summary>バッジのスタイル。</summary>
        public GUIStyle BadgeStyle { get; private set; }

        /// <summary>ウィンドウのタイトル文字のスタイル。</summary>
        public GUIStyle AppTitleStyle { get; private set; }
        /// <summary>バージョン表示のスタイル。</summary>
        public GUIStyle VersionStyle { get; private set; }
        /// <summary>セクション見出しのスタイル。</summary>
        public GUIStyle SectionTitleStyle { get; private set; }
        /// <summary>標準ラベルのスタイル。</summary>
        public GUIStyle LabelStyle { get; private set; }
        /// <summary>太字ラベルのスタイル。</summary>
        public GUIStyle BoldLabelStyle { get; private set; }
        /// <summary>収まらない文字を切り取る、太字ラベルのスタイル。</summary>
        public GUIStyle BoldClippedLabelStyle { get; private set; }
        /// <summary>折り返して表示する、太字ラベルのスタイル。</summary>
        public GUIStyle BoldWrappedLabelStyle { get; private set; }
        /// <summary>補助的な説明文のスタイル。折り返して表示する。</summary>
        public GUIStyle MutedLabelStyle { get; private set; }
        /// <summary>小さく控えめな説明文のスタイル。折り返して表示する。</summary>
        public GUIStyle SmallMutedStyle { get; private set; }
        /// <summary>小さく控えめな文字のスタイル。折り返さず、収まらない部分は切り取る。</summary>
        public GUIStyle SmallMutedClippedStyle { get; private set; }
        /// <summary>注意を促す、小さい赤色の文字のスタイル。</summary>
        public GUIStyle SmallDangerStyle { get; private set; }
        /// <summary>統計タイルの項目名のスタイル。</summary>
        public GUIStyle StatLabelStyle { get; private set; }
        /// <summary>統計タイルの値のスタイル。</summary>
        public GUIStyle StatValueStyle { get; private set; }
        /// <summary>スロットカードのタイトルのスタイル。</summary>
        public GUIStyle SlotTitleStyle { get; private set; }

        /// <summary>標準ボタンのスタイル。</summary>
        public GUIStyle ButtonStyle { get; private set; }
        /// <summary>主要な操作に使うボタンのスタイル。</summary>
        public GUIStyle PrimaryButtonStyle { get; private set; }
        /// <summary>削除など、注意が必要な操作に使うボタンのスタイル。</summary>
        public GUIStyle DangerButtonStyle { get; private set; }
        /// <summary>C/P/R や増減操作に使う小型ボタンのスタイル。</summary>
        public GUIStyle MiniButtonStyle { get; private set; }
        /// <summary>ウィンドウを閉じるボタンのスタイル。</summary>
        public GUIStyle CloseButtonStyle { get; private set; }
        /// <summary>選択中のタブのスタイル。</summary>
        public GUIStyle TabActiveStyle { get; private set; }
        /// <summary>選択されていないタブのスタイル。</summary>
        public GUIStyle TabInactiveStyle { get; private set; }
        /// <summary>選択中のセグメントボタンのスタイル。</summary>
        public GUIStyle SegActiveStyle { get; private set; }
        /// <summary>選択されていないセグメントボタンのスタイル。</summary>
        public GUIStyle SegInactiveStyle { get; private set; }
        /// <summary>テキスト入力欄のスタイル。</summary>
        public GUIStyle TextFieldStyle { get; private set; }
        /// <summary>数値入力欄のスタイル。右寄せで表示する。</summary>
        public GUIStyle ValueFieldStyle { get; private set; }
        /// <summary>プリセット名や深さなど、読み取り専用の値を表示する欄のスタイル。</summary>
        public GUIStyle PresetReadoutStyle { get; private set; }

        /// <summary>ドロップダウンを開くボタンのスタイル。</summary>
        public GUIStyle DropdownButtonStyle { get; private set; }
        /// <summary>ドロップダウンの一覧を囲む枠のスタイル。</summary>
        public GUIStyle DropdownPopupStyle { get; private set; }
        /// <summary>ドロップダウンの項目のスタイル。</summary>
        public GUIStyle DropdownItemStyle { get; private set; }
        /// <summary>ドロップダウンで選択中の項目のスタイル。</summary>
        public GUIStyle DropdownItemSelectedStyle { get; private set; }
        /// <summary>有効な部位の切り替えボタンのスタイル。</summary>
        public GUIStyle PartToggleOnStyle { get; private set; }
        /// <summary>無効な部位の切り替えボタンのスタイル。</summary>
        public GUIStyle PartToggleOffStyle { get; private set; }
        /// <summary>ミュート中の部位の切り替えボタンのスタイル。</summary>
        public GUIStyle PartToggleMutedStyle { get; private set; }
        /// <summary>ミュート中のミュートボタンのスタイル。</summary>
        public GUIStyle MuteActiveStyle { get; private set; }
        /// <summary>ミュートしていないミュートボタンのスタイル。</summary>
        public GUIStyle MuteInactiveStyle { get; private set; }
        /// <summary>サブウィンドウを開いている間の、起動ボタンのスタイル。</summary>
        public GUIStyle LauncherActiveStyle { get; private set; }
        /// <summary>アコーディオンの見出しのスタイル。</summary>
        public GUIStyle AccordionHeaderStyle { get; private set; }
        /// <summary>余白を詰めたヘッダーバーのスタイル。</summary>
        public GUIStyle CompactHeaderStyle { get; private set; }
        /// <summary>メインウィンドウ下部のデバッグバーのスタイル。</summary>
        public GUIStyle DebugBarStyle { get; private set; }
        /// <summary>ON 状態を示す小型バッジのスタイル。</summary>
        public GUIStyle OnBadgeStyle { get; private set; }

        private Texture2D _whiteTex;
        private Texture2D _pillTrackTex;
        private Texture2D _pillFillTex;
        private Texture2D _thumbTex;
        private Texture2D _toggleOnTex;
        private Texture2D _toggleOffTex;
        private Texture2D _toggleKnobTex;
        private Texture2D _dotTex;
        private GUIStyle _sliderTrackStyle;
        private GUIStyle _sliderThumbStyle;

        private readonly List<UnityEngine.Object> _ownedObjects = new List<UnityEngine.Object>();

        /// <summary>配色を決め、元のスキンからスタイルとテクスチャを作る。</summary>
        /// <param name="isLight">ライトテーマにするか。</param>
        /// <param name="baseSkin">複製元のスキン。元のスキン自体は変更しない。</param>
        public SpcrSkirtTheme(bool isLight, GUISkin baseSkin)
        {
            IsLight = isLight;
            InitPalette(isLight);
            BuildStyles(baseSkin);
        }

        /// <summary>0xRRGGBB 形式の値とアルファ値から色を作る。</summary>
        private static Color Hex(uint rgb, float alpha = 1f)
        {
            float r = ((rgb >> 16) & 0xFF) / 255f;
            float g = ((rgb >> 8) & 0xFF) / 255f;
            float b = (rgb & 0xFF) / 255f;
            return new Color(r, g, b, alpha);
        }

        /// <summary>ライトテーマまたはダークテーマの配色を設定する。</summary>
        private void InitPalette(bool light)
        {
            if (light)
            {
                WindowBg = Hex(0xECEEF0, 0.98f);
                HeaderBg = Hex(0xFFFFFF, 0.99f);
                CardBg = Hex(0xFFFFFF, 0.99f);
                CardBorder = Hex(0xCBD4DA, 1f);
                SubCardBg = Hex(0xF5F7F9, 1f);
                SubCardBorder = Hex(0xD8E0E5, 1f);
                SelectedBg = Hex(0xE3F4FC, 1f);
                SelectedBorder = Hex(0x00546B, 1f);
                Primary = Hex(0x00546B, 1f);
                PrimaryHover = Hex(0x0D6E8A, 1f);
                PrimaryText = Color.white;
                TextPrimary = Hex(0x181C1E, 1f);
                TextSecondary = Hex(0x3F484D, 1f);
                TextMuted = Hex(0x697378, 1f);
                InputBg = Hex(0xFFFFFF, 1f);
                InputBorder = Hex(0xBFC8CD, 1f);
                TrackBg = Hex(0xD3DCE1, 1f);
                TrackFill = Hex(0x00546B, 1f);
                ThumbColor = Hex(0x00546B, 1f);
                ThumbBorder = Hex(0xFFFFFF, 1f);
                ToggleOffBg = Hex(0xC5CFD5, 1f);
                DangerBg = Hex(0xFFDAD6, 1f);
                DangerHover = Hex(0xF8C5BF, 1f);
                DangerText = Hex(0x93000A, 1f);
                DangerBorder = Hex(0xE5A59E, 1f);
                WarningBg = Hex(0xFFDEC0, 1f);
                WarningText = Hex(0x522D00, 1f);
                WarningBorder = Hex(0xE2B284, 1f);
                BadgeBg = Hex(0xDFF4FF, 1f);
                BadgeText = Hex(0x004154, 1f);
                Divider = Hex(0xD8E0E5, 1f);
            }
            else
            {
                WindowBg = Hex(0x13181C, 0.97f);
                HeaderBg = Hex(0x1A2127, 0.99f);
                CardBg = Hex(0x1B2228, 0.98f);
                CardBorder = Hex(0x2D3944, 1f);
                SubCardBg = Hex(0x222B33, 1f);
                SubCardBorder = Hex(0x32404C, 1f);
                SelectedBg = Hex(0x143342, 1f);
                SelectedBorder = Hex(0x299BB8, 1f);
                Primary = Hex(0x137A97, 1f);
                PrimaryHover = Hex(0x1B93B5, 1f);
                PrimaryText = Color.white;
                TextPrimary = Hex(0xE8EEF2, 1f);
                TextSecondary = Hex(0xB4C2CC, 1f);
                TextMuted = Hex(0x7F92A0, 1f);
                InputBg = Hex(0x101519, 1f);
                InputBorder = Hex(0x374653, 1f);
                TrackBg = Hex(0x2D3944, 1f);
                TrackFill = Hex(0x1A8EB0, 1f);
                ThumbColor = Hex(0x36B7DA, 1f);
                ThumbBorder = Hex(0x0E161C, 1f);
                ToggleOffBg = Hex(0x394754, 1f);
                DangerBg = Hex(0x462125, 1f);
                DangerHover = Hex(0x5A2A30, 1f);
                DangerText = Hex(0xFFB4AB, 1f);
                DangerBorder = Hex(0x7C3C43, 1f);
                WarningBg = Hex(0x463016, 1f);
                WarningText = Hex(0xFFD9AA, 1f);
                WarningBorder = Hex(0x8A602B, 1f);
                BadgeBg = Hex(0x153B4B, 1f);
                BadgeText = Hex(0x9CE2F5, 1f);
                Divider = Hex(0x2A3640, 1f);
            }
        }

        /// <summary>生成した Unity オブジェクトを、破棄対象として登録する。シーンの保存やアンロードの対象からも外す。</summary>
        private T Track<T>(T obj) where T : UnityEngine.Object
        {
            if (obj != null)
            {
                obj.hideFlags = HideFlags.HideAndDontSave;
                _ownedObjects.Add(obj);
            }
            return obj;
        }

        /// <summary>現在の配色からすべてのテクスチャとスタイルを作り、複製したスキンへ適用する。</summary>
        private void BuildStyles(GUISkin baseSkin)
        {
            Skin = Track(UnityEngine.Object.Instantiate(baseSkin));

            _whiteTex = MakeSolidTex(Color.white);
            _pillTrackTex = MakeRoundedRectTex(16, 4, TrackBg, TrackBg, 0);
            _pillFillTex = MakeRoundedRectTex(16, 4, TrackFill, TrackFill, 0);
            _thumbTex = MakeCircleTex(20, ThumbColor, ThumbBorder, 1.8f);
            _toggleOnTex = MakeRoundedRectTex(32, 10, Primary, Primary, 0);
            _toggleOffTex = MakeRoundedRectTex(32, 10, ToggleOffBg, ToggleOffBg, 0);
            _toggleKnobTex = MakeCircleTex(16, Color.white, new Color(0f, 0f, 0f, 0.12f), 1f);
            _dotTex = MakeCircleTex(14, Color.white, Color.clear, 0f);

            var windowTex = MakeRoundedRectTex(32, 10, WindowBg, CardBorder, 1);
            var headerTex = MakeRoundedRectTex(28, 8, HeaderBg, CardBorder, 1);
            var cardTex = MakeRoundedRectTex(28, 8, CardBg, CardBorder, 1);
            var subCardTex = MakeRoundedRectTex(24, 6, SubCardBg, SubCardBorder, 1);
            var selectedTex = MakeRoundedRectTex(24, 6, SelectedBg, SelectedBorder, 1);
            var warnTex = MakeRoundedRectTex(24, 6, WarningBg, WarningBorder, 1);
            var badgeTex = MakeRoundedRectTex(24, 8, BadgeBg, SelectedBorder, 0);
            var tabBoxTex = MakeRoundedRectTex(24, 6, IsLight ? Hex(0xE2E7EB) : Hex(0x11161A), CardBorder, 1);
            var footerTex = MakeRoundedRectTex(24, 6, HeaderBg, CardBorder, 1);

            var btnNormal = MakeRoundedRectTex(24, 5, IsLight ? Hex(0xFFFFFF) : Hex(0x232D36), InputBorder, 1);
            var btnHover = MakeRoundedRectTex(24, 5, IsLight ? Hex(0xF1F5F8) : Hex(0x2C3843), SelectedBorder, 1);
            var btnActive = MakeRoundedRectTex(24, 5, IsLight ? Hex(0xE4ECF1) : Hex(0x1C252C), Primary, 1);

            var primNormal = MakeRoundedRectTex(24, 5, Primary, Primary, 1);
            var primHover = MakeRoundedRectTex(24, 5, PrimaryHover, PrimaryHover, 1);

            var dangerNormal = MakeRoundedRectTex(24, 5, DangerBg, DangerBorder, 1);
            var dangerHover = MakeRoundedRectTex(24, 5, DangerHover, DangerBorder, 1);

            var inputNormal = MakeRoundedRectTex(24, 5, InputBg, InputBorder, 1);
            var inputFocused = MakeRoundedRectTex(24, 5, InputBg, Primary, 1);

            var tabActiveTex = MakeRoundedRectTex(24, 5, IsLight ? Hex(0xFFFFFF) : Hex(0x222D36), CardBorder, 1);
            var tabInactiveTex = MakeSolidTex(Color.clear);

            var scrollTrackTex = MakeRoundedRectTex(16, 4, IsLight ? Hex(0xE2E7EC) : Hex(0x182026), Color.clear, 0);
            var scrollThumbTex = MakeRoundedRectTex(16, 4, IsLight ? Hex(0xB6C1C8) : Hex(0x3B4A57), Color.clear, 0);
            var scrollThumbHover = MakeRoundedRectTex(16, 4, IsLight ? Hex(0x95A4AE) : Hex(0x4D6172), Color.clear, 0);

            WindowStyle = new GUIStyle(Skin.window)
            {
                border = new RectOffset(11, 11, 11, 11),
                padding = new RectOffset(10, 10, 8, 10),
                margin = new RectOffset(0, 0, 0, 0),
                contentOffset = Vector2.zero,
                fontSize = 12
            };
            WindowStyle.normal.background = windowTex;
            WindowStyle.onNormal.background = windowTex;
            WindowStyle.normal.textColor = Color.clear;
            WindowStyle.onNormal.textColor = Color.clear;

            HeaderBarStyle = MakeBoxStyle(headerTex, 9, new RectOffset(10, 10, 6, 6), new RectOffset(0, 0, 0, 6));
            CardStyle = MakeBoxStyle(cardTex, 9, new RectOffset(10, 10, 8, 8), new RectOffset(0, 0, 0, 6));
            SubCardStyle = MakeBoxStyle(subCardTex, 7, new RectOffset(8, 8, 6, 6), new RectOffset(0, 0, 3, 3));
            SlotNormalStyle = MakeBoxStyle(subCardTex, 7, new RectOffset(8, 8, 6, 6), new RectOffset(0, 0, 2, 3));
            SlotSelectedStyle = MakeBoxStyle(selectedTex, 7, new RectOffset(8, 8, 6, 6), new RectOffset(0, 0, 2, 3));
            StatTileStyle = MakeBoxStyle(subCardTex, 7, new RectOffset(8, 8, 5, 5), new RectOffset(2, 2, 2, 2));
            WarningBannerStyle = MakeBoxStyle(warnTex, 7, new RectOffset(8, 8, 4, 4), new RectOffset(0, 0, 2, 2));
            WarningBannerStyle.normal.textColor = WarningText;
            WarningBannerStyle.fontStyle = FontStyle.Bold;
            WarningBannerStyle.fontSize = 11;
            WarningBannerStyle.alignment = TextAnchor.MiddleCenter;
            WarningBannerStyle.wordWrap = true;

            HintBarStyle = MakeBoxStyle(subCardTex, 7, new RectOffset(8, 8, 4, 4), new RectOffset(0, 0, 4, 4));
            HintBarStyle.normal.textColor = TextMuted;
            HintBarStyle.fontSize = 11;
            HintBarStyle.wordWrap = true;

            FooterStyle = MakeBoxStyle(footerTex, 7, new RectOffset(8, 8, 4, 4), new RectOffset(0, 0, 4, 0));
            TabContainerStyle = MakeBoxStyle(tabBoxTex, 7, new RectOffset(3, 3, 3, 3), new RectOffset(0, 0, 2, 2));

            BadgeStyle = MakeBoxStyle(badgeTex, 9, new RectOffset(8, 8, 2, 2), new RectOffset(2, 2, 1, 1));
            BadgeStyle.normal.textColor = BadgeText;
            BadgeStyle.fontSize = 11;
            BadgeStyle.fontStyle = FontStyle.Bold;
            BadgeStyle.alignment = TextAnchor.MiddleCenter;
            BadgeStyle.clipping = TextClipping.Clip;
            BadgeStyle.wordWrap = false;

            LabelStyle = new GUIStyle(Skin.label)
            {
                fontSize = 12,
                alignment = TextAnchor.MiddleLeft,
                wordWrap = false,
                clipping = TextClipping.Clip,
                padding = new RectOffset(2, 2, 1, 1),
                margin = new RectOffset(0, 0, 1, 1)
            };
            LabelStyle.normal.textColor = TextPrimary;

            BoldLabelStyle = new GUIStyle(LabelStyle) { fontStyle = FontStyle.Bold };
            BoldClippedLabelStyle = new GUIStyle(BoldLabelStyle)
            {
                clipping = TextClipping.Clip,
                wordWrap = false
            };
            BoldWrappedLabelStyle = new GUIStyle(BoldLabelStyle)
            {
                wordWrap = true,
                alignment = TextAnchor.UpperLeft,
                clipping = TextClipping.Clip
            };
            AppTitleStyle = new GUIStyle(LabelStyle) { fontSize = 14, fontStyle = FontStyle.Bold };
            VersionStyle = new GUIStyle(LabelStyle) { fontSize = 11 };
            VersionStyle.normal.textColor = TextMuted;

            SectionTitleStyle = new GUIStyle(LabelStyle) { fontSize = 12, fontStyle = FontStyle.Bold };
            SectionTitleStyle.normal.textColor = TextPrimary;

            MutedLabelStyle = new GUIStyle(LabelStyle) { fontSize = 11, wordWrap = true };
            MutedLabelStyle.normal.textColor = TextSecondary;

            SmallMutedStyle = new GUIStyle(LabelStyle) { fontSize = 10, wordWrap = true };
            SmallMutedStyle.normal.textColor = TextMuted;

            SmallMutedClippedStyle = new GUIStyle(SmallMutedStyle)
            {
                wordWrap = false,
                clipping = TextClipping.Clip
            };

            SmallDangerStyle = new GUIStyle(SmallMutedStyle);
            SmallDangerStyle.normal.textColor = IsLight ? Hex(0xC62828, 1f) : Hex(0xFF7B72, 1f);

            StatLabelStyle = new GUIStyle(LabelStyle) { fontSize = 10, padding = new RectOffset(0, 0, 0, 0), margin = new RectOffset(0, 0, 0, 0) };
            StatLabelStyle.normal.textColor = TextMuted;

            StatValueStyle = new GUIStyle(LabelStyle) { fontSize = 12, fontStyle = FontStyle.Bold, padding = new RectOffset(0, 0, 0, 0), margin = new RectOffset(0, 0, 0, 0) };
            StatValueStyle.normal.textColor = TextPrimary;

            SlotTitleStyle = new GUIStyle(LabelStyle)
            {
                fontSize = 12,
                fontStyle = FontStyle.Bold,
                clipping = TextClipping.Clip,
                wordWrap = false
            };
            SlotTitleStyle.normal.textColor = TextPrimary;
            SlotTitleStyle.hover.textColor = Primary;

            ButtonStyle = MakeButtonStyle(btnNormal, btnHover, btnActive, TextPrimary, 12, FontStyle.Normal, new RectOffset(8, 8, 4, 4));
            PrimaryButtonStyle = MakeButtonStyle(primNormal, primHover, primNormal, PrimaryText, 12, FontStyle.Bold, new RectOffset(10, 10, 4, 4));
            DangerButtonStyle = MakeButtonStyle(dangerNormal, dangerHover, dangerNormal, DangerText, 11, FontStyle.Bold, new RectOffset(8, 8, 4, 4));
            MiniButtonStyle = MakeButtonStyle(btnNormal, btnHover, btnActive, TextSecondary, 10, FontStyle.Bold, new RectOffset(2, 2, 2, 2));
            MiniButtonStyle.margin = new RectOffset(1, 1, 2, 2);

            CloseButtonStyle = MakeButtonStyle(btnNormal, dangerHover, dangerNormal, TextSecondary, 11, FontStyle.Bold, new RectOffset(2, 2, 2, 2));
            CloseButtonStyle.hover.textColor = DangerText;

            TabActiveStyle = MakeButtonStyle(tabActiveTex, tabActiveTex, tabActiveTex, TextPrimary, 12, FontStyle.Bold, new RectOffset(12, 12, 4, 4));
            TabInactiveStyle = MakeButtonStyle(tabInactiveTex, btnHover, tabActiveTex, TextSecondary, 12, FontStyle.Normal, new RectOffset(12, 12, 4, 4));

            SegActiveStyle = MakeButtonStyle(primNormal, primHover, primNormal, PrimaryText, 11, FontStyle.Bold, new RectOffset(6, 6, 3, 3));
            SegActiveStyle.margin = new RectOffset(1, 1, 1, 1);
            SegInactiveStyle = MakeButtonStyle(btnNormal, btnHover, btnActive, TextSecondary, 11, FontStyle.Normal, new RectOffset(6, 6, 3, 3));
            SegInactiveStyle.margin = new RectOffset(1, 1, 1, 1);

            TextFieldStyle = new GUIStyle(Skin.textField)
            {
                border = new RectOffset(6, 6, 6, 6),
                padding = new RectOffset(6, 6, 4, 4),
                margin = new RectOffset(2, 2, 2, 2),
                fontSize = 11,
                alignment = TextAnchor.MiddleLeft,
                clipping = TextClipping.Clip,
                wordWrap = false
            };
            TextFieldStyle.normal.background = inputNormal;
            TextFieldStyle.hover.background = inputNormal;
            TextFieldStyle.focused.background = inputFocused;
            TextFieldStyle.normal.textColor = TextPrimary;
            TextFieldStyle.hover.textColor = TextPrimary;
            TextFieldStyle.focused.textColor = TextPrimary;

            ValueFieldStyle = new GUIStyle(TextFieldStyle)
            {
                alignment = TextAnchor.MiddleRight,
                padding = new RectOffset(4, 6, 3, 3)
            };

            PresetReadoutStyle = MakeBoxStyle(inputNormal, 6, new RectOffset(6, 6, 4, 4), new RectOffset(2, 2, 2, 2));
            PresetReadoutStyle.normal.textColor = TextPrimary;
            PresetReadoutStyle.alignment = TextAnchor.MiddleCenter;
            PresetReadoutStyle.fontSize = 11;
            PresetReadoutStyle.clipping = TextClipping.Clip;
            PresetReadoutStyle.wordWrap = false;

            var popupTex = MakeRoundedRectTex(24, 6, CardBg, SelectedBorder, 1);
            var dropItemNormal = MakeSolidTex(Color.clear);
            var dropItemHover = MakeRoundedRectTex(16, 4, IsLight ? Hex(0xE8F1F6) : Hex(0x283642), Color.clear, 0);
            var dropItemSel = MakeRoundedRectTex(16, 4, Primary, Primary, 0);

            DropdownButtonStyle = MakeButtonStyle(inputNormal, btnHover, inputFocused, TextPrimary, 11, FontStyle.Normal, new RectOffset(6, 6, 3, 3));
            DropdownButtonStyle.alignment = TextAnchor.MiddleLeft;
            DropdownButtonStyle.clipping = TextClipping.Clip;
            DropdownButtonStyle.wordWrap = false;

            DropdownPopupStyle = new GUIStyle(Skin.window)
            {
                border = new RectOffset(7, 7, 7, 7),
                padding = new RectOffset(4, 4, 4, 4),
                margin = new RectOffset(0, 0, 0, 0),
                contentOffset = Vector2.zero
            };
            DropdownPopupStyle.normal.background = popupTex;
            DropdownPopupStyle.onNormal.background = popupTex;
            DropdownPopupStyle.normal.textColor = Color.clear;
            DropdownPopupStyle.onNormal.textColor = Color.clear;

            DropdownItemStyle = MakeButtonStyle(dropItemNormal, dropItemHover, dropItemHover, TextPrimary, 11, FontStyle.Normal, new RectOffset(6, 6, 2, 2));
            DropdownItemStyle.alignment = TextAnchor.MiddleLeft;
            DropdownItemStyle.margin = new RectOffset(0, 0, 1, 1);
            DropdownItemStyle.clipping = TextClipping.Clip;
            DropdownItemStyle.wordWrap = false;

            DropdownItemSelectedStyle = MakeButtonStyle(dropItemSel, primHover, dropItemSel, PrimaryText, 11, FontStyle.Bold, new RectOffset(6, 6, 2, 2));
            DropdownItemSelectedStyle.alignment = TextAnchor.MiddleLeft;
            DropdownItemSelectedStyle.margin = new RectOffset(0, 0, 1, 1);
            DropdownItemSelectedStyle.clipping = TextClipping.Clip;
            DropdownItemSelectedStyle.wordWrap = false;

            var partMutedNormal = MakeRoundedRectTex(24, 5, DangerBg, DangerBorder, 1);
            var partMutedHover = MakeRoundedRectTex(24, 5, DangerHover, DangerBorder, 1);

            PartToggleOnStyle = MakeButtonStyle(primNormal, primHover, primNormal, PrimaryText, 10, FontStyle.Bold, new RectOffset(4, 4, 3, 3));
            PartToggleOnStyle.margin = new RectOffset(1, 1, 1, 1);
            PartToggleOnStyle.clipping = TextClipping.Clip;
            PartToggleOnStyle.wordWrap = false;

            PartToggleOffStyle = MakeButtonStyle(btnNormal, btnHover, btnActive, TextSecondary, 10, FontStyle.Normal, new RectOffset(4, 4, 3, 3));
            PartToggleOffStyle.margin = new RectOffset(1, 1, 1, 1);
            PartToggleOffStyle.clipping = TextClipping.Clip;
            PartToggleOffStyle.wordWrap = false;

            PartToggleMutedStyle = MakeButtonStyle(partMutedNormal, partMutedHover, partMutedNormal, DangerText, 10, FontStyle.Normal, new RectOffset(4, 4, 3, 3));
            PartToggleMutedStyle.margin = new RectOffset(1, 1, 1, 1);
            PartToggleMutedStyle.clipping = TextClipping.Clip;
            PartToggleMutedStyle.wordWrap = false;

            var muteRedNormal = MakeRoundedRectTex(24, 5, IsLight ? Hex(0xC62828) : Hex(0xB71C1C), DangerBorder, 1);
            var muteRedHover = MakeRoundedRectTex(24, 5, IsLight ? Hex(0xD32F2F) : Hex(0xD32F2F), DangerBorder, 1);
            MuteActiveStyle = MakeButtonStyle(muteRedNormal, muteRedHover, muteRedNormal, Color.white, 10, FontStyle.Bold, new RectOffset(5, 5, 2, 2));
            MuteActiveStyle.margin = new RectOffset(1, 1, 1, 1);

            MuteInactiveStyle = MakeButtonStyle(btnNormal, btnHover, btnActive, TextMuted, 10, FontStyle.Normal, new RectOffset(5, 5, 2, 2));
            MuteInactiveStyle.margin = new RectOffset(1, 1, 1, 1);

            var launcherActiveTex = MakeRoundedRectTex(24, 5, SelectedBg, SelectedBorder, 1);
            LauncherActiveStyle = MakeButtonStyle(launcherActiveTex, primHover, launcherActiveTex, IsLight ? Primary : BadgeText, 11, FontStyle.Bold, new RectOffset(8, 8, 4, 4));

            AccordionHeaderStyle = MakeButtonStyle(dropItemNormal, dropItemHover, dropItemHover, TextPrimary, 11, FontStyle.Bold, new RectOffset(4, 4, 2, 2));
            AccordionHeaderStyle.alignment = TextAnchor.MiddleLeft;
            AccordionHeaderStyle.margin = new RectOffset(0, 0, 0, 0);

            CompactHeaderStyle = MakeBoxStyle(headerTex, 9, new RectOffset(8, 8, 4, 4), new RectOffset(0, 0, 0, 4));
            DebugBarStyle = MakeBoxStyle(subCardTex, 7, new RectOffset(8, 8, 4, 4), new RectOffset(0, 0, 4, 2));

            var onBadgeTex = MakeRoundedRectTex(16, 6, Primary, Primary, 0);
            OnBadgeStyle = MakeBoxStyle(onBadgeTex, 6, new RectOffset(5, 5, 1, 1), new RectOffset(2, 2, 1, 1));
            OnBadgeStyle.normal.textColor = PrimaryText;
            OnBadgeStyle.fontSize = 9;
            OnBadgeStyle.fontStyle = FontStyle.Bold;
            OnBadgeStyle.alignment = TextAnchor.MiddleCenter;

            _sliderTrackStyle = new GUIStyle
            {
                fixedHeight = 20f,
                stretchWidth = true,
                border = new RectOffset(0, 0, 0, 0),
                padding = new RectOffset(0, 0, 0, 0),
                margin = new RectOffset(2, 2, 0, 0)
            };
            _sliderThumbStyle = new GUIStyle
            {
                fixedWidth = 12f,
                fixedHeight = 20f,
                border = new RectOffset(0, 0, 0, 0),
                padding = new RectOffset(0, 0, 0, 0),
                margin = new RectOffset(0, 0, 0, 0)
            };

            // 統一した既定スタイルを Skin へ適用する
            Skin.window = WindowStyle;
            Skin.label = LabelStyle;
            Skin.button = ButtonStyle;
            Skin.textField = TextFieldStyle;
            Skin.box = SubCardStyle;
            Skin.settings.cursorColor = TextPrimary;
            Skin.settings.selectionColor = new Color(Primary.r, Primary.g, Primary.b, 0.35f);

            Skin.verticalScrollbar = new GUIStyle(Skin.verticalScrollbar)
            {
                fixedWidth = 10f,
                border = new RectOffset(4, 4, 4, 4),
                margin = new RectOffset(2, 0, 2, 2)
            };
            Skin.verticalScrollbar.normal.background = scrollTrackTex;

            Skin.verticalScrollbarThumb = new GUIStyle(Skin.verticalScrollbarThumb)
            {
                fixedWidth = 10f,
                border = new RectOffset(4, 4, 4, 4)
            };
            Skin.verticalScrollbarThumb.normal.background = scrollThumbTex;
            Skin.verticalScrollbarThumb.hover.background = scrollThumbHover;
            Skin.verticalScrollbarThumb.active.background = scrollThumbHover;
            Skin.verticalScrollbarUpButton = GUIStyle.none;
            Skin.verticalScrollbarDownButton = GUIStyle.none;
        }

        /// <summary>背景画像付きの枠スタイルを作る。</summary>
        private static GUIStyle MakeBoxStyle(Texture2D bg, int borderPx, RectOffset padding, RectOffset margin)
        {
            var s = new GUIStyle
            {
                border = new RectOffset(borderPx, borderPx, borderPx, borderPx),
                padding = padding,
                margin = margin,
                stretchWidth = true
            };
            s.normal.background = bg;
            return s;
        }

        /// <summary>通常・ホバー・押下の背景画像を持つボタンスタイルを作る。</summary>
        private static GUIStyle MakeButtonStyle(
            Texture2D normal,
            Texture2D hover,
            Texture2D active,
            Color textColor,
            int fontSize,
            FontStyle fontStyle,
            RectOffset padding)
        {
            var s = new GUIStyle
            {
                border = new RectOffset(6, 6, 6, 6),
                padding = padding,
                margin = new RectOffset(2, 2, 2, 2),
                fontSize = fontSize,
                fontStyle = fontStyle,
                alignment = TextAnchor.MiddleCenter
            };
            s.normal.background = normal;
            s.hover.background = hover;
            s.active.background = active;
            s.normal.textColor = textColor;
            s.hover.textColor = textColor;
            s.active.textColor = textColor;
            return s;
        }

        /// <summary>ラベル付きのトグルスイッチを描画する。</summary>
        /// <param name="compact">true ならラベルを太字にし、幅を広げずスイッチのすぐ左に置く。</param>
        /// <returns>操作後の値。</returns>
        public bool DrawToggleSwitch(string label, bool value, bool compact = false)
        {
            GUILayout.BeginHorizontal();
            if (!string.IsNullOrEmpty(label))
            {
                if (compact)
                {
                    GUILayout.Label(label, BoldLabelStyle, GUILayout.ExpandWidth(false));
                    GUILayout.Space(6f);
                }
                else
                {
                    GUILayout.Label(label, LabelStyle, GUILayout.ExpandWidth(true));
                }
            }

            Rect swRect = GUILayoutUtility.GetRect(34f, 18f, GUILayout.Width(34f), GUILayout.Height(18f));
            bool next = DrawPillSwitchAt(swRect, value);
            GUILayout.EndHorizontal();
            return next;
        }

        /// <summary>指定した位置にトグルスイッチを描画し、左クリックで値を反転する。</summary>
        /// <returns>操作後の値。</returns>
        public bool DrawPillSwitchAt(Rect rect, bool value)
        {
            Event ev = Event.current;
            if (ev.type == EventType.MouseDown && ev.button == 0 && rect.Contains(ev.mousePosition))
            {
                value = !value;
                GUI.changed = true;
                ev.Use();
            }

            if (ev.type == EventType.Repaint)
            {
                GUI.DrawTexture(rect, value ? _toggleOnTex : _toggleOffTex, ScaleMode.StretchToFill);
                float knobSize = rect.height - 4f;
                float knobX = value ? (rect.xMax - knobSize - 2f) : (rect.x + 2f);
                var knobRect = new Rect(knobX, rect.y + 2f, knobSize, knobSize);
                GUI.DrawTexture(knobRect, _toggleKnobTex, ScaleMode.ScaleToFit);
            }

            return value;
        }

        /// <summary>自動レイアウトの横スライダーを描画する。操作は Unity 標準のスライダーに任せ、見た目だけを重ねて描く。</summary>
        /// <param name="value">現在の値。範囲外の値は、範囲内に収めて表示する。</param>
        /// <param name="rect">スライダーの表示領域。</param>
        /// <param name="interacted">操作によって値が変わったか。</param>
        /// <returns>操作後の値。範囲内に収まる。</returns>
        public float DrawLayoutSlider(float value, float min, float max, out Rect rect, out bool interacted)
        {
            float range = max - min;
            float clamped = range > 1e-6f ? Mathf.Clamp(value, min, max) : min;

            // クリック・ドラッグ・長押しが標準の IMGUI と同じ動作になるよう、Unity 標準の GUILayout.HorizontalSlider を使う。
            // GUI.FocusControl(null) はドラッグ中の hotControl を中断させるため、ここでは呼び出さない。
            float next = GUILayout.HorizontalSlider(
                clamped,
                min,
                max,
                _sliderTrackStyle,
                _sliderThumbStyle,
                GUILayout.MinWidth(60f),
                GUILayout.ExpandWidth(true),
                GUILayout.Height(20f));
            rect = GUILayoutUtility.GetLastRect();
            interacted = Mathf.Abs(next - clamped) > 1e-6f;
            if (interacted && GUIUtility.keyboardControl != 0)
            {
                GUIUtility.keyboardControl = 0;
            }

            if (Event.current.type == EventType.Repaint)
            {
                float t = range > 1e-6f ? Mathf.Clamp01((next - min) / range) : 0f;
                float pad = 6f;
                float trackLeft = rect.x + pad;
                float trackWidth = Mathf.Max(4f, rect.width - pad * 2f);
                float centerY = rect.y + rect.height * 0.5f;

                float trackH = 4f;
                var trackRect = new Rect(trackLeft, centerY - trackH * 0.5f, trackWidth, trackH);
                GUI.DrawTexture(trackRect, _pillTrackTex, ScaleMode.StretchToFill);

                float fillW = trackWidth * t;
                if (fillW > 1f)
                {
                    var fillRect = new Rect(trackLeft, centerY - trackH * 0.5f, fillW, trackH);
                    GUI.DrawTexture(fillRect, _pillFillTex, ScaleMode.StretchToFill);
                }

                float thumbSize = 12f;
                float thumbX = trackLeft + fillW - thumbSize * 0.5f;
                var thumbRect = new Rect(thumbX, centerY - thumbSize * 0.5f, thumbSize, thumbSize);
                GUI.DrawTexture(thumbRect, _thumbTex, ScaleMode.ScaleToFit);
            }

            return next;
        }

        /// <summary>色見本の丸を描画する。</summary>
        /// <param name="size">丸の直径（ピクセル）。</param>
        /// <param name="withBorder">true なら丸の外側に 1px の縁を付ける。</param>
        public void DrawColorDot(Color color, float size = 8f, bool withBorder = false)
        {
            Rect r = GUILayoutUtility.GetRect(size + (withBorder ? 2f : 0f), size + 6f, GUILayout.Width(size + (withBorder ? 2f : 0f)), GUILayout.Height(size + 6f));
            if (Event.current.type == EventType.Repaint)
            {
                Color prev = GUI.color;
                float top = r.y + (r.height - size) * 0.5f;
                if (withBorder)
                {
                    GUI.color = CardBorder;
                    GUI.DrawTexture(new Rect(r.x, top - 1f, size + 2f, size + 2f), _dotTex);
                    GUI.color = color;
                    GUI.DrawTexture(new Rect(r.x + 1f, top, size, size), _dotTex);
                }
                else
                {
                    GUI.color = color;
                    GUI.DrawTexture(new Rect(r.x, top, size, size), _dotTex);
                }
                GUI.color = prev;
            }
        }

        /// <summary>始点と終点の値を結ぶ、直線的なカーブのプレビューを描画する。</summary>
        public void DrawCurvePreview(Rect rect, float startVal, float endVal, float min, float max)
        {
            if (Event.current.type != EventType.Repaint) return;

            float range = Mathf.Max(1e-5f, max - min);
            float t0 = Mathf.Clamp01((startVal - min) / range);
            float t1 = Mathf.Clamp01((endVal - min) / range);

            float x0 = rect.x + 4f;
            float x1 = rect.xMax - 4f;
            float y0 = Mathf.Lerp(rect.yMax - 3f, rect.y + 3f, t0);
            float y1 = Mathf.Lerp(rect.yMax - 3f, rect.y + 3f, t1);

            Color prev = GUI.color;
            // 控えめな基準線
            GUI.color = Divider;
            GUI.DrawTexture(new Rect(x0, rect.yMax - 2f, x1 - x0, 1f), _whiteTex);

            // 点を並べて描く線
            GUI.color = TrackFill;
            const int steps = 12;
            for (int i = 0; i <= steps; i++)
            {
                float u = i / (float)steps;
                float px = Mathf.Lerp(x0, x1, u);
                float py = Mathf.Lerp(y0, y1, u);
                GUI.DrawTexture(new Rect(px - 1f, py - 1f, 2f, 2f), _whiteTex);
            }

            // 両端の点
            GUI.color = ThumbColor;
            GUI.DrawTexture(new Rect(x0 - 2.5f, y0 - 2.5f, 5f, 5f), _dotTex);
            GUI.DrawTexture(new Rect(x1 - 2.5f, y1 - 2.5f, 5f, 5f), _dotTex);
            GUI.color = prev;
        }

        /// <summary>利用可能な幅いっぱいに、1px の区切り線を描画する。</summary>
        public void DrawDivider()
        {
            Rect r = GUILayoutUtility.GetRect(1f, 1f, GUILayout.ExpandWidth(true), GUILayout.Height(1f));
            if (Event.current.type == EventType.Repaint)
            {
                Color prev = GUI.color;
                GUI.color = Divider;
                GUI.DrawTexture(r, _whiteTex);
                GUI.color = prev;
            }
        }

        /// <summary>ウィンドウの右下隅に、サイズ変更用のつまみを描画する（表示のみ）。</summary>
        public void DrawResizeGrip(Rect windowRect)
        {
            if (Event.current.type != EventType.Repaint) return;

            float xMax = windowRect.width - 5f;
            float yMax = windowRect.height - 5f;
            Color prev = GUI.color;
            GUI.color = IsLight ? new Color(0.28f, 0.36f, 0.42f, 0.72f) : new Color(0.76f, 0.82f, 0.90f, 0.65f);

            for (int i = 0; i < 3; i++)
            {
                float offset = i * 4f + 2f;
                GUI.DrawTexture(new Rect(xMax - offset, yMax - 1.5f, offset, 1.5f), _whiteTex);
                GUI.DrawTexture(new Rect(xMax - 1.5f, yMax - offset, 1.5f, offset), _whiteTex);
            }

            GUI.color = prev;
        }

        /// <summary>単色のテクスチャを作る。</summary>
        private Texture2D MakeSolidTex(Color col)
        {
            var tex = Track(new Texture2D(2, 2, TextureFormat.RGBA32, false));
            tex.wrapMode = TextureWrapMode.Clamp;
            for (int y = 0; y < 2; y++)
                for (int x = 0; x < 2; x++)
                    tex.SetPixel(x, y, col);
            tex.Apply();
            return tex;
        }

        /// <summary>アンチエイリアス付きの角丸矩形テクスチャを作る。</summary>
        /// <param name="borderWidth">枠線の太さ（ピクセル）。0 なら枠線を描かない。</param>
        private Texture2D MakeRoundedRectTex(int size, int radius, Color fill, Color border, int borderWidth)
        {
            var tex = Track(new Texture2D(size, size, TextureFormat.RGBA32, false));
            tex.wrapMode = TextureWrapMode.Clamp;
            tex.filterMode = FilterMode.Bilinear;

            float half = size * 0.5f;
            float r = Mathf.Clamp(radius, 0, size / 2 - 1);
            float bx = half - r - 0.5f;
            float by = half - r - 0.5f;

            for (int y = 0; y < size; y++)
            {
                float py = Mathf.Abs(y + 0.5f - half);
                for (int x = 0; x < size; x++)
                {
                    float px = Mathf.Abs(x + 0.5f - half);
                    float qx = Mathf.Max(px - bx, 0f);
                    float qy = Mathf.Max(py - by, 0f);
                    float dist = Mathf.Sqrt(qx * qx + qy * qy) - r;

                    float outerAlpha = Mathf.Clamp01(0.5f - dist);
                    if (outerAlpha <= 0.001f)
                    {
                        tex.SetPixel(x, y, Color.clear);
                        continue;
                    }

                    Color c;
                    if (borderWidth > 0 && border.a > 0f)
                    {
                        float innerAlpha = Mathf.Clamp01(0.5f - (dist + borderWidth));
                        c = Color.Lerp(border, fill, innerAlpha);
                        c.a *= outerAlpha;
                    }
                    else
                    {
                        c = fill;
                        c.a *= outerAlpha;
                    }
                    tex.SetPixel(x, y, c);
                }
            }

            tex.Apply();
            return tex;
        }

        /// <summary>アンチエイリアス付きの円テクスチャを作る。</summary>
        /// <param name="borderWidth">枠線の太さ（ピクセル）。0 なら枠線を描かない。</param>
        private Texture2D MakeCircleTex(int size, Color fill, Color border, float borderWidth)
        {
            var tex = Track(new Texture2D(size, size, TextureFormat.RGBA32, false));
            tex.wrapMode = TextureWrapMode.Clamp;
            tex.filterMode = FilterMode.Bilinear;

            float center = size * 0.5f;
            float radius = center - 1f;

            for (int y = 0; y < size; y++)
            {
                float dy = (y + 0.5f) - center;
                for (int x = 0; x < size; x++)
                {
                    float dx = (x + 0.5f) - center;
                    float dist = Mathf.Sqrt(dx * dx + dy * dy) - radius;
                    float outerAlpha = Mathf.Clamp01(0.5f - dist);
                    if (outerAlpha <= 0.001f)
                    {
                        tex.SetPixel(x, y, Color.clear);
                        continue;
                    }

                    Color c;
                    if (borderWidth > 0f && border.a > 0f)
                    {
                        float innerAlpha = Mathf.Clamp01(0.5f - (dist + borderWidth));
                        c = Color.Lerp(border, fill, innerAlpha);
                        c.a *= outerAlpha;
                    }
                    else
                    {
                        c = fill;
                        c.a *= outerAlpha;
                    }
                    tex.SetPixel(x, y, c);
                }
            }

            tex.Apply();
            return tex;
        }

        /// <summary>所有するスキンとテクスチャをすべて破棄する。</summary>
        public void Dispose()
        {
            for (int i = 0; i < _ownedObjects.Count; i++)
            {
                if (_ownedObjects[i] != null)
                {
                    UnityEngine.Object.Destroy(_ownedObjects[i]);
                }
            }
            _ownedObjects.Clear();
            Skin = null;
        }
    }
}
