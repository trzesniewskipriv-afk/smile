using System;
using System.Collections.Generic;
using System.Text;
using Unity.Profiling;
using UnityEngine;
using UnityEngine.InputSystem;

namespace SmileDiagnostics
{
    /// <summary>
    /// Play Mode performance doctor. Starts by itself in the Editor and in development builds.
    ///  - F3: overlay compact -> full -> hidden.
    ///  - F4: Deep Scan (a few seconds): ranks every script and engine system by cost and saves a report.
    ///  - Always on: catches spikes (frames much slower than the recent average) and names the likely culprit.
    /// Leaving Play Mode writes SmileDiagnosticsReports/perf_latest.txt next to the Assets folder.
    /// </summary>
    [DefaultExecutionOrder(-10000)]
    public sealed class PerfMonitor : MonoBehaviour
    {
        public enum OverlayMode { Hidden, Compact, Full }

        public const string DisabledPrefKey = "SmileDiag.Disabled";
        const string ModePrefKey = "SmileDiag.Overlay";
        const int HistoryLength = 1200;
        const int GraphWidth = 300, GraphHeight = 70;
        const float GraphMaxMs = 50f;
        const float RefreshInterval = 0.25f;
        const int MaxSpikes = 40;
        const int WarmupFrames = 90;

        [SerializeField] private OverlayMode _mode = OverlayMode.Compact;
        [SerializeField, Tooltip("A frame is a spike when it is this many times slower than the recent average...")]
        private float _spikeFactor = 1.8f;
        [SerializeField, Tooltip("...and at least this many milliseconds slower.")]
        private float _spikeMinExtraMs = 8f;
        [SerializeField] private float _deepScanSeconds = 8f;

        // ---- what we watch every frame (cheap) ----
        static readonly (string marker, string label)[] s_core =
        {
            ("Update.ScriptRunBehaviourUpdate", "Scripts: Update"),
            ("PreLateUpdate.ScriptRunBehaviourLateUpdate", "Scripts: LateUpdate"),
            ("FixedUpdate.ScriptRunBehaviourFixedUpdate", "Scripts: FixedUpdate"),
            ("Update.ScriptRunDelayedDynamicFrameRate", "Scripts: coroutines/async"),
            ("FixedUpdate.PhysicsFixedUpdate", "Physics"),
            ("PreLateUpdate.DirectorUpdateAnimationBegin", "Animation"),
            ("PreLateUpdate.DirectorUpdateAnimationEnd", "Animation (finish)"),
            ("PreLateUpdate.ParticleSystemBeginUpdateAll", "Particles"),
            ("PostLateUpdate.PlayerUpdateCanvases", "UI canvases"),
            ("PostLateUpdate.UpdateAudio", "Audio"),
            ("PostLateUpdate.FinishFrameRendering|Inl_HDRenderPipelineAllRenderRequest|Inl_HDRenderPipelineRenderCamera", "Rendering (CPU side, HDRP)"),
            ("TimeUpdate.WaitForLastPresentationAndUpdateTime", "Waiting for GPU / VSync"),
            ("Gfx.WaitForGfxCommandWriteSpace", "Render thread overloaded (ring buffer full)"),
            ("Gfx.WaitForPresentOnGfxThread", "Render thread waiting for GPU"),
            ("GC.Collect", "Garbage collection"),
            ("Shader.CreateGPUProgram", "Shader compiled on first use"),
            ("Loading.ReadObject", "Asset loading"),
            ("Loading.AwakeFromLoad", "Asset loading (Awake)"),
            ("EditorLoop", "Unity Editor overhead"),
        };
        const int IdxScriptsFirst = 0, IdxScriptsLast = 3, IdxWaitGpu = 11, IdxRingBuffer = 12, IdxGc = 14, IdxEditor = 18;

