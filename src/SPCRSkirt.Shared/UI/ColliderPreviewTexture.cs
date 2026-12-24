using System;
using SPCRSkirt.Core;
using UnityEngine;

namespace SPCRSkirt.UI
{
    /// <summary>
    /// 床を含む 23 部位の体コライダーを、T-Pose のワイヤーフレームとして描く表示専用のプレビュー。
    /// （ColliderMask, DisabledParts, IsLightTheme）のいずれかが変わったときだけ <c>Texture2D</c> を描き直す。
    /// </summary>
    internal sealed class ColliderPreviewTexture : IDisposable
    {
        /// <summary>テクスチャの幅（ピクセル）。</summary>
        public const int TexWidth = 184;
        /// <summary>テクスチャの高さ（ピクセル）。</summary>
        public const int TexHeight = 210;

        private static readonly Color32 CanvasBg = new Color32(0x18, 0x1C, 0x1E, 0xFF);
        private static readonly Color32 BorderDark = new Color32(0x2D, 0x39, 0x44, 0xFF);
        private static readonly Color32 BorderLight = new Color32(0x9A, 0xA8, 0xB2, 0xFF);
        private static readonly Color SilhouetteColor = new Color(0.55f, 0.65f, 0.72f, 0.22f);
        private static readonly Color MutedColor = new Color(0.95f, 0.28f, 0.28f, 0.85f);

        private Texture2D _texture;
        private Color32[] _pixels;
        private bool _initialized;
        private BodyColliderPartMask _lastGroupMask;
        private BodyColliderPartMask _lastDisabledParts;
        private bool _lastIsLight;

        /// <summary>指定した状態のプレビューを返す。前回と同じ状態なら、描き直さずに既存のテクスチャを返す。</summary>
        /// <param name="groupMask">グループで有効な部位。</param>
        /// <param name="disabledParts">キャラ全体で無効にした部位。赤色と × 印で示す。</param>
        /// <param name="isLightTheme">ライトテーマか。枠線の色に反映する。</param>
        public Texture2D GetTexture(BodyColliderPartMask groupMask, BodyColliderPartMask disabledParts, bool isLightTheme)
        {
            if (_initialized &&
                _texture != null &&
                _lastGroupMask == groupMask &&
                _lastDisabledParts == disabledParts &&
                _lastIsLight == isLightTheme)
            {
                return _texture;
            }

            EnsureAllocated();
            Redraw(groupMask, disabledParts, isLightTheme);

            _lastGroupMask = groupMask;
            _lastDisabledParts = disabledParts;
            _lastIsLight = isLightTheme;
            _initialized = true;
            return _texture;
        }

        /// <summary>テクスチャとピクセル配列を、未作成の場合だけ確保する。</summary>
        private void EnsureAllocated()
        {
            if (_texture == null)
            {
                _texture = new Texture2D(TexWidth, TexHeight, TextureFormat.RGBA32, false)
                {
                    wrapMode = TextureWrapMode.Clamp,
                    filterMode = FilterMode.Bilinear,
                    hideFlags = HideFlags.HideAndDontSave
                };
            }
            if (_pixels == null)
            {
                _pixels = new Color32[TexWidth * TexHeight];
            }
        }

