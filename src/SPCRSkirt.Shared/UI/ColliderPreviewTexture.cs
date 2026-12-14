using System;
using SPCRSkirt.Core;
using UnityEngine;

namespace SPCRSkirt.UI
{
    /// <summary>
    /// Display-only procedural T-Pose wireframe preview of the 23 body colliders (including Floor).
    /// Redraws its Texture2D only when (ColliderMask, DisabledParts, IsLightTheme) changes (dirty-flagged).
    /// </summary>
    internal sealed class ColliderPreviewTexture : IDisposable
    {
        public const int TexWidth = 184;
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

        private void Redraw(BodyColliderPartMask groupMask, BodyColliderPartMask disabledParts, bool isLightTheme)
        {
            // Fill canvas background & 1px border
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

            // Faint T-Pose human skeleton guide (center X = 92)
            const float cx = 92f;
            DrawLine(cx, 24f, cx, 108f, SilhouetteColor, 1.0f);       // Spine
            DrawLine(20f, 52f, 164f, 52f, SilhouetteColor, 1.0f);     // Arms T-bar
            DrawLine(cx - 14f, 108f, cx + 14f, 108f, SilhouetteColor, 1.0f); // Pelvis bar
            DrawLine(cx - 14f, 108f, cx - 18f, 188f, SilhouetteColor, 1.0f); // Right leg (viewer left)
            DrawLine(cx + 14f, 108f, cx + 18f, 188f, SilhouetteColor, 1.0f); // Left leg (viewer right)

            // Draw 22 body parts in front view (viewer left = R, viewer right = L)
            // Back/core parts first so front highlights (Bust) sit cleanly on top.
            DrawCapsulePart(BodyColliderPartMask.Chest, groupMask, disabledParts, cx, 55f, cx, 71f, 15f);
            DrawCapsulePart(BodyColliderPartMask.UpperWaist, groupMask, disabledParts, cx, 75f, cx, 84f, 12f);
            DrawCapsulePart(BodyColliderPartMask.Waist, groupMask, disabledParts, cx, 88f, cx, 96f, 13f);
            DrawCapsulePart(BodyColliderPartMask.Pelvis, groupMask, disabledParts, cx, 100f, cx, 110f, 15f);

            // Butt (viewer left = R, viewer right = L)
            DrawCirclePart(BodyColliderPartMask.ButtR, groupMask, disabledParts, cx - 11f, 110f, 10f);
            DrawCirclePart(BodyColliderPartMask.ButtL, groupMask, disabledParts, cx + 11f, 110f, 10f);

            // Head & Neck
            DrawCapsulePart(BodyColliderPartMask.Neck, groupMask, disabledParts, cx, 38f, cx, 46f, 5.5f);
            DrawCirclePart(BodyColliderPartMask.Head, groupMask, disabledParts, cx, 24f, 12.5f);

            // Bust (front overlay on chest)
            DrawCirclePart(BodyColliderPartMask.BustR, groupMask, disabledParts, cx - 9f, 64f, 7.5f);
            DrawCirclePart(BodyColliderPartMask.BustL, groupMask, disabledParts, cx + 9f, 64f, 7.5f);

            // Arms (R on viewer left, L on viewer right)
            DrawCapsulePart(BodyColliderPartMask.ShoulderR, groupMask, disabledParts, cx - 18f, 52f, cx - 28f, 52f, 6.5f);
            DrawCapsulePart(BodyColliderPartMask.ShoulderL, groupMask, disabledParts, cx + 18f, 52f, cx + 28f, 52f, 6.5f);

            DrawCapsulePart(BodyColliderPartMask.UpperArmR, groupMask, disabledParts, cx - 32f, 52f, cx - 49f, 52f, 5.5f);
            DrawCapsulePart(BodyColliderPartMask.UpperArmL, groupMask, disabledParts, cx + 32f, 52f, cx + 49f, 52f, 5.5f);

            DrawCapsulePart(BodyColliderPartMask.ForearmR, groupMask, disabledParts, cx - 53f, 52f, cx - 68f, 52f, 4.8f);
            DrawCapsulePart(BodyColliderPartMask.ForearmL, groupMask, disabledParts, cx + 53f, 52f, cx + 68f, 52f, 4.8f);

            DrawCirclePart(BodyColliderPartMask.HandR, groupMask, disabledParts, cx - 76f, 52f, 5.2f);
            DrawCirclePart(BodyColliderPartMask.HandL, groupMask, disabledParts, cx + 76f, 52f, 5.2f);

            // Legs (R on viewer left, L on viewer right)
            DrawCapsulePart(BodyColliderPartMask.ThighR, groupMask, disabledParts, cx - 14f, 120f, cx - 16f, 148f, 8.5f);
            DrawCapsulePart(BodyColliderPartMask.ThighL, groupMask, disabledParts, cx + 14f, 120f, cx + 16f, 148f, 8.5f);

            DrawCapsulePart(BodyColliderPartMask.CalfR, groupMask, disabledParts, cx - 16f, 156f, cx - 18f, 184f, 6.2f);
            DrawCapsulePart(BodyColliderPartMask.CalfL, groupMask, disabledParts, cx + 16f, 156f, cx + 18f, 184f, 6.2f);

            // 23rd part: Floor horizontal line under feet
            DrawFloorLine(groupMask, disabledParts, 196f);

            _texture.SetPixels32(_pixels);
            _texture.Apply(false, false);
        }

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
                // Subtle ground tick marks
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

        private void DrawCirclePart(BodyColliderPartMask part, BodyColliderPartMask groupMask, BodyColliderPartMask disabledParts, float cx, float cy, float radius)
        {
            ResolvePartColors(part, groupMask, disabledParts, out Color stroke, out Color fill, out bool muted);
            DrawFilledOutlineCircle(cx, cy, radius, stroke, fill);
            if (muted)
            {
                DrawCross(cx, cy, Mathf.Min(radius * 0.55f, 4.5f), MutedColor);
            }
        }

        private void DrawCapsulePart(BodyColliderPartMask part, BodyColliderPartMask groupMask, BodyColliderPartMask disabledParts, float x0, float y0, float x1, float y1, float radius)
        {
            ResolvePartColors(part, groupMask, disabledParts, out Color stroke, out Color fill, out bool muted);
            DrawFilledOutlineCapsule(x0, y0, x1, y1, radius, stroke, fill);
            if (muted)
            {
                DrawCross((x0 + x1) * 0.5f, (y0 + y1) * 0.5f, Mathf.Min(radius * 0.6f, 4.5f), MutedColor);
            }
        }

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

        private void DrawDashedHorizontalLine(float x0, float x1, float y, Color col, float thickness)
        {
            const float dash = 6f;
            const float gap = 4f;
            for (float x = x0; x < x1; x += dash + gap)
            {
                DrawLine(x, y, Mathf.Min(x + dash, x1), y, col, thickness);
            }
        }

        private void DrawCross(float cx, float cy, float halfSize, Color col)
        {
            DrawLine(cx - halfSize, cy - halfSize, cx + halfSize, cy + halfSize, col, 1.3f);
            DrawLine(cx - halfSize, cy + halfSize, cx + halfSize, cy - halfSize, col, 1.3f);
        }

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
