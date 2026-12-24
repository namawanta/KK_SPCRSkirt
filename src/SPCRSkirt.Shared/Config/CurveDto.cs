using System;
using System.Collections.Generic;
using System.Xml.Serialization;
#if !SPCRSKIRT_OFFLINE_TEST
using UnityEngine;
#endif

namespace SPCRSkirt.Config
{
    /// <summary>XML に保存するカーブのキー 1 個分のデータ。</summary>
    [Serializable]
    public class CurveKeyDto
    {
        /// <summary>キーの時刻（カーブの横軸）。</summary>
        [XmlAttribute] public float Time;
        /// <summary>キーの値。</summary>
        [XmlAttribute] public float Value;
        /// <summary>キーに入る側の接線の傾き。</summary>
        [XmlAttribute] public float InTangent;
        /// <summary>キーから出る側の接線の傾き。</summary>
        [XmlAttribute] public float OutTangent;

        /// <summary><see cref="XmlSerializer"/> 用の既定コンストラクタ。</summary>
        public CurveKeyDto() { }

        /// <summary>時刻・値・接線を指定してキーを作る。</summary>
        public CurveKeyDto(float time, float value, float inTangent = 0f, float outTangent = 0f)
        {
            Time = time;
            Value = value;
            InTangent = inTangent;
            OutTangent = outTangent;
        }
    }

    /// <summary><c>AnimationCurve</c> を XML に保存するためのデータ。</summary>
    [Serializable]
    public class CurveDto
    {
        /// <summary>カーブを構成するキーの一覧。</summary>
        [XmlElement("Key")]
        public List<CurveKeyDto> Keys = new List<CurveKeyDto>();

        /// <summary><see cref="XmlSerializer"/> 用の既定コンストラクタ。キーは空になる。</summary>
        public CurveDto() { }

        /// <summary>時刻 0〜1 で値が一定のカーブを作る。</summary>
        public static CurveDto Constant(float value)
        {
            return new CurveDto
            {
                Keys = new List<CurveKeyDto>
                {
                    new CurveKeyDto(0f, value),
                    new CurveKeyDto(1f, value)
                }
            };
        }

        /// <summary>時刻 0〜1 で開始値から終了値へ直線的に変化するカーブを作る。</summary>
        public static CurveDto Linear(float startValue, float endValue)
        {
            float slope = endValue - startValue;
            return new CurveDto
            {
                Keys = new List<CurveKeyDto>
                {
                    new CurveKeyDto(0f, startValue, slope, slope),
                    new CurveKeyDto(1f, endValue, slope, slope)
                }
            };
        }

#if !SPCRSKIRT_OFFLINE_TEST
        /// <summary>Unity の <see cref="AnimationCurve"/> へ変換する。キーがなければ値 1 の一定カーブを返す。</summary>
        public AnimationCurve ToAnimationCurve()
        {
            if (Keys == null || Keys.Count == 0)
            {
                return new AnimationCurve(new Keyframe(0f, 1f), new Keyframe(1f, 1f));
            }

            var keyframes = new Keyframe[Keys.Count];
            for (int i = 0; i < Keys.Count; i++)
            {
                var k = Keys[i];
                keyframes[i] = new Keyframe(k.Time, k.Value, k.InTangent, k.OutTangent);
            }
            return new AnimationCurve(keyframes);
        }

        /// <summary>Unity の <see cref="AnimationCurve"/> から変換する。null またはキーがなければ値 1 の一定カーブを返す。</summary>
        public static CurveDto FromAnimationCurve(AnimationCurve curve)
        {
            var dto = new CurveDto();
            if (curve == null || curve.keys == null || curve.keys.Length == 0)
            {
                dto.Keys.Add(new CurveKeyDto(0f, 1f));
                dto.Keys.Add(new CurveKeyDto(1f, 1f));
                return dto;
            }

            for (int i = 0; i < curve.keys.Length; i++)
            {
                var k = curve.keys[i];
                dto.Keys.Add(new CurveKeyDto(k.time, k.value, k.inTangent, k.outTangent));
            }
            return dto;
        }
#endif

        /// <summary>キーも含めて複製する。</summary>
        public CurveDto Clone()
        {
            var copy = new CurveDto();
            if (Keys != null)
            {
                for (int i = 0; i < Keys.Count; i++)
                {
                    var k = Keys[i];
                    copy.Keys.Add(new CurveKeyDto(k.Time, k.Value, k.InTangent, k.OutTangent));
                }
            }
            return copy;
        }
    }

    /// <summary>3 次元ベクトルを XML の属性として保存するためのデータ。</summary>
    [Serializable]
    public class Vector3Dto
    {
        /// <summary>X 成分。</summary>
        [XmlAttribute] public float X;
        /// <summary>Y 成分。</summary>
        [XmlAttribute] public float Y;
        /// <summary>Z 成分。</summary>
        [XmlAttribute] public float Z;

        /// <summary><see cref="XmlSerializer"/> 用の既定コンストラクタ。</summary>
        public Vector3Dto() { }

        /// <summary>各成分を指定して初期化する。</summary>
        public Vector3Dto(float x, float y, float z)
        {
            X = x;
            Y = y;
            Z = z;
        }

#if !SPCRSKIRT_OFFLINE_TEST
        /// <summary>Unity の <see cref="Vector3"/> へ変換する。</summary>
        public Vector3 ToVector3() => new Vector3(X, Y, Z);

        /// <summary>Unity の <see cref="Vector3"/> から変換する。</summary>
        public static Vector3Dto FromVector3(Vector3 v) => new Vector3Dto(v.x, v.y, v.z);
#endif

        /// <summary>同じ値の複製を作る。</summary>
        public Vector3Dto Clone() => new Vector3Dto(X, Y, Z);
    }
}
