using System.Collections.Generic;
using System.Linq;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.HighDefinition;
using UnityEngine.SceneManagement;

namespace SmileSurvival.Options
{
    /// <summary>
    /// Applies every option to the running game: an HDRP override Volume (priority 10000) for post / lighting / shadows,
    /// the main camera's HDRP data for DLSS / FSR 2 / STP and anti-aliasing, QualitySettings, screen modes, terrain,
    /// lights, audio categories, survival world rules, permadeath, screenshots and the performance overlay.
    /// Created automatically before the first scene loads and kept across scenes.
    /// </summary>
    [DefaultExecutionOrder(-500)]
    public class OptionsRuntime : MonoBehaviour
    {
        public static OptionsRuntime I { get; private set; }

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        static void Boot()
        {
            if (I) return;
            var go = new GameObject("Smile Options");
            DontDestroyOnLoad(go);
            I = go.AddComponent<OptionsRuntime>();
            OptionsMenu.Ensure();
        }

        Volume volume;
        VolumeProfile profile;
        bool deathHandled;
        readonly Dictionary<AudioSource, (float baseVol, float baseMax, float applied)> audioBase = new Dictionary<AudioSource, (float, float, float)>();
        readonly Dictionary<HDAdditionalLightData, float> lightBase = new Dictionary<HDAdditionalLightData, float>();
        float audioTimer, fpsTimer, fpsAccum, fpsShown, msShown; int fpsFrames;
        bool focused = true;
        float brightness, nightOffset, appliedExposure = float.NaN;

        void Awake()
        {
            I = this;
            BuildVolume();
            SceneManager.sceneLoaded += (s, m) => { StartCoroutine(ApplySoon()); };
            GameOptions.Changed += o => { if (o != null && o.id == "cam_distance") foreach (var c in FindObjectsByType<SmileCharacter.ThirdPersonCamera>()) c.distance = GameOptions.Get("cam_distance"); };
            if (!PlayerPrefs.HasKey("smile.opt.gfx_quality_level")) GameOptions.Set("gfx_quality_level", QualitySettings.GetQualityLevel(), false);
            MigrateLegacy();
        }

        /// <summary>Carry over values from the old 3-option settings screen (smile.volume / sensitivity / uiscale / autosave / continue).</summary>
        static void MigrateLegacy()
        {
            if (PlayerPrefs.GetInt("smile.opt.migrated", 0) == 1) return;
            if (PlayerPrefs.HasKey("smile.volume")) GameOptions.Set("aud_master", PlayerPrefs.GetFloat("smile.volume"), false);
            if (PlayerPrefs.HasKey("smile.sensitivity")) GameOptions.Set("mouse_sens", PlayerPrefs.GetFloat("smile.sensitivity") / 0.15f, false);
            if (PlayerPrefs.HasKey("smile.uiscale")) GameOptions.Set("ui_scale", PlayerPrefs.GetFloat("smile.uiscale"), false);
            if (PlayerPrefs.HasKey("smile.autosave")) { float m = PlayerPrefs.GetFloat("smile.autosave"); GameOptions.Set("save_autosave", m <= 0 ? 0 : m <= 2 ? 1 : m <= 5 ? 2 : m <= 10 ? 3 : 4, false); }
            if (PlayerPrefs.HasKey("smile.continue")) GameOptions.Set("save_continue", PlayerPrefs.GetInt("smile.continue"), false);
            PlayerPrefs.SetInt("smile.opt.migrated", 1);
        }

        System.Collections.IEnumerator Start() { yield return null; ApplyAll(); }
        System.Collections.IEnumerator ApplySoon() { yield return null; yield return null; lightBase.Clear(); audioBase.Clear(); ApplyAll(); }

        void BuildVolume()
        {
            var go = new GameObject("Options Override Volume");
            go.transform.SetParent(transform, false);
            volume = go.AddComponent<Volume>();
            volume.isGlobal = true; volume.priority = 10000f; volume.weight = 1f;
            profile = ScriptableObject.CreateInstance<VolumeProfile>();
            profile.name = "SmileOptionsProfile";
            volume.sharedProfile = profile;
        }

        T V<T>() where T : VolumeComponent
        {
            if (!profile.TryGet<T>(out var c)) { c = profile.Add<T>(false); c.active = true; }
            return c;
        }
        static void P<TV>(VolumeParameter<TV> p, bool on, TV value) { p.overrideState = on; if (on) p.value = value; }

