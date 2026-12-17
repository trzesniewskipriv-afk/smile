using System;
using System.Collections.Generic;
using System.Text;
using UnityEditor;
using UnityEditor.Profiling;
using UnityEditorInternal;

namespace SmileDiagnostics.EditorTools
{
    /// <summary>
    /// Editor side of Deep Scan (F4 in Play Mode). Records a few seconds with Unity's real Profiler, then walks every
    /// recorded frame's call tree. Unlike the in-game recorders, the Profiler names each MonoBehaviour method
    /// ("RobotBrain.Update() [Invoke]"), so the report can say exactly which script is slow.
    /// The Profiler is put back the way it was afterwards.
    /// </summary>
    [InitializeOnLoad]
    internal static class ProfilerDeepScan
    {
        sealed class Agg
        {
            public string Name;
            public double Self, Total, MaxTotal, Gc;
            public long Calls;
            public bool Script;
        }

        static bool s_running, s_wasEnabled, s_wasProfileEditor;
        static int s_firstFrame;
        static double s_endTime;
        static Action<string, string> s_onDone;

        static ProfilerDeepScan() => PerfMonitor.EditorDeepScan = Begin;

        static bool Begin(float seconds, Action<string, string> onDone)
        {
            if (s_running || !EditorApplication.isPlaying) return false;
            s_wasEnabled = ProfilerDriver.enabled;
            s_wasProfileEditor = ProfilerDriver.profileEditor;
            ProfilerDriver.profileEditor = false;   // record the game, not the Editor's own windows
            ProfilerDriver.enabled = true;
            s_firstFrame = ProfilerDriver.lastFrameIndex + 1;
            s_endTime = EditorApplication.timeSinceStartup + seconds;
            s_onDone = onDone;
            s_running = true;
            EditorApplication.update += Tick;
            return true;
        }

        static void Tick()
        {
            if (EditorApplication.isPlaying && EditorApplication.timeSinceStartup < s_endTime) return;
            EditorApplication.update -= Tick;
            s_running = false;
            string rich, plain;
            try
            {
                Analyse(out rich, out plain);
            }
            catch (Exception e)
            {
                rich = "<color=#FF6060>Deep Scan failed: " + e.Message + "</color>";
                plain = "DEEP SCAN FAILED: " + e;
            }
            finally
            {
                ProfilerDriver.enabled = s_wasEnabled;
                ProfilerDriver.profileEditor = s_wasProfileEditor;
            }
            s_onDone?.Invoke(rich, plain);
            s_onDone = null;
        }

        static void Analyse(out string rich, out string plain)
        {
            int first = Math.Max(s_firstFrame, ProfilerDriver.firstFrameIndex);
            int last = ProfilerDriver.lastFrameIndex;
            var main = new Dictionary<int, Agg>();
            var render = new Dictionary<int, Agg>();
            int frames = 0, renderThread = -1;
            double frameMsSum = 0, worstFrame = 0;
            var children = new List<int>(64);
            var stack = new List<int>(256);

            for (int f = first; f <= last && f >= 0; f++)
            {
                using (var view = ProfilerDriver.GetHierarchyFrameDataView(f, 0, HierarchyFrameDataView.ViewModes.MergeSamplesWithTheSameName, HierarchyFrameDataView.columnDontSort, false))
                {
                    if (view == null || !view.valid) continue;
                    frames++;
                    frameMsSum += view.frameTimeMs;
                    if (view.frameTimeMs > worstFrame) worstFrame = view.frameTimeMs;
                    Walk(view, main, children, stack);
                }
                if (renderThread < 0) renderThread = FindThread(f, "Render Thread");
                if (renderThread > 0)
                    using (var rv = ProfilerDriver.GetHierarchyFrameDataView(f, renderThread, HierarchyFrameDataView.ViewModes.MergeSamplesWithTheSameName, HierarchyFrameDataView.columnDontSort, false))
                        if (rv != null && rv.valid) Walk(rv, render, children, stack);
            }

            var sb = new StringBuilder(8192);
            if (frames == 0)
            {
                rich = "<color=#FF6060>Deep Scan: the Profiler recorded no frames.</color>";
                plain = "DEEP SCAN: the Profiler recorded no frames (was Play Mode paused?).";
                return;
            }

            var scripts = new List<Agg>();
            var all = new List<Agg>(main.Values);
            foreach (var a in all) if (a.Script) scripts.Add(a);
            scripts.Sort((a, b) => b.Total.CompareTo(a.Total));
            all.Sort((a, b) => b.Self.CompareTo(a.Self));
            var garbage = new List<Agg>(scripts);
            garbage.Sort((a, b) => b.Gc.CompareTo(a.Gc));
            var renderList = new List<Agg>(render.Values);
            renderList.Sort((a, b) => b.Self.CompareTo(a.Self));
            var hitches = new List<Agg>(main.Values);
            hitches.Sort((a, b) => b.MaxTotal.CompareTo(a.MaxTotal));

            sb.Append("DEEP SCAN (Unity Profiler): ").Append(frames).Append(" frames, average ").Append((frameMsSum / frames).ToString("0.0"))
              .Append(" ms, worst ").Append(worstFrame.ToString("0.0")).AppendLine(" ms. Times are ms per frame (average).");
            sb.AppendLine("\nYour scripts (MonoBehaviour methods), slowest first. 'total' includes everything the method calls:");
            AppendRows(sb, scripts, frames, 30, r => $"total {r.Total / frames,7:0.00}  self {r.Self / frames,6:0.00}  worst {r.MaxTotal,6:0.0}  calls/frame {r.Calls / (double)frames,6:0.#}  garbage {r.Gc / frames / 1024.0,6:0.0} KB");
            sb.AppendLine("\nBiggest garbage makers (cause GC stutter):");
            AppendRows(sb, garbage.FindAll(g => g.Gc > 0), frames, 12, r => $"{r.Gc / frames / 1024.0,8:0.0} KB/frame");
            sb.AppendLine("\nMain thread, by own (self) time — where the CPU actually spends it:");
            AppendRows(sb, all, frames, 40, r => $"self {r.Self / frames,7:0.00}  total {r.Total / frames,7:0.00}  calls/frame {r.Calls / (double)frames,7:0.#}");
            sb.AppendLine("\nRender thread, by own time" + (renderThread > 0 ? ":" : ": (render thread not found)"));
            AppendRows(sb, renderList, frames, 20, r => $"self {r.Self / frames,7:0.00}  calls/frame {r.Calls / (double)frames,8:0.#}");
            sb.AppendLine("\nWorst single-frame hitches (max time in one frame):");
            AppendRows(sb, hitches, 1, 20, r => $"worst {r.MaxTotal,7:0.0}  avg {r.Total / frames,6:0.00}");
            plain = sb.ToString();

            sb.Clear();
            sb.Append("<b>Deep Scan done</b> (").Append(frames).AppendLine(" frames). Slowest scripts, ms/frame:");
            int n = 0;
            foreach (var r in scripts)
            {
                if (n++ >= 7) break;
                sb.Append("  <color=#FFD080>").Append((r.Total / frames).ToString("0.00").PadLeft(6)).Append("</color>  ").AppendLine(Short(r.Name));
            }
            if (scripts.Count == 0) sb.AppendLine("  (no script methods recorded)");
            sb.AppendLine("Busiest engine work (own time):");
            n = 0;
            foreach (var r in all)
            {
                if (r.Script) continue;
                if (n++ >= 6) break;
                sb.Append("  <color=#FFD080>").Append((r.Self / frames).ToString("0.00").PadLeft(6)).Append("</color>  ").AppendLine(Short(r.Name));
            }
            rich = sb.ToString().TrimEnd();
        }