        /// <summary>背景・人体のガイド線・23 部位をピクセル配列へ描き、テクスチャへ転送する。</summary>
        private void Redraw(BodyColliderPartMask groupMask, BodyColliderPartMask disabledParts, bool isLightTheme)
        {
            // 背景と 1px の枠線を塗る
            Color32 border = isLightTheme ? BorderLight : BorderDark;
            for (int y = 0; y < TexHeight; y++)
            {
                int row = (TexHeight - 1 - y) * TexWidth;
                bool borderY = y == 0 || y == TexHeight - 1;
                for (int x = 0; x < TexWidth; x++)
                {
                    bool isBorder = borderY || x == 0 || x == TexWidth - 1;
                    _pixels[row + x] = isBorder ? border : CanvasBg;
                }
            }

            // 薄い T-Pose の人体ガイド（中心は X = 92）。上から順に背骨・両腕の横線・骨盤の横線・右脚（画面左）・左脚（画面右）
            const float cx = 92f;
            DrawLine(cx, 24f, cx, 108f, SilhouetteColor, 1.0f);       // Spine
            DrawLine(20f, 52f, 164f, 52f, SilhouetteColor, 1.0f);     // Arms T-bar
            DrawLine(cx - 14f, 108f, cx + 14f, 108f, SilhouetteColor, 1.0f); // Pelvis bar
            DrawLine(cx - 14f, 108f, cx - 18f, 188f, SilhouetteColor, 1.0f); // Right leg (viewer left)
            DrawLine(cx + 14f, 108f, cx + 18f, 188f, SilhouetteColor, 1.0f); // Left leg (viewer right)

            // 正面図として体の 22 部位を描く（画面左が R、画面右が L）
            // 前面の部位（Bust）が上に重なるよう、背面と体幹の部位を先に描く
            DrawCapsulePart(BodyColliderPartMask.Chest, groupMask, disabledParts, cx, 55f, cx, 71f, 15f);
            DrawCapsulePart(BodyColliderPartMask.UpperWaist, groupMask, disabledParts, cx, 75f, cx, 84f, 12f);
            DrawCapsulePart(BodyColliderPartMask.Waist, groupMask, disabledParts, cx, 88f, cx, 96f, 13f);
            DrawCapsulePart(BodyColliderPartMask.Pelvis, groupMask, disabledParts, cx, 100f, cx, 110f, 15f);

            // 尻（画面左が R、画面右が L）
            DrawCirclePart(BodyColliderPartMask.ButtR, groupMask, disabledParts, cx - 11f, 110f, 10f);
            DrawCirclePart(BodyColliderPartMask.ButtL, groupMask, disabledParts, cx + 11f, 110f, 10f);

            // 頭と首
            DrawCapsulePart(BodyColliderPartMask.Neck, groupMask, disabledParts, cx, 38f, cx, 46f, 5.5f);
            DrawCirclePart(BodyColliderPartMask.Head, groupMask, disabledParts, cx, 24f, 12.5f);

            // 胸（胸郭の手前に重ねる）
            DrawCirclePart(BodyColliderPartMask.BustR, groupMask, disabledParts, cx - 9f, 64f, 7.5f);
            DrawCirclePart(BodyColliderPartMask.BustL, groupMask, disabledParts, cx + 9f, 64f, 7.5f);

            // 腕（画面左が R、画面右が L）
            DrawCapsulePart(BodyColliderPartMask.ShoulderR, groupMask, disabledParts, cx - 18f, 52f, cx - 28f, 52f, 6.5f);
            DrawCapsulePart(BodyColliderPartMask.ShoulderL, groupMask, disabledParts, cx + 18f, 52f, cx + 28f, 52f, 6.5f);

            DrawCapsulePart(BodyColliderPartMask.UpperArmR, groupMask, disabledParts, cx - 32f, 52f, cx - 49f, 52f, 5.5f);
            DrawCapsulePart(BodyColliderPartMask.UpperArmL, groupMask, disabledParts, cx + 32f, 52f, cx + 49f, 52f, 5.5f);

            DrawCapsulePart(BodyColliderPartMask.ForearmR, groupMask, disabledParts, cx - 53f, 52f, cx - 68f, 52f, 4.8f);
            DrawCapsulePart(BodyColliderPartMask.ForearmL, groupMask, disabledParts, cx + 53f, 52f, cx + 68f, 52f, 4.8f);

            DrawCirclePart(BodyColliderPartMask.HandR, groupMask, disabledParts, cx - 76f, 52f, 5.2f);
            DrawCirclePart(BodyColliderPartMask.HandL, groupMask, disabledParts, cx + 76f, 52f, 5.2f);

            // 脚（画面左が R、画面右が L）
            DrawCapsulePart(BodyColliderPartMask.ThighR, groupMask, disabledParts, cx - 14f, 120f, cx - 16f, 148f, 8.5f);
            DrawCapsulePart(BodyColliderPartMask.ThighL, groupMask, disabledParts, cx + 14f, 120f, cx + 16f, 148f, 8.5f);

            DrawCapsulePart(BodyColliderPartMask.CalfR, groupMask, disabledParts, cx - 16f, 156f, cx - 18f, 184f, 6.2f);
            DrawCapsulePart(BodyColliderPartMask.CalfL, groupMask, disabledParts, cx + 16f, 156f, cx + 18f, 184f, 6.2f);

            // 23 番目の部位: 足元に引く床の水平線
            DrawFloorLine(groupMask, disabledParts, 196f);

            _texture.SetPixels32(_pixels);
            _texture.Apply(false, false);
        }