        // ====================================================================== dispatch
        public static void ApplyAll()
        {
            if (!I) return;
            foreach (var g in new[] { "difficulty", "world", "save", "quality", "camera", "volume", "lights", "terrain", "display", "audio", "ui" }) ApplyGroup(g);
        }

        public static void ApplyGroup(string g)
        {
            if (!I) return;
            try
            {
                switch (g)
                {
                    case "preset": GameOptions.ApplyDifficultyPreset(); break;
                    case "gfxpreset": GameOptions.ApplyGraphicsPreset(); break;
                    case "difficulty": I.ApplyDifficulty(); break;
                    case "world": I.ApplyWorld(); break;
                    case "save": I.ApplySave(); break;
                    case "quality": I.ApplyQuality(); break;
                    case "camera": I.ApplyCamera(); break;
                    case "volume": I.ApplyVolume(); break;
                    case "lights": I.ApplyLights(); break;
                    case "terrain": I.ApplyTerrain(); break;
                    case "display": I.ApplyDisplay(); break;
                    case "audio": I.ApplyAudio(); break;
                    case "ui": I.ApplyUI(); break;
                    case "menu": OptionsMenu.Restyle(); break;
                }
            }
            catch (System.Exception e) { Debug.LogWarning($"[Options] applying '{g}' failed: {e.Message}"); }
        }

        // ====================================================================== gameplay
        void ApplyDifficulty()
        {
            var st = SurvivalStats.Instance;
            if (st) st.needsEnabled = GameOptions.On("diff_needs");
        }

        void ApplyWorld()
        {
            var clock = SurvivalClock.Instance;
            if (clock)
            {
                clock.alwaysDay = !GameOptions.On("world_daycycle");
                clock.fixedHour = GameOptions.Get("world_fixedhour");
                clock.timeScale = 1440f / Mathf.Max(1f, GameOptions.Get("world_daylen"));
            }
            var st = SurvivalStats.Instance;
            if (st) st.invincible = GameOptions.On("world_godmode");
        }

        void ApplySave()
        {
            var s = SaveSystem.Instance; if (!s) return;
            float[] mins = { 0, 2, 5, 10, 20 };
            s.autosaveMinutes = mins[Mathf.Clamp(GameOptions.Idx("save_autosave"), 0, 4)];
            s.continueOnStart = GameOptions.On("save_continue");
            PlayerPrefs.SetFloat("smile.autosave", s.autosaveMinutes);
            PlayerPrefs.SetInt("smile.continue", s.continueOnStart ? 1 : 0);
        }

        // ====================================================================== graphics
        void ApplyQuality()
        {
            int lvl = Mathf.Clamp(GameOptions.Idx("gfx_quality_level"), 0, QualitySettings.names.Length - 1);
            if (QualitySettings.GetQualityLevel() != lvl) QualitySettings.SetQualityLevel(lvl, true);
            QualitySettings.globalTextureMipmapLimit = GameOptions.Idx("gfx_textures");
            QualitySettings.anisotropicFiltering = (AnisotropicFiltering)GameOptions.Idx("gfx_aniso");
            float[] bias = { 0.5f, 1f, 1.5f, 2f, 3f };
            QualitySettings.lodBias = bias[Mathf.Clamp(GameOptions.Idx("gfx_lod"), 0, 4)];
            QualitySettings.maximumLODLevel = Mathf.RoundToInt(GameOptions.Get("gfx_lod_max"));
        }

        public static Camera MainCam => Camera.main;