        static readonly string[] s_counterNames =
        {
            "Draw Calls Count", "Batches Count", "SetPass Calls Count", "Triangles Count", "Shadow Casters Count",
            "GC Allocated In Frame", "GC Used Memory", "System Used Memory", "Gfx Used Memory",
        };
        const int CDraws = 0, CBatches = 1, CSetPass = 2, CTris = 3, CShadowCasters = 4, CGcAlloc = 5, CGcUsed = 6, CSysMem = 7, CGfxMem = 8;

        struct Spike
        {
            public float Time;
            public float FrameMs, AvgMs;
            public string Culprit;
            public long Draws, GcBytes;
        }

        readonly PerfRecorders _catalogue = new PerfRecorders();
        readonly PerfDeepScan _deep = new PerfDeepScan();
        ProfilerRecorder[] _core, _counters;
        float[] _coreAvg, _coreWin, _coreDisp;   // ms: running average, refresh-window sum, displayed
        double[] _counterWin, _counterDisp;
        readonly float[] _history = new float[HistoryLength];
        int _historyHead, _historyCount;
        readonly Spike[] _spikes = new Spike[MaxSpikes];
        int _spikeHead, _spikeCount, _spikeTotal;
        readonly FrameTiming[] _timings = new FrameTiming[1];
        double _gpuWin, _cpuMainWin, _cpuRenderWin;
        double _gpuMs, _cpuMainMs, _cpuRenderMs;
        float _avgFrameMs = 16.7f, _winFrameSum, _dispFrameMs;
        int _winFrames, _frameCount;
        float _nextRefresh, _nextTerrainCheck, _treeDist;
        long _treeCount;
        int[] _order;
        Comparison<int> _byDisp;

        // overlay
        Texture2D _graph, _pixel;
        Color32[] _graphPixels;
        int _graphHead;
        GUIStyle _style, _small;
        readonly GUIContent _content = new GUIContent();
        string _compactText = "", _fullText = "", _deepText = "", _lastReportPath;
        /// <summary>The overlay's full text as last refreshed (for tools and tests).</summary>
        public string FullText => _fullText;
        readonly StringBuilder _sb = new StringBuilder(4096);

        /// <summary>
        /// Set by the Editor (SmileDiagnostics.EditorTools.ProfilerDeepScan). In the Editor, Deep Scan records with Unity's
        /// real Profiler, which can name each MonoBehaviour's Update. Args: seconds, callback(richSummary, plainReport).
        /// Returns false when it could not start; the built-in marker scan is used then.
        /// </summary>
        public static Func<float, Action<string, string>, bool> EditorDeepScan;

        bool _editorScanRunning;
        float _editorScanEnd;
        string _deepPlain;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        static void Boot()
        {
            if (!Debug.isDebugBuild || PlayerPrefs.GetInt(DisabledPrefKey, 0) == 1) return;
            if (FindAnyObjectByType<PerfMonitor>() != null) return;
            var go = new GameObject("[Smile Diagnostics]");
            DontDestroyOnLoad(go);
            go.AddComponent<PerfMonitor>();
        }

        void Awake()
        {
            _mode = (OverlayMode)PlayerPrefs.GetInt(ModePrefKey, (int)_mode);
            useGUILayout = false;   // we only draw with GUI.Label/DrawTexture: skip IMGUI's extra Layout pass (less garbage)
            _catalogue.Refresh();
            _core = new ProfilerRecorder[s_core.Length];
            for (int i = 0; i < s_core.Length; i++) _core[i] = _catalogue.Start(s_core[i].marker);
            _counters = new ProfilerRecorder[s_counterNames.Length];
            for (int i = 0; i < s_counterNames.Length; i++) _counters[i] = _catalogue.Start(s_counterNames[i]);
            _coreAvg = new float[s_core.Length];
            _coreWin = new float[s_core.Length];
            _coreDisp = new float[s_core.Length];
            _counterWin = new double[s_counterNames.Length];
            _counterDisp = new double[s_counterNames.Length];
            _order = new int[s_core.Length];
            for (int i = 0; i < _order.Length; i++) _order[i] = i;
            _byDisp = (a, b) => _coreDisp[b].CompareTo(_coreDisp[a]);
        }