        /// <summary>床を水平線で描く。無効化中は赤い破線と × 印、有効なら実線と目盛り、グループで未使用なら薄い破線にする。</summary>
        private void DrawFloorLine(BodyColliderPartMask groupMask, BodyColliderPartMask disabledParts, float y)
        {
            bool muted = (disabledParts & BodyColliderPartMask.Floor) != 0;
            bool on = (groupMask & BodyColliderPartMask.Floor) != 0;
            Color baseCol = ColliderWireColors.GetPartColor(BodyColliderPartMask.Floor);

            if (muted)
            {
                DrawDashedHorizontalLine(14f, TexWidth - 14f, y, MutedColor, 1.5f);
                DrawCross(TexWidth * 0.5f, y, 4f, MutedColor);
            }
            else if (on)
            {
                Color lineCol = new Color(baseCol.r, baseCol.g, baseCol.b, 0.95f);
                DrawLine(14f, y, TexWidth - 14f, y, lineCol, 2.0f);
                // 控えめな地面の目盛り線
                Color tickCol = new Color(baseCol.r, baseCol.g, baseCol.b, 0.45f);
                for (float tx = 26f; tx <= TexWidth - 26f; tx += 18f)
                {
                    DrawLine(tx, y + 1f, tx - 4f, y + 6f, tickCol, 1.0f);
                }
            }
            else
            {
                Color dimCol = new Color(baseCol.r, baseCol.g, baseCol.b, 0.18f);
                DrawDashedHorizontalLine(14f, TexWidth - 14f, y, dimCol, 1.0f);
            }
        }

        /// <summary>部位を円で描く。無効化中なら × 印を重ねる。</summary>
        private void DrawCirclePart(BodyColliderPartMask part, BodyColliderPartMask groupMask, BodyColliderPartMask disabledParts, float cx, float cy, float radius)
        {
            ResolvePartColors(part, groupMask, disabledParts, out Color stroke, out Color fill, out bool muted);
            DrawFilledOutlineCircle(cx, cy, radius, stroke, fill);
            if (muted)
            {
                DrawCross(cx, cy, Mathf.Min(radius * 0.55f, 4.5f), MutedColor);
            }
        }

        /// <summary>部位をカプセルで描く。無効化中なら × 印を重ねる。</summary>
        private void DrawCapsulePart(BodyColliderPartMask part, BodyColliderPartMask groupMask, BodyColliderPartMask disabledParts, float x0, float y0, float x1, float y1, float radius)
        {
            ResolvePartColors(part, groupMask, disabledParts, out Color stroke, out Color fill, out bool muted);
            DrawFilledOutlineCapsule(x0, y0, x1, y1, radius, stroke, fill);
            if (muted)
            {
                DrawCross((x0 + x1) * 0.5f, (y0 + y1) * 0.5f, Mathf.Min(radius * 0.6f, 4.5f), MutedColor);
            }
        }