        static void Walk(HierarchyFrameDataView view, Dictionary<int, Agg> into, List<int> children, List<int> stack)
        {
            stack.Clear();
            stack.Add(view.GetRootItemID());
            while (stack.Count > 0)
            {
                int id = stack[stack.Count - 1];
                stack.RemoveAt(stack.Count - 1);
                children.Clear();
                view.GetItemChildren(id, children);
                stack.AddRange(children);
                if (id == view.GetRootItemID()) continue;

                int marker = view.GetItemMarkerID(id);
                if (!into.TryGetValue(marker, out var a))
                {
                    string name = view.GetItemName(id);
                    a = new Agg { Name = name, Script = name.EndsWith("[Invoke]", StringComparison.Ordinal) || name.EndsWith("[Coroutine: MoveNext]", StringComparison.Ordinal) };
                    into.Add(marker, a);
                }
                double total = view.GetItemColumnDataAsDouble(id, HierarchyFrameDataView.columnTotalTime);
                a.Self += view.GetItemColumnDataAsDouble(id, HierarchyFrameDataView.columnSelfTime);
                a.Total += total;
                if (total > a.MaxTotal) a.MaxTotal = total;
                a.Calls += (long)view.GetItemColumnDataAsDouble(id, HierarchyFrameDataView.columnCalls);
                if (a.Script) a.Gc += view.GetItemColumnDataAsDouble(id, HierarchyFrameDataView.columnGcMemory);
            }
        }

        static int FindThread(int frame, string threadName)
        {
            for (int t = 1; t < 128; t++)
                using (var v = ProfilerDriver.GetHierarchyFrameDataView(frame, t, HierarchyFrameDataView.ViewModes.Default, HierarchyFrameDataView.columnDontSort, false))
                {
                    if (v == null || !v.valid) return -1;   // ran past the last thread
                    if (v.threadName == threadName) return t;
                }
            return -1;
        }

        static void AppendRows(StringBuilder sb, List<Agg> rows, int frames, int max, Func<Agg, string> numbers)
        {
            if (rows.Count == 0) { sb.AppendLine("  (nothing recorded)"); return; }
            for (int i = 0; i < rows.Count && i < max; i++)
                sb.Append("  ").Append(numbers(rows[i])).Append("   ").AppendLine(rows[i].Name);
        }

        static string Short(string name)
        {
            name = name.Replace(" [Invoke]", "").Replace(" [Coroutine: MoveNext]", " (coroutine)");
            return name.Length > 60 ? name.Substring(0, 57) + "…" : name;
        }
    }
}