        // Leaving Play Mode (or quitting a build) saves the session summary; runs before scene objects are destroyed.
        void OnApplicationQuit()
        {
            if (_core == null || _counterDisp == null) return;   // state lost after a script reload during Play Mode
            WriteReport("perf_latest.txt", _deep.Frames > 0 || _deepPlain != null);
        }

        void OnDestroy()
        {
            if (_core != null) foreach (var r in _core) r.Dispose();
            if (_counters != null) foreach (var r in _counters) r.Dispose();
            _deep.Dispose();
            if (_graph) Destroy(_graph);
            if (_pixel) Destroy(_pixel);
        }

        void Update()
        {
            HandleKeys();

            float now = Time.realtimeSinceStartup;
            float frameMs = Time.unscaledDeltaTime * 1000f;
            _frameCount++;
            bool ignore = frameMs > 2000f || IsEditorPaused();   // breakpoints / pause button are not real frames

            // GPU and per-thread CPU times (not available on every platform: then they stay 0 and show "n/a").
            FrameTimingManager.CaptureFrameTimings();
            if (FrameTimingManager.GetLatestTimings(1, _timings) > 0)
            {
                _gpuWin += _timings[0].gpuFrameTime;
                _cpuMainWin += _timings[0].cpuMainThreadFrameTime;
                _cpuRenderWin += _timings[0].cpuRenderThreadFrameTime;
            }

            // Markers/counters: LastValue is the previous frame, same frame Time.unscaledDeltaTime describes.
            int biggestJump = -1;
            float biggestJumpMs = 0f;
            for (int i = 0; i < _core.Length; i++)
            {
                float ms = PerfRecorders.Read(_core[i]) * 1e-6f;
                _coreWin[i] += ms;
                float jump = ms - _coreAvg[i];
                if (jump > biggestJumpMs) { biggestJumpMs = jump; biggestJump = i; }
                if (!ignore) _coreAvg[i] = Mathf.Lerp(_coreAvg[i], ms, 0.05f);
            }
            for (int i = 0; i < _counters.Length; i++) _counterWin[i] += PerfRecorders.Read(_counters[i]);

            if (!ignore)
            {
                _history[_historyHead] = frameMs;
                _historyHead = (_historyHead + 1) % HistoryLength;
                if (_historyCount < HistoryLength) _historyCount++;

                if (_frameCount > WarmupFrames && frameMs > _avgFrameMs * _spikeFactor && frameMs - _avgFrameMs > _spikeMinExtraMs)
                    RecordSpike(now, frameMs, biggestJump, biggestJumpMs);
                _avgFrameMs = Mathf.Lerp(_avgFrameMs, Mathf.Min(frameMs, _avgFrameMs * 3f), 0.05f);
                PushGraph(frameMs);
            }
            _winFrameSum += frameMs;
            _winFrames++;

            if (_deep.Running && _deep.Sample(now)) FinishDeepScan();

            if (now >= _nextRefresh)
            {
                _nextRefresh = now + RefreshInterval;
                RefreshDisplay();
            }
            if (now >= _nextTerrainCheck)
            {
                _nextTerrainCheck = now + 5f;   // options menu can change it; cheap but allocates, so not every frame
                _treeCount = 0;
                _treeDist = 0f;
                foreach (var t in Terrain.activeTerrains)
                {
                    if (!t || !t.terrainData) continue;
                    _treeCount += t.terrainData.treeInstanceCount;
                    _treeDist = Mathf.Max(_treeDist, t.treeDistance);
                }
            }
        }

        void HandleKeys()
        {
            var kb = Keyboard.current;
            if (kb == null) return;
            if (kb.f3Key.wasPressedThisFrame)
            {
                _mode = _mode == OverlayMode.Compact ? OverlayMode.Full : _mode == OverlayMode.Full ? OverlayMode.Hidden : OverlayMode.Compact;
                PlayerPrefs.SetInt(ModePrefKey, (int)_mode);
            }
            if (kb.f4Key.wasPressedThisFrame) BeginDeepScan();
        }