        void ApplyCamera()
        {
            var cam = MainCam;
            if (cam)
            {
                cam.fieldOfView = GameOptions.Get("disp_fov");
                var hd = cam.GetComponent<HDAdditionalCameraData>();
                if (hd)
                {
                    int up = GameOptions.Idx("gfx_upscaler");
                    if (up == 1 && !DlssSupported) up = 2;            // no RTX card: fall back to FSR 2
                    float sharp = GameOptions.Get("gfx_sharpness");
                    hd.allowDynamicResolution = up != 0;
                    hd.allowDeepLearningSuperSampling = up == 1;
                    hd.allowFidelityFX2SuperResolution = up == 2;
                    // DLSS: 0 MaxPerformance, 1 Balanced, 2 MaxQuality, 3 UltraPerformance, 4 DLAA
                    uint[] dlss = { 4, 2, 1, 0, 3 };
                    hd.deepLearningSuperSamplingUseCustomQualitySettings = true;
                    hd.deepLearningSuperSamplingQuality = dlss[Mathf.Clamp(GameOptions.Idx("gfx_dlss"), 0, 4)];
                    hd.deepLearningSuperSamplingUseCustomAttributes = true;
                    hd.deepLearningSuperSamplingUseOptimalSettings = true;
                    hd.deepLearningSuperSamplingSharpening = sharp;
                    // FSR 2: 0 Quality, 1 Balanced, 2 Performance, 3 UltraPerformance
                    hd.fidelityFX2SuperResolutionUseCustomQualitySettings = true;
                    hd.fidelityFX2SuperResolutionQuality = (uint)Mathf.Clamp(GameOptions.Idx("gfx_fsr"), 0, 3);
                    hd.fidelityFX2SuperResolutionUseCustomAttributes = true;
                    hd.fidelityFX2SuperResolutionUseOptimalSettings = true;
                    hd.fidelityFX2SuperResolutionEnableSharpening = sharp > 0.01f;
                    hd.fidelityFX2SuperResolutionSharpening = sharp;
                    hd.fsrOverrideSharpness = true; hd.fsrSharpness = sharp;
                    float scale = up == 3 ? GameOptions.Get("gfx_renderscale") * 100f : 100f;
                    DynamicResolutionHandler.SetDynamicResScaler(() => scale, DynamicResScalePolicyType.ReturnsPercentage);

                    var aa = new[] { HDAdditionalCameraData.AntialiasingMode.None, HDAdditionalCameraData.AntialiasingMode.FastApproximateAntialiasing, HDAdditionalCameraData.AntialiasingMode.SubpixelMorphologicalAntiAliasing, HDAdditionalCameraData.AntialiasingMode.TemporalAntialiasing };
                    hd.antialiasing = up == 3 ? HDAdditionalCameraData.AntialiasingMode.TemporalAntialiasing : aa[Mathf.Clamp(GameOptions.Idx("gfx_aa"), 0, 3)];
                    hd.TAAQuality = (HDAdditionalCameraData.TAAQualityLevel)Mathf.Clamp(GameOptions.Idx("gfx_taa_q"), 0, 2);
                    hd.taaSharpenStrength = sharp;
                }
            }
            foreach (var c in FindObjectsByType<SmileCharacter.ThirdPersonCamera>())
            {
                c.followSharpness = GameOptions.Get("mouse_smooth");
                c.targetOffset = new Vector3(c.targetOffset.x, GameOptions.Get("cam_height"), c.targetOffset.z);
            }
        }

        public static bool DlssSupported
        {
            get
            {
#if ENABLE_NVIDIA && ENABLE_NVIDIA_MODULE
                return HDDynamicResolutionPlatformCapabilities.DLSSDetected;
#else
                return SystemInfo.graphicsDeviceVendor.ToLower().Contains("nvidia");
#endif
            }
        }

