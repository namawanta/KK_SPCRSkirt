using System;
using System.Collections.Generic;
using System.Xml.Serialization;
#if !SPCRSKIRT_OFFLINE_TEST
using UnityEngine;
#endif

namespace SPCRSkirt.Config
{
    [Serializable]
    public class CurveKeyDto
    {
        [XmlAttribute] public float Time;
        [XmlAttribute] public float Value;
        [XmlAttribute] public float InTangent;
        [XmlAttribute] public float OutTangent;

        public CurveKeyDto() { }

        public CurveKeyDto(float time, float value, float inTangent = 0f, float outTangent = 0f)
        {
            Time = time;
            Value = value;
            InTangent = inTangent;
            OutTangent = outTangent;
        }
    }

    [Serializable]
    public class CurveDto
    {
        [XmlElement("Key")]
        public List<CurveKeyDto> Keys = new List<CurveKeyDto>();

        public CurveDto() { }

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

    [Serializable]
    public class Vector3Dto
    {
        [XmlAttribute] public float X;
        [XmlAttribute] public float Y;
        [XmlAttribute] public float Z;

        public Vector3Dto() { }

        public Vector3Dto(float x, float y, float z)
        {
            X = x;
            Y = y;
            Z = z;
        }

#if !SPCRSKIRT_OFFLINE_TEST
        public Vector3 ToVector3() => new Vector3(X, Y, Z);

        public static Vector3Dto FromVector3(Vector3 v) => new Vector3Dto(v.x, v.y, v.z);
#endif

        public Vector3Dto Clone() => new Vector3Dto(X, Y, Z);
    }
}
