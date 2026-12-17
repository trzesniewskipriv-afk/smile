using System.Collections.Generic;
using Unity.Profiling;
using Unity.Profiling.LowLevel;
using Unity.Profiling.LowLevel.Unsafe;

namespace SmileDiagnostics
{
    /// <summary>One entry of Unity's profiler catalogue: a timing marker or a counter, found by name.</summary>
    internal readonly struct RecorderInfo
    {
        public readonly ProfilerRecorderHandle Handle;
        public readonly string Name;
        public readonly string Category;
        public readonly bool IsTime;      // value is nanoseconds
        public readonly bool IsScript;    // one of the game's own MonoBehaviour methods

        public RecorderInfo(ProfilerRecorderHandle handle, ProfilerRecorderDescription d)
        {
            Handle = handle;
            Name = d.Name;
            Category = d.Category.Name;
            IsTime = d.UnitType == ProfilerMarkerDataUnit.TimeNanoseconds && (d.Flags & MarkerFlags.Counter) == 0;
            IsScript = (d.Flags & (MarkerFlags.Script | MarkerFlags.ScriptInvoke)) != 0;
        }
    }

    /// <summary>
    /// Looks up profiler markers and counters by name. Unity registers some markers lazily (a script's
    /// Update marker appears the first time it runs), so <see cref="Refresh"/> can be called again later.
    /// </summary>
    internal sealed class PerfRecorders
    {
        readonly List<ProfilerRecorderHandle> _handles = new List<ProfilerRecorderHandle>(16384);
        readonly Dictionary<string, RecorderInfo> _byName = new Dictionary<string, RecorderInfo>(16384);
        readonly List<RecorderInfo> _all = new List<RecorderInfo>(16384);

        public IReadOnlyList<RecorderInfo> All => _all;

        public void Refresh()
        {
            _handles.Clear();
            _byName.Clear();
            _all.Clear();
            ProfilerRecorderHandle.GetAvailable(_handles);
            foreach (var h in _handles)
            {
                if (!h.Valid) continue;
                var info = new RecorderInfo(h, ProfilerRecorderHandle.GetDescription(h));
                if (string.IsNullOrEmpty(info.Name)) continue;
                _all.Add(info);
                // Some names exist twice (e.g. "Draw Calls Count" for UI Toolkit and for the 3D renderer): prefer Render.
                if (!_byName.TryGetValue(info.Name, out var existing) || (info.Category == "Render" && existing.Category != "Render"))
                    _byName[info.Name] = info;
            }
        }

        /// <summary>
        /// Starts a recorder for the named marker/counter. "a|b|c" tries alternatives in order (names differ between
        /// Unity versions and render pipelines). Returns an invalid (all-zero) recorder when Unity has none of them.
        /// </summary>
        public ProfilerRecorder Start(string names)
        {
            foreach (var name in names.Split('|'))
                if (_byName.TryGetValue(name, out var info))
                    return new ProfilerRecorder(info.Handle, 1, ProfilerRecorderOptions.Default | ProfilerRecorderOptions.StartImmediately);
            return default;
        }

        public static long Read(in ProfilerRecorder r) => r.Valid ? r.LastValue : 0;
    }
}