        void ApplyVolume()
        {
            int i;
            // shadows
            var sh = V<HDShadowSettings>();
            float[] dist = { 0, 60, 120, 250, 500, 1000 };
            i = GameOptions.Idx("gfx_shadow_dist"); P(sh.maxShadowDistance, i > 0, dist[Mathf.Clamp(i, 0, 5)]);
            i = GameOptions.Idx("gfx_cascades"); P(sh.cascadeShadowSplitCount, i > 0, Mathf.Clamp(i, 1, 4));
            i = GameOptions.Idx("gfx_contact"); P(V<ContactShadows>().enable, i > 0, i == 2);
            i = GameOptions.Idx("gfx_micro"); P(V<MicroShadowing>().enable, i > 0, i == 2);
            // AO / SSR / SSGI   (0 scene, 1 off, 2 low, 3 med, 4 high)
            var ao = V<ScreenSpaceAmbientOcclusion>(); i = GameOptions.Idx("gfx_ao");
            P(ao.intensity, i > 0, i == 1 ? 0f : 1f); P(ao.quality, i > 1, Mathf.Clamp(i - 2, 0, 2));
            var ssr = V<ScreenSpaceReflection>(); i = GameOptions.Idx("gfx_ssr");
            P(ssr.enabledTransparent, i > 0, i > 1);
            P(ssr.enabled, i > 0, i > 1); P(ssr.quality, i > 1, Mathf.Clamp(i - 2, 0, 2));
            var gi = V<GlobalIllumination>(); i = GameOptions.Idx("gfx_ssgi");
            P(gi.enable, i > 0, i > 1); P(gi.quality, i > 1, Mathf.Clamp(i - 2, 0, 2));
            // atmosphere
            var fog = V<Fog>();
            i = GameOptions.Idx("gfx_volfog"); P(fog.enableVolumetricFog, i > 0, i > 1); P(fog.quality, i > 1, Mathf.Clamp(i - 2, 0, 2));
            i = GameOptions.Idx("gfx_fog"); P(fog.enabled, i > 0, i == 2);
            i = GameOptions.Idx("gfx_clouds"); P(V<VolumetricClouds>().enable, i > 0, i == 2);
            // post
            float[] bloom = { 0, 0, 0.08f, 0.2f, 0.4f }; i = GameOptions.Idx("gfx_bloom"); P(V<Bloom>().intensity, i > 0, bloom[Mathf.Clamp(i, 0, 4)]);
            float[] mb = { 0, 0, 0.25f, 0.5f, 1f }; i = GameOptions.Idx("gfx_motionblur"); P(V<MotionBlur>().intensity, i > 0, mb[Mathf.Clamp(i, 0, 4)]);
            i = GameOptions.Idx("gfx_dof"); P(V<DepthOfField>().focusMode, i == 1, DepthOfFieldMode.Off);
            float[] grain = { 0, 0, 0.2f, 0.55f }; i = GameOptions.Idx("gfx_grain"); P(V<FilmGrain>().intensity, i > 0, grain[Mathf.Clamp(i, 0, 3)]);
            float[] ca = { 0, 0, 0.1f, 0.35f }; i = GameOptions.Idx("gfx_chroma"); P(V<ChromaticAberration>().intensity, i > 0, ca[Mathf.Clamp(i, 0, 3)]);
            float[] vig = { 0, 0, 0.2f, 0.42f }; i = GameOptions.Idx("gfx_vignette"); P(V<Vignette>().intensity, i > 0, vig[Mathf.Clamp(i, 0, 3)]);
            i = GameOptions.Idx("gfx_flare"); P(V<ScreenSpaceLensFlare>().intensity, i > 0, i == 2 ? 0.3f : 0f);   // 30 %: full strength washed the screen yellow when facing the sun
            // picture
            var adj = V<ColorAdjustments>();
            float br = GameOptions.Get("disp_bright"), con = GameOptions.Get("disp_contrast"), sat = GameOptions.Get("disp_saturation");
            int filter = GameOptions.Idx("disp_filter");
            if (filter == 4) { sat = -100f; con += 15f; }
            if (filter == 3) { sat += 20f; con += 10f; }
            brightness = br; ApplyExposure();
            P(adj.contrast, Mathf.Abs(con) > 0.01f, con);
            P(adj.saturation, Mathf.Abs(sat) > 0.01f, sat);
            Color tint = filter == 1 ? new Color(1f, 0.93f, 0.82f) : filter == 2 ? new Color(0.84f, 0.93f, 1f) : filter == 3 ? new Color(0.92f, 0.85f, 1f) : Color.white;
            P(adj.colorFilter, filter != 0 && filter != 4, tint);
            var wb = V<WhiteBalance>(); P(wb.temperature, filter == 1 || filter == 2, filter == 1 ? 18f : -18f);
            float g = GameOptions.Get("disp_gamma");
            P(V<LiftGammaGain>().gamma, Mathf.Abs(g) > 0.001f, new Vector4(1f, 1f, 1f, g));
            ApplyColorBlind(V<ChannelMixer>(), GameOptions.Idx("ui_colorblind"));
        }

        void ApplyExposure()
        {
            float e = brightness + nightOffset;
            P(V<ColorAdjustments>().postExposure, Mathf.Abs(e) > 0.001f, e);
            appliedExposure = e;
        }

        static void ApplyColorBlind(ChannelMixer m, int mode)
        {
            bool on = mode > 0;
            // corrective mixes: push the hue difference the eye can't see into a channel it can
            float rr = 100, rg = 0, rb = 0, gr = 0, gg = 100, gb = 0, br = 0, bg = 0, bb = 100;
            if (mode == 1) { rr = 120; rg = -20; br = 70; bg = -70; }                 // protanopia
            else if (mode == 2) { rr = 110; rg = -10; gg = 90; gr = 10; br = 70; bg = -70; } // deuteranopia
            else if (mode == 3) { rb = -50; rg = 50; gb = 40; gg = 60; }              // tritanopia
            P(m.redOutRedIn, on, rr); P(m.redOutGreenIn, on, rg); P(m.redOutBlueIn, on, rb);
            P(m.greenOutRedIn, on, gr); P(m.greenOutGreenIn, on, gg); P(m.greenOutBlueIn, on, gb);
            P(m.blueOutRedIn, on, br); P(m.blueOutGreenIn, on, bg); P(m.blueOutBlueIn, on, bb);
        }

