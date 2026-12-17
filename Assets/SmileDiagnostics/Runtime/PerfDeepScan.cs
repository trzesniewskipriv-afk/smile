using System;
using System.Collections.Generic;
using System.Text;
using Unity.Profiling;

namespace SmileDiagnostics
{
    /// <summary>
    /// Deep Scan: for a few seconds, records (almost) every timing marker Unity has, then ranks them.
    /// This is how we find *which* script or engine system eats the frame. It costs a little FPS while running,
    /// so it only runs on demand (F4). Times are "inclusive": a parent marker includes its children.
    /// </summary>
    internal sealed class PerfDeepScan : IDisposable
    {
        const int MaxRecorders = 4000;

        // Whole-frame wrappers that always top the list and say nothing useful on their own.
        static readonly HashSet<string> s_skip = new HashSet<string>
        {
            "PlayerLoop", "EditorLoop", "Main Thread", "Render Thread", "BehaviourUpdate", "LateBehaviourUpdate",
            "FixedBehaviourUpdate", "CoroutinesDelayedCalls", "Application.Tick", "Application.UpdateScene",
        };

        public readonly struct Result
        {
            public readonly string Name, Category;
            public readonly bool IsScript;
            public readonly double AvgMs, MaxMs;
            public Result(string name, string category, bool isScript, double avgMs, double maxMs)
            { Name = name; Category = category; IsScript = isScript; AvgMs = avgMs; MaxMs = maxMs; }
        }

        readonly List<RecorderInfo> _infos = new List<RecorderInfo>(MaxRecorders);
        ProfilerRecorder[] _recorders = Array.Empty<ProfilerRecorder>();
        double[] _sum = Array.Empty<double>();
        long[] _max = Array.Empty<long>();
        int _frames;
        bool _skipFirst;

        public bool Running { get; private set; }
        public float EndTime { get; private set; }
        public int RecorderCount => _infos.Count;
        public int Frames => _frames;

        public void Begin(PerfRecorders catalogue, float now, float seconds)
        {
            Dispose();
            catalogue.Refresh();   // pick up script markers registered since start-up
            _infos.Clear();
            // Scripts first, so they never fall off the end of the cap.
            for (int pass = 0; pass < 2; pass++)
                foreach (var info in catalogue.All)
                {
                    if (_infos.Count >= MaxRecorders) break;
                    if (!info.IsTime || info.IsScript != (pass == 0) || s_skip.Contains(info.Name)) continue;
                    if (info.Category == "Memory" || info.Category == "Network" || info.Category == "VR") continue;
                    _infos.Add(info);
                }

            _recorders = new ProfilerRecorder[_infos.Count];
            _sum = new double[_infos.Count];
            _max = new long[_infos.Count];
            for (int i = 0; i < _infos.Count; i++)
                _recorders[i] = new ProfilerRecorder(_infos[i].Handle, 1, ProfilerRecorderOptions.Default | ProfilerRecorderOptions.StartImmediately);
            _frames = 0;
            _skipFirst = true;
            EndTime = now + seconds;
            Running = true;
        }

        /// <summary>Call once per frame while running. Returns true when the scan just finished.</summary>
        public bool Sample(float now)
        {
            if (!Running) return false;
            if (_skipFirst) { _skipFirst = false; return false; }   // recorders hold nothing yet on their first frame
            for (int i = 0; i < _recorders.Length; i++)
            {
                long v = _recorders[i].LastValue;
                _sum[i] += v;
                if (v > _max[i]) _max[i] = v;
            }
            _frames++;
            if (now < EndTime) return false;
            Running = false;
            foreach (var r in _recorders) r.Dispose();
            return true;
        }

        public List<Result> Results(bool scripts, int count)
        {
            var list = new List<Result>();
            if (_frames == 0) return list;
            for (int i = 0; i < _infos.Count; i++)
            {
                if (_infos[i].IsScript != scripts || _sum[i] <= 0) continue;
                list.Add(new Result(_infos[i].Name, _infos[i].Category, scripts, _sum[i] / _frames * 1e-6, _max[i] * 1e-6));
            }
            list.Sort((a, b) => b.AvgMs.CompareTo(a.AvgMs));
            if (list.Count > count) list.RemoveRange(count, list.Count - count);
            return list;
        }

        /// <summary>Biggest single-frame hitches (worst frame of each marker), so rare spikes show up even if the average is tiny.</summary>
        public List<Result> WorstFrames(int count)
        {
            var list = new List<Result>();
            if (_frames == 0) return list;
            for (int i = 0; i < _infos.Count; i++)
                if (_max[i] > 0) list.Add(new Result(_infos[i].Name, _infos[i].Category, _infos[i].IsScript, _sum[i] / _frames * 1e-6, _max[i] * 1e-6));
            list.Sort((a, b) => b.MaxMs.CompareTo(a.MaxMs));
            if (list.Count > count) list.RemoveRange(count, list.Count - count);
            return list;
        }

        public static void AppendTable(StringBuilder sb, List<Result> rows, bool byMax)
        {
            if (rows.Count == 0) { sb.AppendLine("  (nothing recorded)"); return; }
            foreach (var r in rows)
                sb.Append("  ").Append((byMax ? r.MaxMs : r.AvgMs).ToString("0.00").PadLeft(7)).Append(" ms   ")
                  .Append(byMax ? "(avg " + r.AvgMs.ToString("0.00") + ")  " : "(worst " + r.MaxMs.ToString("0.0") + ")  ")
                  .Append(r.Name).Append("  [").Append(r.Category).AppendLine("]");
        }

        public void Dispose()
        {
            if (Running) foreach (var r in _recorders) r.Dispose();
            Running = false;
        }
    }
}