        /// <summary>部位の状態（無効化中・有効・グループで未使用）に応じた線と塗りの色を決める。</summary>
        private static void ResolvePartColors(
            BodyColliderPartMask part,
            BodyColliderPartMask groupMask,
            BodyColliderPartMask disabledParts,
            out Color stroke,
            out Color fill,
            out bool muted)
        {
            muted = (disabledParts & part) != 0;
            bool on = (groupMask & part) != 0;
            Color c = ColliderWireColors.GetPartColor(part);

            if (muted)
            {
                stroke = new Color(MutedColor.r, MutedColor.g, MutedColor.b, 0.72f);
                fill = new Color(MutedColor.r, MutedColor.g, MutedColor.b, 0.14f);
            }
            else if (on)
            {
                stroke = new Color(c.r, c.g, c.b, 0.95f);
                fill = new Color(c.r, c.g, c.b, 0.30f);
            }
            else
            {
                stroke = new Color(c.r, c.g, c.b, 0.18f);
                fill = new Color(c.r, c.g, c.b, 0.05f);
            }
        }

        /// <summary>符号付き距離を使い、輪郭線と塗りのある円を描く。</summary>
        private void DrawFilledOutlineCircle(float cx, float cy, float radius, Color stroke, Color fill)
        {
            int minX = Mathf.Max(1, Mathf.FloorToInt(cx - radius - 2f));
            int maxX = Mathf.Min(TexWidth - 2, Mathf.CeilToInt(cx + radius + 2f));
            int minY = Mathf.Max(1, Mathf.FloorToInt(cy - radius - 2f));
            int maxY = Mathf.Min(TexHeight - 2, Mathf.CeilToInt(cy + radius + 2f));

            const float strokeW = 1.4f;
            for (int y = minY; y <= maxY; y++)
            {
                float dy = (y + 0.5f) - cy;
                for (int x = minX; x <= maxX; x++)
                {
                    float dx = (x + 0.5f) - cx;
                    float sd = Mathf.Sqrt(dx * dx + dy * dy) - radius;
                    BlendSignedDistance(x, y, sd, strokeW, stroke, fill);
                }
            }
        }

        /// <summary>符号付き距離を使い、輪郭線と塗りのあるカプセルを描く。</summary>
        private void DrawFilledOutlineCapsule(float x0, float y0, float x1, float y1, float radius, Color stroke, Color fill)
        {
            int minX = Mathf.Max(1, Mathf.FloorToInt(Mathf.Min(x0, x1) - radius - 2f));
            int maxX = Mathf.Min(TexWidth - 2, Mathf.CeilToInt(Mathf.Max(x0, x1) + radius + 2f));
            int minY = Mathf.Max(1, Mathf.FloorToInt(Mathf.Min(y0, y1) - radius - 2f));
            int maxY = Mathf.Min(TexHeight - 2, Mathf.CeilToInt(Mathf.Max(y0, y1) + radius + 2f));

            float vx = x1 - x0;
            float vy = y1 - y0;
            float lenSq = vx * vx + vy * vy;
            const float strokeW = 1.4f;

            for (int y = minY; y <= maxY; y++)
            {
                float py = y + 0.5f;
                for (int x = minX; x <= maxX; x++)
                {
                    float px = x + 0.5f;
                    float t = lenSq > 1e-4f ? Mathf.Clamp01(((px - x0) * vx + (py - y0) * vy) / lenSq) : 0f;
                    float dx = px - (x0 + vx * t);
                    float dy = py - (y0 + vy * t);
                    float sd = Mathf.Sqrt(dx * dx + dy * dy) - radius;
                    BlendSignedDistance(x, y, sd, strokeW, stroke, fill);
                }
            }
        }

        /// <summary>図形の境界までの符号付き距離から塗りと輪郭線の被覆率を求め、アンチエイリアス付きで合成する。</summary>
        /// <param name="sd">境界までの符号付き距離（ピクセル）。内側が負になる。</param>
        /// <param name="strokeW">輪郭線の太さ（ピクセル）。境界から内側へ取る。</param>
        private void BlendSignedDistance(int x, int y, float sd, float strokeW, Color stroke, Color fill)
        {
            if (sd > 1.0f) return;

            float outerCov = Mathf.Clamp01(0.5f - sd);
            float innerCov = Mathf.Clamp01(0.5f - (sd + strokeW));
            float strokeCov = Mathf.Clamp01(outerCov - innerCov);

            if (innerCov > 0.001f && fill.a > 0.001f)
            {
                BlendPixel(x, y, fill, fill.a * innerCov);
            }
            if (strokeCov > 0.001f && stroke.a > 0.001f)
            {
                BlendPixel(x, y, stroke, stroke.a * strokeCov);
            }
        }