        void ApplyLights()
        {
            int[] res = { 512, 1024, 2048, 4096 };
            float mul = GameOptions.Get("gfx_lights");
            foreach (var l in FindObjectsByType<HDAdditionalLightData>())
            {
                var light = l.GetComponent<Light>(); if (!light) continue;
                if (light.type == LightType.Directional) { l.SetShadowResolution(res[Mathf.Clamp(GameOptions.Idx("gfx_shadow_res"), 0, 3)]); continue; }
                if (!lightBase.TryGetValue(l, out var b)) { b = l.fadeDistance; lightBase[l] = b; }
                l.fadeDistance = b * mul;
            }
        }

        void ApplyTerrain()
        {
            float[] pixErr = { 12, 7, 4, 2 }, basemap = { 300, 600, 1000, 2000 };
            int q = Mathf.Clamp(GameOptions.Idx("gfx_terrain_q"), 0, 3);
            foreach (var t in Terrain.activeTerrains)
            {
                if (!t) continue;
                t.detailObjectDistance = GameOptions.Get("gfx_grass_dist");
                t.detailObjectDensity = GameOptions.Get("gfx_grass_density");
                t.treeDistance = GameOptions.Get("gfx_tree_dist");
                t.treeBillboardDistance = GameOptions.Get("gfx_billboard");
                t.heightmapPixelError = pixErr[q];
                t.basemapDistance = basemap[q];
            }
        }

        // ====================================================================== display
        static List<Resolution> resList;
        static List<Resolution> Resolutions()
        {
            if (resList != null) return resList;
            resList = Screen.resolutions
                .GroupBy(r => (r.width, r.height, hz: Mathf.RoundToInt((float)r.refreshRateRatio.value)))
                .Select(g => g.First())
                .OrderByDescending(r => r.width * r.height).ThenByDescending(r => r.refreshRateRatio.value).ToList();
            return resList;
        }
        public static string[] ResolutionNames()
        {
            var list = new List<string> { $"DESKTOP ({Display.main.systemWidth}×{Display.main.systemHeight})" };
            list.AddRange(Resolutions().Select(r => $"{r.width}×{r.height}  {Mathf.RoundToInt((float)r.refreshRateRatio.value)} Hz"));
            return list.ToArray();
        }
        public static string[] MonitorNames()
        {
            var infos = new List<DisplayInfo>(); Screen.GetDisplayLayout(infos);
            if (infos.Count == 0) return new[] { "PRIMARY" };
            return infos.Select((d, n) => $"{n + 1}: {(string.IsNullOrEmpty(d.name) ? "DISPLAY" : d.name.ToUpper())}  {d.width}×{d.height}").ToArray();
        }
        public static bool HdrAvailable => HDROutputSettings.main != null && HDROutputSettings.main.available;

        void ApplyDisplay()
        {
            QualitySettings.vSyncCount = Mathf.Clamp(GameOptions.Idx("disp_vsync"), 0, 2);
            int[] fps = { -1, 30, 60, 75, 90, 120, 144, 165, 240 };
            Application.targetFrameRate = fps[Mathf.Clamp(GameOptions.Idx("disp_fps"), 0, 8)];
            Application.runInBackground = GameOptions.On("disp_bg");
            if (HdrAvailable && HDROutputSettings.main.HDRModeChangeRequested == false && HDROutputSettings.main.active != GameOptions.On("disp_hdr"))
                HDROutputSettings.main.RequestHDRModeChange(GameOptions.On("disp_hdr"));
#if !UNITY_EDITOR
            var modes = new[] { FullScreenMode.ExclusiveFullScreen, FullScreenMode.FullScreenWindow, FullScreenMode.Windowed };
            var mode = modes[Mathf.Clamp(GameOptions.Idx("disp_mode"), 0, 2)];
            int ri = GameOptions.Idx("disp_res");
            var list = Resolutions();
            if (ri <= 0 || ri > list.Count) Screen.SetResolution(Display.main.systemWidth, Display.main.systemHeight, mode);
            else { var r = list[ri - 1]; Screen.SetResolution(r.width, r.height, mode, r.refreshRateRatio); }
            var infos = new List<DisplayInfo>(); Screen.GetDisplayLayout(infos);
            int mi = GameOptions.Idx("disp_monitor");
            if (mi >= 0 && mi < infos.Count && !infos[mi].Equals(Screen.mainWindowDisplayInfo)) Screen.MoveMainWindowTo(infos[mi], Vector2Int.zero);
#endif
        }

