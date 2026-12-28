// Only the third-party boundaries are simulated. Never included by Shared.projitems.
using System;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using System.Text.Json;
using SaveMap = System.Collections.Generic.Dictionary<string, ExtensibleSaveFormat.PluginData>;

namespace BepInEx
{
    internal static class Paths { internal static string ConfigPath; }
}

namespace SPCRSkirt
{
    internal static class SpcrSkirtPlugin
    {
        internal const string GUID = "spcr.skirt";
        internal static readonly TestLog Log = new TestLog();
        internal sealed class TestLog
        {
            internal int Warnings;
            internal void LogInfo(string message) { }
            internal void LogWarning(string message) { Warnings++; }
            internal void LogError(string message) { throw new Exception(message); }
        }
    }
}

internal sealed class ChaFileClothes
{
    internal byte[] Raw;
    internal bool MissingProperty, FailAssignment, IgnoreAssignment;
    internal int Reads, Writes, FailDecode;
    internal byte[] ExtendedSaveData
    {
        get => Raw;
        set
        {
            if (FailAssignment) throw new IOException("assignment");
            if (IgnoreAssignment) return;
            Writes++;
            Raw = value;
        }
    }
}

namespace HarmonyLib
{
    internal static class AccessTools
    {
        internal static Type TypeByName(string name) => name == "Timeline.Timeline" ? typeof(FakeStudioTimeline) : null;
        internal static MethodInfo Method(Type type, string name, Type[] parameters, Type[] generics)
            => type.GetMethod(name, BindingFlags.NonPublic | BindingFlags.Static).MakeGenericMethod(generics);
    }

    internal sealed class HarmonyMethod
    {
        internal readonly MethodInfo Method;
        internal HarmonyMethod(Type type, string name)
        {
            Method = type.GetMethod(name, BindingFlags.NonPublic | BindingFlags.Public | BindingFlags.Static) ?? throw new MissingMethodException(name);
        }
    }

    /// <summary>Records patches and reproduces the prefix / postfix / finalizer order and the shared __state of Harmony 2.</summary>
    internal sealed class Harmony
    {
        internal sealed class Patched { internal MethodInfo Prefix, Postfix, Finalizer; }
        internal static readonly Dictionary<string, Patched> Patches = new Dictionary<string, Patched>();
        internal static bool Active = true;

        internal Harmony(string id) { }

        internal void Patch(MethodBase original, HarmonyMethod prefix = null, HarmonyMethod postfix = null,
            HarmonyMethod transpiler = null, HarmonyMethod finalizer = null)
        {
            Patches.Add(original.Name, new Patched { Prefix = prefix.Method, Postfix = postfix.Method, Finalizer = finalizer.Method });
        }

        internal static void Run(Type type, object self, string name, object[] args)
        {
            var body = type.GetMethod(name, BindingFlags.NonPublic | BindingFlags.Public | BindingFlags.Static | BindingFlags.Instance);
            Patches.TryGetValue(name, out Patched p);
            var state = new object[1];
            try
            {
                if (p != null && Active) p.Prefix.Invoke(null, state);
                body.Invoke(body.IsStatic ? null : self, args);
                if (p != null && Active) p.Postfix.Invoke(null, state);
            }
            finally
            {
                if (p != null && Active) p.Finalizer.Invoke(null, state);
            }
        }
    }

    internal sealed class Traverse
    {
        private ChaFileClothes _target;
        internal static Traverse Create(ChaFileClothes target) => new Traverse { _target = target };
        internal Traverse Property(string name) => name == "ExtendedSaveData" ? this : throw new MissingMemberException();
        internal bool PropertyExists() => !_target.MissingProperty;
        internal object GetValue() => _target.ExtendedSaveData;
        internal void SetValue(byte[] bytes) { _target.ExtendedSaveData = bytes; }
    }
}

namespace ExtensibleSaveFormat
{
    public sealed class PluginData
    {
        public int version;
        public Dictionary<string, object> data = new Dictionary<string, object>();
    }

    // Deterministic bytes index a snapshot. No game, serializer or Unity dependency.
    internal static class ExtendedSave
    {
        internal const string ExtendedSaveDataPropertyName = "ExtendedSaveData";
        private static readonly Dictionary<string, SaveMap> Maps = new Dictionary<string, SaveMap>();
        internal static Action BeforeEncode;
        internal static bool FailEncode, LoseOtherId;
        internal static byte[] MessagePackSerialize<T>(T obj)
        {
            if (FailEncode) throw new IOException("encode");
            BeforeEncode?.Invoke();
            byte[] bytes = JsonSerializer.SerializeToUtf8Bytes(obj, new JsonSerializerOptions { IncludeFields = true });
            Maps[Convert.ToBase64String(bytes)] = (SaveMap)(object)obj;
            return bytes;
        }

        internal static T MessagePackDeserialize<T>(byte[] raw)
        {
            Maps.TryGetValue(Convert.ToBase64String(raw), out var map);
            if (LoseOtherId && map != null)
            {
                map = new SaveMap(map);
                map.Remove("other");
            }
            return (T)(object)map;
        }

        internal static SaveMap GetAllExtendedData(this ChaFileClothes target)
        {
            if (++target.Reads == target.FailDecode || target.Raw == null) return null;
            return MessagePackDeserialize<SaveMap>(target.Raw);
        }
    }
}