        /// <summary>Same as pressing F4 (also on the Tools > Smile Diagnostics menu).</summary>
        public void BeginDeepScan()
        {
            if (_deep.Running || _editorScanRunning) return;
            _deepText = "";
            _deepPlain = null;
            if (_mode == OverlayMode.Hidden) _mode = OverlayMode.Full;
            if (EditorDeepScan != null && EditorDeepScan(_deepScanSeconds, OnEditorDeepScanDone))
            {
                _editorScanRunning = true;
                _editorScanEnd = Time.realtimeSinceStartup + _deepScanSeconds;
            }
            else _deep.Begin(_catalogue, Time.realtimeSinceStartup, _deepScanSeconds);
        }

        void OnEditorDeepScanDone(string rich, string plain)
        {
            if (this == null) return;   // Play Mode ended while the Editor was analysing
            _editorScanRunning = false;
            _deepPlain = plain;
            string path = WriteReport($"perf_{DateTime.Now:yyyyMMdd_HHmmss}.txt", true);
            _deepText = path != null ? rich + "\n<color=#909090>Full report: " + path + "</color>" : rich;
        }

        static bool IsEditorPaused()
        {
#if UNITY_EDITOR
            return UnityEditor.EditorApplication.isPaused;
#else
            return false;
#endif
        }

        void RecordSpike(float now, float frameMs, int culprit, float culpritMs)
        {
            long gc = PerfRecorders.Read(_counters[CGcAlloc]);
            string label = culprit >= 0 && culpritMs > 1f ? $"{s_core[culprit].label} +{culpritMs:0.0} ms" : "not one system (spread out, or GPU side)";
            if (PerfRecorders.Read(_core[IdxGc]) > 1_000_000) label += ", garbage collection ran";
            _spikes[_spikeHead] = new Spike
            {
                Time = now, FrameMs = frameMs, AvgMs = _avgFrameMs, Culprit = label,
                Draws = PerfRecorders.Read(_counters[CDraws]), GcBytes = gc,
            };
            _spikeHead = (_spikeHead + 1) % MaxSpikes;
            if (_spikeCount < MaxSpikes) _spikeCount++;
            _spikeTotal++;
        }

        // ------------------------------------------------------------------ display text