        /// <summary>端が丸い線分を、アンチエイリアス付きで描く。</summary>
        private void DrawLine(float x0, float y0, float x1, float y1, Color col, float thickness)
        {
            float halfW = thickness * 0.5f;
            int minX = Mathf.Max(1, Mathf.FloorToInt(Mathf.Min(x0, x1) - halfW - 1f));
            int maxX = Mathf.Min(TexWidth - 2, Mathf.CeilToInt(Mathf.Max(x0, x1) + halfW + 1f));
            int minY = Mathf.Max(1, Mathf.FloorToInt(Mathf.Min(y0, y1) - halfW - 1f));
            int maxY = Mathf.Min(TexHeight - 2, Mathf.CeilToInt(Mathf.Max(y0, y1) + halfW + 1f));

            float vx = x1 - x0;
            float vy = y1 - y0;
            float lenSq = vx * vx + vy * vy;

            for (int y = minY; y <= maxY; y++)
            {
                float py = y + 0.5f;
                for (int x = minX; x <= maxX; x++)
                {
                    float px = x + 0.5f;
                    float t = lenSq > 1e-4f ? Mathf.Clamp01(((px - x0) * vx + (py - y0) * vy) / lenSq) : 0f;
                    float dx = px - (x0 + vx * t);
                    float dy = py - (y0 + vy * t);
                    float dist = Mathf.Sqrt(dx * dx + dy * dy) - halfW;
                    float cov = Mathf.Clamp01(0.5f - dist);
                    if (cov > 0.001f)
                    {
                        BlendPixel(x, y, col, col.a * cov);
                    }
                }
            }
        }

        /// <summary>水平な破線を描く。</summary>
        private void DrawDashedHorizontalLine(float x0, float x1, float y, Color col, float thickness)
        {
            const float dash = 6f;
            const float gap = 4f;
            for (float x = x0; x < x1; x += dash + gap)
            {
                DrawLine(x, y, Mathf.Min(x + dash, x1), y, col, thickness);
            }
        }

        /// <summary>× 印を描く。</summary>
        private void DrawCross(float cx, float cy, float halfSize, Color col)
        {
            DrawLine(cx - halfSize, cy - halfSize, cx + halfSize, cy + halfSize, col, 1.3f);
            DrawLine(cx - halfSize, cy + halfSize, cx + halfSize, cy - halfSize, col, 1.3f);
        }

        /// <summary>1 ピクセルをアルファ合成する。Y は上端を 0 とし、テクスチャの下から並ぶ行へ変換する。</summary>
        private void BlendPixel(int x, int y, Color src, float alpha)
        {
            if (x < 0 || x >= TexWidth || y < 0 || y >= TexHeight) return;
            int idx = (TexHeight - 1 - y) * TexWidth + x;
            Color32 dst = _pixels[idx];
            float invA = 1f - alpha;
            byte r = (byte)Mathf.Clamp(Mathf.RoundToInt(src.r * 255f * alpha + dst.r * invA), 0, 255);
            byte g = (byte)Mathf.Clamp(Mathf.RoundToInt(src.g * 255f * alpha + dst.g * invA), 0, 255);
            byte b = (byte)Mathf.Clamp(Mathf.RoundToInt(src.b * 255f * alpha + dst.b * invA), 0, 255);
            _pixels[idx] = new Color32(r, g, b, 255);
        }

        /// <summary>テクスチャを破棄し、次回の取得時に作り直せる状態へ戻す。</summary>
        public void Dispose()
        {
            if (_texture != null)
            {
                UnityEngine.Object.Destroy(_texture);
                _texture = null;
            }
            _pixels = null;
            _initialized = false;
        }
    }
}