        // ====================================================================== audio
        void ApplyAudio()
        {
            float master = GameOptions.Get("aud_master");
            if (GameOptions.On("aud_mute") || (!focused && GameOptions.On("aud_mute_bg"))) master = 0f;
            AudioListener.volume = master;
            audioTimer = 0f;
        }

        static string Category(AudioSource s)
        {
            var n = s.gameObject.name.ToLower(); var clip = s.clip ? s.clip.name.ToLower() : "";
            if (n == "ui sfx" || s.GetComponentInParent<UI.SurvivalUI>() || s.GetComponentInParent<Canvas>()) return "aud_ui";
            foreach (var c in s.GetComponents<MonoBehaviour>()) { if (!c) continue; var tn = c.GetType().Name; if (tn.Contains("Voice") || tn.Contains("Talk")) return "aud_voice"; }
            if (n.Contains("voice") || clip.Contains("voice")) return "aud_voice";
            if (n.Contains("music") || clip.Contains("music") || clip.Contains("theme") || clip.Contains("soundtrack") || (s.loop && s.spatialBlend < 0.3f && !n.Contains("wind"))) return "aud_music";
            if (s.loop) return "aud_ambient";
            return "aud_sfx";
        }

        void UpdateAudioCategories()
        {
            float[] distMul = { 0.6f, 1f, 1.6f };
            float dm = distMul[Mathf.Clamp(GameOptions.Idx("aud_dist"), 0, 2)];
            foreach (var s in FindObjectsByType<AudioSource>())
            {
                if (!s) continue;
                float mul = GameOptions.Get(Category(s));
                if (!audioBase.TryGetValue(s, out var b) || !Mathf.Approximately(s.volume, b.applied)) b = (s.volume, audioBase.TryGetValue(s, out var o) ? o.baseMax : s.maxDistance, -1f);
                float v = b.baseVol * mul;
                s.volume = v; s.maxDistance = b.baseMax * dm;
                audioBase[s] = (b.baseVol, b.baseMax, s.volume);
            }
        }

        void OnApplicationFocus(bool f) { focused = f; ApplyAudio(); }

        // ====================================================================== interface
        void ApplyUI()
        {
            GameSettings.Apply();
            var canvas = GameObject.Find("Survival Canvas");
            var hud = canvas ? canvas.transform.Find("HUD") : null;
            if (hud)
            {
                var cg = hud.GetComponent<CanvasGroup>();
                if (!cg) cg = hud.gameObject.AddComponent<CanvasGroup>();   // (no ?? - Unity fake-null)
                cg.alpha = GameOptions.On("ui_hud") ? GameOptions.Get("ui_opacity") : 0f;
            }
            Hints.Enabled = GameOptions.On("ui_tips");
        }

        public static string Temp(float c, string fmt = "0.0") => GameOptions.Idx("ui_temp") == 1 ? (c * 1.8f + 32f).ToString(fmt) + "°F" : c.ToString(fmt) + "°C";
        public static string TempDelta(float c, string fmt = "+0.0;-0.0") => GameOptions.Idx("ui_temp") == 1 ? (c * 1.8f).ToString(fmt) + " °F" : c.ToString(fmt) + " °C";
        public static string Clock(float hour)
        {
            int h = (int)hour, m = (int)((hour % 1f) * 60f);
            if (GameOptions.Idx("ui_clock") == 0) return $"{h:00}:{m:00}";
            int h12 = h % 12 == 0 ? 12 : h % 12; return $"{h12}:{m:00} {(h < 12 ? "AM" : "PM")}";
        }
        public static float ToastLife => 5f * GameOptions.Get("ui_toast_time");