        void RefreshDisplay()
        {
            if (_winFrames == 0) return;
            float inv = 1f / _winFrames;
            _dispFrameMs = _winFrameSum * inv;
            for (int i = 0; i < _core.Length; i++) { _coreDisp[i] = _coreWin[i] * inv; _coreWin[i] = 0f; }
            for (int i = 0; i < _counters.Length; i++) { _counterDisp[i] = _counterWin[i] * inv; _counterWin[i] = 0; }
            _gpuMs = _gpuWin * inv; _cpuMainMs = _cpuMainWin * inv; _cpuRenderMs = _cpuRenderWin * inv;
            _gpuWin = _cpuMainWin = _cpuRenderWin = 0;
            _winFrameSum = 0f;
            _winFrames = 0;
            if (_mode == OverlayMode.Hidden) return;

            float fps = 1000f / Mathf.Max(0.01f, _dispFrameMs);
            var sb = _sb.Clear();
            sb.Append("<b><color=").Append(ColorFor(_dispFrameMs)).Append('>').Append(fps.ToString("0")).Append(" FPS</color></b>  ")
              .Append(_dispFrameMs.ToString("0.0")).Append(" ms   CPU ").Append(Ms(_cpuMainMs)).Append("  GPU ").Append(Ms(_gpuMs))
              .Append("   ").Append(((long)_counterDisp[CDraws]).ToString("N0")).Append(" draws  ")
              .Append((_counterDisp[CTris] / 1e6).ToString("0")).Append("M tris");
            if (_spikeTotal > 0) sb.Append("   <color=#FF6060>").Append(_spikeTotal).Append(" spikes</color>");
            _compactText = sb.ToString();
            if (_mode != OverlayMode.Full) return;

            sb.Clear();
            sb.Append("1% low: ").Append(OnePercentLowFps().ToString("0")).Append(" FPS   Render thread ").Append(Ms(_cpuRenderMs)).AppendLine();
            sb.Append("Draw calls ").Append(((long)_counterDisp[CDraws]).ToString("N0"))
              .Append("  Batches ").Append(((long)_counterDisp[CBatches]).ToString("N0"))
              .Append("  SetPass ").Append(((long)_counterDisp[CSetPass]).ToString("N0"))
              .Append("  Tris ").Append((_counterDisp[CTris] / 1e6).ToString("0.0")).AppendLine("M");
            sb.Append("Garbage/frame ").Append((_counterDisp[CGcAlloc] / 1024.0).ToString("0.0")).Append(" KB   RAM ")
              .Append((_counterDisp[CSysMem] / 1073741824.0).ToString("0.0")).Append(" GB   VRAM(Unity) ")
              .Append((_counterDisp[CGfxMem] / 1073741824.0).ToString("0.0")).AppendLine(" GB");
            sb.AppendLine("<b>Where the time goes (ms per frame)</b>");
            Array.Sort(_order, _byDisp);
            int shown = 0;
            foreach (int i in _order)
            {
                if (_coreDisp[i] < 0.05f || shown >= 8) break;
                sb.Append("  <color=").Append(ColorFor(_coreDisp[i] * 4f)).Append('>').Append(_coreDisp[i].ToString("0.00").PadLeft(6))
                  .Append("</color>  ").AppendLine(s_core[i].label);
                shown++;
            }
            AppendHints(sb, true);
            if (_spikeCount > 0)
            {
                sb.AppendLine("<b>Recent spikes</b>");
                for (int k = 0; k < Mathf.Min(5, _spikeCount); k++)
                {
                    var s = _spikes[(_spikeHead - 1 - k + MaxSpikes) % MaxSpikes];
                    sb.Append("  ").Append((Time.realtimeSinceStartup - s.Time).ToString("0")).Append("s ago  <color=#FF8060>")
                      .Append(s.FrameMs.ToString("0")).Append(" ms</color> (avg ").Append(s.AvgMs.ToString("0")).Append("): ").AppendLine(s.Culprit);
                }
            }
            sb.Append("<color=#909090>F3 overlay  ·  F4 Deep Scan (which script/system)");
            if (_lastReportPath != null) sb.Append("  ·  report saved");
            sb.Append("</color>");
            _fullText = sb.ToString();

            if (_deep.Running)
                _deepText = $"<b>Deep Scan running…</b> {Mathf.Max(0f, _deep.EndTime - Time.realtimeSinceStartup):0}s left, watching {_deep.RecorderCount:N0} markers. Play normally (walk, look around).";
            else if (_editorScanRunning)
                _deepText = Time.realtimeSinceStartup < _editorScanEnd
                    ? $"<b>Deep Scan recording with the Profiler…</b> {_editorScanEnd - Time.realtimeSinceStartup:0}s left. Play normally (walk, look around)."
                    : "<b>Deep Scan: analysing frames…</b> (the Editor may freeze for a moment)";
        }

