// Exercise the product scene event handlers with an in-memory Studio and KKAPI boundary.
using System.Collections.Generic;
using ExtensibleSaveFormat;
using KKAPI.Utilities;
using SPCRSkirt.Config;
using SPCRSkirt.Core;
using Studio;

namespace KKAPI.Utilities
{
    public sealed class ReadOnlyDictionary<K, V> : Dictionary<K, V> { }
}

namespace KKAPI.Studio.SaveLoad
{
    public enum SceneOperationKind { Clear, Load, Import }

    public abstract class SceneCustomFunctionController
    {
        private PluginData _data;
        protected PluginData GetExtendedData() => _data;
        protected void SetExtendedData(PluginData data) { _data = data; }
        protected abstract void OnSceneSave();
        protected abstract void OnSceneLoad(SceneOperationKind operation, ReadOnlyDictionary<int, ObjectCtrlInfo> items);
        protected abstract void OnObjectsCopied(ReadOnlyDictionary<int, ObjectCtrlInfo> items);
        protected abstract void OnObjectDeleted(ObjectCtrlInfo item);

        internal PluginData Save() { OnSceneSave(); return _data; }
        internal void Load(SceneOperationKind operation, PluginData input, ReadOnlyDictionary<int, ObjectCtrlInfo> items)
        {
            _data?.data.Clear();
            _data = input;
            OnSceneLoad(operation, items);
        }
        internal void Copy(ReadOnlyDictionary<int, ObjectCtrlInfo> items) => OnObjectsCopied(items);
        internal void Delete(ObjectCtrlInfo item) => OnObjectDeleted(item);
    }
}

namespace Studio
{
    internal class Studio
    {
        internal static readonly Studio Instance = new Studio();
        internal static bool IsInstance() => true;
        internal readonly Dictionary<int, ObjectCtrlInfo> dicObjectCtrl = new Dictionary<int, ObjectCtrlInfo>();
    }

    public class ObjectCtrlInfo
    {
        public ObjectCtrlInfo objectInfo => this;
        public int dicKey;
        public ObjectCtrlInfo guideObject => null;
        public object transformTarget => null;
    }
    public sealed class OCIItem : ObjectCtrlInfo { public object objectItem => this; }
    public sealed class OCIFolder : ObjectCtrlInfo { public object objectItem => this; }
    public sealed class OCIChar : ObjectCtrlInfo
    {
        internal readonly ChaControl charInfo = new ChaControl();
    }
}

internal sealed partial class ChaControl
{
    internal object objBodyBone => this;
    internal readonly SpcrSkirtCharaController Controller = new SpcrSkirtCharaController();
    internal ChaControl() { Controller.ChaControl = this; }
    internal T GetComponent<T>() where T : class => Controller as T;
}

namespace SPCRSkirt.Core
{
    internal sealed partial class SpcrSkirtCharaController
    {
        internal static readonly List<SpcrSkirtCharaController> AllControllers = new List<SpcrSkirtCharaController>();
        internal ChaControl ChaControl;
        internal SPCRSkirtConfig Config = new SPCRSkirtConfig();
        internal bool HasModifiedData;
        internal int Applied, Deleted;
        internal SpcrSkirtCharaController() { AllControllers.Add(this); }
        internal void ApplySceneConfig(SPCRSkirtConfig config) { Config = config; ClearTimelineOverrides(); HasModifiedData = true; Applied++; }
        internal void OnExternalGrabTargetDeleted(int slot) { Deleted++; }
    }
}