        // ====================================================================== per-frame
        void Update()
        {
            // performance overlay
            fpsAccum += Time.unscaledDeltaTime; fpsFrames++; fpsTimer += Time.unscaledDeltaTime;
            if (fpsTimer >= 0.5f) { fpsShown = fpsFrames / fpsAccum; msShown = fpsAccum / fpsFrames * 1000f; fpsTimer = fpsAccum = 0f; fpsFrames = 0; }

            // SCUM-style time rules: faster nights and night-time darkness
            var clock = SurvivalClock.Instance;
            if (clock)
            {
                float baseScale = 1440f / Mathf.Max(1f, GameOptions.Get("world_daylen"));
                float nightRate = GameOptions.On("world_daycycle") && clock.IsNight ? GameOptions.Get("world_nightspeed") : 1f;
                var survivor = SurvivalStats.Instance;
                clock.timeScale = baseScale * nightRate * (survivor && survivor.resting ? 8f : 1f);
                float h = clock.hour;
                float night = clock.alwaysDay ? 0f : Mathf.Clamp01(Mathf.Max(Mathf.InverseLerp(19.5f, 21.5f, h), Mathf.InverseLerp(6.5f, 4.5f, h)));
                float target = -2.5f * GameOptions.Get("world_nightdark") * night;
                nightOffset = Mathf.MoveTowards(nightOffset, target, Time.unscaledDeltaTime * 1.5f);
            }
            else nightOffset = 0f;
            if (float.IsNaN(appliedExposure) || Mathf.Abs(brightness + nightOffset - appliedExposure) > 0.005f) ApplyExposure();

            audioTimer -= Time.unscaledDeltaTime;
            if (audioTimer <= 0f) { audioTimer = 1f; UpdateAudioCategories(); }

            // permadeath
            var st = SurvivalStats.Instance;
            if (st && st.dead && !deathHandled)
            {
                deathHandled = true;
                if (GameOptions.On("world_permadeath"))
                {
                    SaveSystem.Delete(SaveSystem.AutoSlot); SaveSystem.Delete(SaveSystem.QuickSlot);
                    foreach (var s in SaveSystem.ManualSlots) SaveSystem.Delete(s);
                    UI.SurvivalUI.Instance?.ToastC("PERMADEATH - all saves erased", new Color(1f, 0.25f, 0.4f));
                }
            }
            if (st && !st.dead) deathHandled = false;

            if (SmileInput.Down("screenshot"))
            {
                var dir = System.IO.Path.Combine(Application.persistentDataPath, "Screenshots");
                System.IO.Directory.CreateDirectory(dir);
                var path = System.IO.Path.Combine(dir, "smile_" + System.DateTime.Now.ToString("yyyyMMdd_HHmmss") + ".png");
                ScreenCapture.CaptureScreenshot(path);
                UI.SurvivalUI.Instance?.Toast("Screenshot saved");
            }
        }

        GUIStyle fpsStyle;
        void OnGUI()
        {
            int mode = GameOptions.Idx("disp_counter"); if (mode == 0) return;
            if (fpsStyle == null) { fpsStyle = new GUIStyle(GUI.skin.label) { fontSize = 15, fontStyle = FontStyle.Bold, richText = true }; }
            string c = fpsShown >= 55 ? "#00F0FF" : fpsShown >= 30 ? "#FFE14D" : "#FF2E99";
            string txt = $"<color={c}>{fpsShown:0} FPS</color>";
            if (mode >= 2) txt += $"  <color=#9FB4D0>{msShown:0.0} ms</color>";
            if (mode >= 3)
            {
                string[] ups = { "NATIVE", "DLSS", "FSR 2", "STP/TAAU" };
                int up = GameOptions.Idx("gfx_upscaler");
                txt += $"\n<color=#9FB4D0>{Screen.width}×{Screen.height}  ·  {ups[Mathf.Clamp(up, 0, 3)]}  ·  {QualitySettings.names[QualitySettings.GetQualityLevel()]}</color>";
                txt += $"\n<color=#5C6F8A>{SystemInfo.graphicsDeviceName}  ·  {System.GC.GetTotalMemory(false) / 1048576} MB</color>";
            }
            var r = new Rect(14, 10, 640, 70);
            var shadow = new Rect(r.x + 1, r.y + 1, r.width, r.height);
            GUI.color = new Color(0, 0, 0, 0.8f); GUI.Label(shadow, System.Text.RegularExpressions.Regex.Replace(txt, "<.*?>", ""), fpsStyle);
            GUI.color = Color.white; GUI.Label(r, txt, fpsStyle);
        }
    }
}