        /// <summary>Plain-language advice from the numbers. Rich text for the overlay, plain for the report.</summary>
        void AppendHints(StringBuilder sb, bool rich)
        {
            int start = sb.Length;
            double draws = _counterDisp[CDraws];
            if (draws > 8000)
                Hint(sb, rich, $"Very many draw calls ({draws:N0}). Each visible object is a separate command for the render thread; this is what fills the 'Graphics Ring Buffer'. Fewer/merged objects, LODs and shorter draw distance help most.");
            if (_coreDisp[IdxRingBuffer] > 0.3f)
                Hint(sb, rich, $"Main thread waited {_coreDisp[IdxRingBuffer]:0.0} ms for the render thread (ring buffer full).");
            if (_gpuMs > 0 && _gpuMs > _cpuMainMs * 1.15 && _gpuMs > 14)
                Hint(sb, rich, $"GPU-bound: the graphics card needs {_gpuMs:0.0} ms. Shadows, volumetric fog, screen-space effects and resolution (DLSS mode) cost the most.");
            else if (_cpuMainMs > 14 && _cpuMainMs >= _gpuMs)
                Hint(sb, rich, $"CPU-bound: the main thread needs {_cpuMainMs:0.0} ms. Press F4 for a Deep Scan to see which scripts/systems.");
            float scripts = 0f;
            for (int i = IdxScriptsFirst; i <= IdxScriptsLast; i++) scripts += _coreDisp[i];
            if (scripts > 4f)
                Hint(sb, rich, $"Game scripts take {scripts:0.0} ms per frame. F4 Deep Scan names them.");
            if (_counterDisp[CGcAlloc] > 64 * 1024)
                Hint(sb, rich, $"Scripts create {_counterDisp[CGcAlloc] / 1024:0} KB of garbage per frame; garbage collection then causes stutters.");
            if (_treeCount > 100_000 && _treeDist > 1500f)
                Hint(sb, rich, $"{_treeCount:N0} terrain trees drawn up to {_treeDist:0} m. Lower 'Tree draw distance' in Options > Graphics (try 1000 m) and watch FPS here.");
            if (_coreDisp[IdxEditor] > 4f)
                Hint(sb, rich, $"The Unity Editor itself uses {_coreDisp[IdxEditor]:0.0} ms (Scene view, Inspector, Hierarchy). Maximize the Game view (Shift+Space) or close the Scene view while testing FPS.");
            if (sb.Length > start)
                sb.Insert(start, rich ? "<b><color=#FFC040>Advice</color></b>\n" : "Advice:\n");
        }

        static void Hint(StringBuilder sb, bool rich, string text)
        {
            if (rich) sb.Append("  <color=#FFD080>• ").Append(text).AppendLine("</color>");
            else sb.Append("  - ").AppendLine(text);
        }

        float OnePercentLowFps()
        {
            if (_historyCount < 10) return 0f;
            var tmp = new float[_historyCount];   // 4x a second at most, only in Full mode
            Array.Copy(_history, tmp, _historyCount);
            Array.Sort(tmp);
            float worst = tmp[Mathf.Clamp(Mathf.FloorToInt(_historyCount * 0.99f), 0, _historyCount - 1)];
            return 1000f / Mathf.Max(0.01f, worst);
        }

        static string Ms(double ms) => ms > 0.0001 ? ms.ToString("0.0") : "n/a";
        static string ColorFor(float ms) => ms <= 17f ? "#60FF80" : ms <= 34f ? "#FFD040" : "#FF5050";

        // ------------------------------------------------------------------ deep scan + reports

        void FinishDeepScan()
        {
            string path = WriteReport($"perf_{DateTime.Now:yyyyMMdd_HHmmss}.txt", true);
            var sb = new StringBuilder();
            sb.AppendLine($"<b>Deep Scan done</b> ({_deep.Frames} frames). Slowest game scripts, ms/frame:");
            foreach (var r in _deep.Results(true, 6))
                sb.Append("  <color=#FFD080>").Append(r.AvgMs.ToString("0.00").PadLeft(6)).Append("</color> (worst ").Append(r.MaxMs.ToString("0.0")).Append(")  ").AppendLine(r.Name);
            sb.AppendLine("Slowest engine systems:");
            foreach (var r in _deep.Results(false, 6))
                sb.Append("  <color=#FFD080>").Append(r.AvgMs.ToString("0.00").PadLeft(6)).Append("</color>  ").AppendLine(r.Name);
            if (path != null) sb.Append("<color=#909090>Full report: ").Append(path).Append("</color>");
            _deepText = sb.ToString();
        }

        string WriteReport(string fileName, bool includeDeep)
        {
            if (_frameCount < WarmupFrames) return null;
            var sb = new StringBuilder(8192);
            sb.AppendLine("SMILE PERFORMANCE REPORT");
            sb.AppendLine("========================");
            PerfReport.AppendSystem(sb);
            sb.AppendLine();
            sb.Append("Average (last 0.25 s): ").Append((1000f / Mathf.Max(0.01f, _dispFrameMs)).ToString("0")).Append(" FPS, ")
              .Append(_dispFrameMs.ToString("0.0")).Append(" ms.  1% low: ").Append(OnePercentLowFps().ToString("0")).AppendLine(" FPS");
            sb.Append("CPU main ").Append(Ms(_cpuMainMs)).Append(" ms, render thread ").Append(Ms(_cpuRenderMs)).Append(" ms, GPU ").Append(Ms(_gpuMs)).AppendLine(" ms");
            sb.Append("Draw calls ").Append(((long)_counterDisp[CDraws]).ToString("N0")).Append(", batches ").Append(((long)_counterDisp[CBatches]).ToString("N0"))
              .Append(", SetPass ").Append(((long)_counterDisp[CSetPass]).ToString("N0")).Append(", triangles ").Append(((long)_counterDisp[CTris]).ToString("N0"))
              .Append(", shadow casters ").AppendLine(((long)_counterDisp[CShadowCasters]).ToString("N0"));
            sb.Append("Garbage per frame ").Append((_counterDisp[CGcAlloc] / 1024.0).ToString("0.0")).Append(" KB, GC heap ")
              .Append((_counterDisp[CGcUsed] / 1048576.0).ToString("0")).AppendLine(" MB");
            sb.AppendLine();
            sb.AppendLine("Main-thread breakdown (ms/frame, averaged):");
            for (int i = 0; i < s_core.Length; i++)
                if (_core[i].Valid) sb.Append("  ").Append(_coreAvg[i].ToString("0.00").PadLeft(7)).Append("  ").AppendLine(s_core[i].label);
            sb.AppendLine();
            AppendHints(sb, false);
            sb.AppendLine();
            PerfReport.AppendCensus(sb, out int shadowLights);
            if (shadowLights > 8) sb.Append("  - ").Append(shadowLights).AppendLine(" realtime lights cast shadows: each one renders the nearby world again into a shadow map.");
            sb.AppendLine();
            sb.Append("Spikes caught: ").Append(_spikeTotal).AppendLine(" (last ones first)");
            for (int k = 0; k < _spikeCount; k++)
            {
                var s = _spikes[(_spikeHead - 1 - k + MaxSpikes) % MaxSpikes];
                sb.Append("  t=").Append(s.Time.ToString("0.0")).Append("s  ").Append(s.FrameMs.ToString("0")).Append(" ms (avg ")
                  .Append(s.AvgMs.ToString("0")).Append(")  draws ").Append(s.Draws.ToString("N0")).Append("  garbage ")
                  .Append((s.GcBytes / 1024).ToString("N0")).Append(" KB  -> ").AppendLine(s.Culprit);
            }
            if (includeDeep && _deepPlain != null)
            {
                sb.AppendLine();
                sb.Append(_deepPlain);
            }
            else if (includeDeep && _deep.Frames > 0)
            {
                sb.AppendLine();
                sb.Append("DEEP SCAN: ").Append(_deep.Frames).Append(" frames, ").Append(_deep.RecorderCount.ToString("N0")).AppendLine(" markers. Times include child markers.");
                sb.AppendLine("Game scripts by average cost:");
                PerfDeepScan.AppendTable(sb, _deep.Results(true, 30), false);
                sb.AppendLine("Engine systems by average cost:");
                PerfDeepScan.AppendTable(sb, _deep.Results(false, 40), false);
                sb.AppendLine("Worst single frames (hitch hunters):");
                PerfDeepScan.AppendTable(sb, _deep.WorstFrames(25), true);
            }
            string path = PerfReport.Write(fileName, sb.ToString());
            if (path != null) _lastReportPath = path;
            return path;
        }

        // ------------------------------------------------------------------ overlay drawing

        void PushGraph(float frameMs)
        {
            if (_mode == OverlayMode.Hidden) return;
            if (_graph == null)
            {
                _graph = new Texture2D(GraphWidth, GraphHeight, TextureFormat.RGBA32, false) { filterMode = FilterMode.Point, wrapMode = TextureWrapMode.Clamp };
                _graphPixels = new Color32[GraphWidth * GraphHeight];
                var bg = new Color32(0, 0, 0, 0);
                for (int i = 0; i < _graphPixels.Length; i++) _graphPixels[i] = bg;
            }
            int bar = Mathf.Clamp(Mathf.RoundToInt(frameMs / GraphMaxMs * GraphHeight), 1, GraphHeight);
            int line60 = Mathf.RoundToInt(16.7f / GraphMaxMs * GraphHeight), line30 = Mathf.RoundToInt(33.3f / GraphMaxMs * GraphHeight);
            var col = frameMs <= 17f ? new Color32(80, 230, 110, 230) : frameMs <= 34f ? new Color32(250, 200, 60, 230) : new Color32(255, 70, 70, 240);
            var line = new Color32(255, 255, 255, 70);
            var clear = new Color32(0, 0, 0, 0);
            for (int y = 0; y < GraphHeight; y++)
                _graphPixels[y * GraphWidth + _graphHead] = y < bar ? col : (y == line60 || y == line30) ? line : clear;
            _graphHead = (_graphHead + 1) % GraphWidth;
            _graph.SetPixels32(_graphPixels);
            _graph.Apply(false);
        }

        void OnGUI()
        {
            if (_mode == OverlayMode.Hidden || Event.current.type != EventType.Repaint) return;
            if (_style == null)
            {
                _style = new GUIStyle(GUI.skin.label) { richText = true, fontSize = 14, wordWrap = true };
                _style.normal.textColor = Color.white;
                _small = new GUIStyle(_style) { fontSize = 13 };
                _pixel = new Texture2D(1, 1);
                _pixel.SetPixel(0, 0, Color.white);
                _pixel.Apply();
            }

            float scale = Mathf.Max(1f, Screen.height / 1080f);
            var oldMatrix = GUI.matrix;
            GUI.matrix = Matrix4x4.Scale(new Vector3(scale, scale, 1f));
            float screenW = Screen.width / scale;
            float w = _mode == OverlayMode.Full ? 480f : 470f;
            float x = screenW - w - 10f, y = 10f;
            var oldColor = GUI.color;

            _content.text = _compactText;
            float h = _style.CalcHeight(_content, w - 16f);
            Panel(new Rect(x, y, w, h + 8f));
            GUI.Label(new Rect(x + 8f, y + 4f, w - 16f, h), _compactText, _style);
            y += h + 12f;

            if (_mode == OverlayMode.Full)
            {
                if (_graph != null)
                {
                    Panel(new Rect(x, y, w, GraphHeight * 1.2f + 8f));
                    var r = new Rect(x + 8f, y + 4f, w - 16f, GraphHeight * 1.2f);
                    float u = _graphHead / (float)GraphWidth;
                    GUI.DrawTextureWithTexCoords(new Rect(r.x, r.y, r.width * (1f - u), r.height), _graph, new Rect(u, 0f, 1f - u, 1f));
                    GUI.DrawTextureWithTexCoords(new Rect(r.x + r.width * (1f - u), r.y, r.width * u, r.height), _graph, new Rect(0f, 0f, u, 1f));
                    GUI.Label(new Rect(r.x + 2f, r.y, 200f, 18f), "<color=#B0B0B0>frame time (lines: 60 / 30 FPS)</color>", _small);
                    y += GraphHeight * 1.2f + 12f;
                }
                string body = _deepText.Length > 0 ? _deepText + "\n" + _fullText : _fullText;
                _content.text = body;
                h = _small.CalcHeight(_content, w - 16f);
                Panel(new Rect(x, y, w, h + 8f));
                GUI.Label(new Rect(x + 8f, y + 4f, w - 16f, h), body, _small);
            }
            GUI.color = oldColor;
            GUI.matrix = oldMatrix;
        }

        void Panel(Rect r)
        {
            GUI.color = new Color(0f, 0f, 0f, 0.72f);
            GUI.DrawTexture(r, _pixel);
            GUI.color = Color.white;
        }
    }
}
