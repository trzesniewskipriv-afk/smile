using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;

namespace SmileSurvival.Options
{
    public enum OptKind { Toggle, Slider, Choice, Key, Button }

    /// <summary>One entry of the options menu. Values are floats (choices store their index, toggles 0/1).</summary>
    public class Opt
    {
        public string id, tab, section, label, desc, group, fmt;
        public OptKind kind;
        public float def, min, max = 1f, step = 0.01f;
        public string[] choices;
        public Func<string[]> dynChoices;
        public Action onClick;
        public Func<bool> visible;
        public bool needsConfirm;            // display changes: "keep these settings?" countdown
        public string[] Choices => dynChoices != null ? dynChoices() : choices;
    }

    /// <summary>
    /// The whole option set (≈150 entries across 6 tabs). Stored in PlayerPrefs ("smile.opt.&lt;id&gt;"), applied live by OptionsRuntime.
    /// Gameplay code reads values through GameOptions.Get / the Difficulty helpers.
    /// </summary>
    public static class GameOptions
    {
        // World settings (SCUM-style single-player "server settings")
        public const string TabDifficulty = "DIFFICULTY", TabMetabolism = "METABOLISM", TabDamage = "DAMAGE", TabWildlife = "WILDLIFE", TabWorld = "TIME & WORLD", TabSaving = "SAVING";
        // Settings
        public const string TabGame = "GAME", TabControls = "CONTROLS", TabGraphics = "GRAPHICS", TabDisplay = "DISPLAY", TabAudio = "AUDIO";
        public static readonly string[] WorldTabs = { TabDifficulty, TabMetabolism, TabDamage, TabWildlife, TabWorld, TabSaving };
        public static readonly string[] SettingsTabs = { TabGame, TabControls, TabGraphics, TabDisplay, TabAudio };

        static readonly List<Opt> all = new List<Opt>();
        static readonly Dictionary<string, Opt> byId = new Dictionary<string, Opt>();
        static readonly Dictionary<string, float> cache = new Dictionary<string, float>();
        public static IReadOnlyList<Opt> All { get { Init(); return all; } }
        public static event Action<Opt> Changed;
        static bool inited, suppressPreset;

        public static Opt Find(string id) { Init(); byId.TryGetValue(id, out var o); return o; }

        public static float Get(string id)
        {
            Init();
            if (cache.TryGetValue(id, out var v)) return v;
            if (!byId.TryGetValue(id, out var o)) return 0f;
            v = PlayerPrefs.GetFloat("smile.opt." + id, o.def);
            cache[id] = v; return v;
        }
        public static bool On(string id) => Get(id) > 0.5f;
        public static int Idx(string id) => Mathf.RoundToInt(Get(id));

        public static void Set(string id, float v, bool apply = true)
        {
            Init();
            if (!byId.TryGetValue(id, out var o)) return;
            if (o.kind == OptKind.Slider) v = Mathf.Clamp(o.step > 0 ? Mathf.Round(v / o.step) * o.step : v, o.min, o.max);
            else if (o.kind == OptKind.Choice) { var n = o.Choices?.Length ?? 1; v = Mathf.Clamp(Mathf.Round(v), 0, Mathf.Max(0, n - 1)); }
            else if (o.kind == OptKind.Toggle) v = v > 0.5f ? 1f : 0f;
            cache[id] = v; PlayerPrefs.SetFloat("smile.opt." + id, v);
            if (!suppressPreset && o.group == "difficulty" && id != "diff_preset" && Idx("diff_preset") != 5) { suppressPreset = true; Set("diff_preset", 5, false); suppressPreset = false; }
            if (apply) OptionsRuntime.ApplyGroup(o.group);
            Changed?.Invoke(o);
        }

        public static void ResetTab(string tab)
        {
            Init();
            foreach (var o in all) if (o.tab == tab && o.kind != OptKind.Button && o.kind != OptKind.Key) { cache.Remove(o.id); PlayerPrefs.DeleteKey("smile.opt." + o.id); }
            if (tab == TabControls) SmileInput.ResetAll();
            PlayerPrefs.Save();
            OptionsRuntime.ApplyAll();
        }
        public static void SaveNow() => PlayerPrefs.Save();

        // ------------------------------------------------------------------ definition helpers
        static string T, S;
        static Opt Add(Opt o) { o.tab = T; o.section = S; all.Add(o); byId[o.id] = o; return o; }
        static Opt Tog(string id, string label, bool def, string group, string desc) => Add(new Opt { id = id, label = label, kind = OptKind.Toggle, def = def ? 1 : 0, group = group, desc = desc });
        static Opt Sld(string id, string label, float def, float min, float max, float step, string fmt, string group, string desc) => Add(new Opt { id = id, label = label, kind = OptKind.Slider, def = def, min = min, max = max, step = step, fmt = fmt, group = group, desc = desc });
        static Opt Ch(string id, string label, int def, string[] choices, string group, string desc) => Add(new Opt { id = id, label = label, kind = OptKind.Choice, def = def, choices = choices, group = group, desc = desc });
        static Opt Btn(string id, string label, Action click, string desc) => Add(new Opt { id = id, label = label, kind = OptKind.Button, onClick = click, desc = desc });
        static Opt Key(string actionId, string label, string desc) => Add(new Opt { id = "key." + actionId, label = label, kind = OptKind.Key, desc = desc, group = "input" });

        static readonly string[] OffOn = { "OFF", "ON" };
        static readonly string[] Quality4 = { "LOW", "MEDIUM", "HIGH", "ULTRA" };
        static readonly string[] SceneQ = { "SCENE DEFAULT", "OFF", "LOW", "MEDIUM", "HIGH" };

        static void Init()
        {
            if (inited) return; inited = true;

            // ################################################################ WORLD SETTINGS (SCUM-style "server settings" for your single-player world)
            T = TabDifficulty;
            S = "PRESET";
            Ch("diff_preset", "Difficulty", 2, new[] { "STORY", "EASY", "NORMAL", "HARD", "HARDCORE", "CUSTOM" }, "preset",
               "Sets every survival rule in World Settings at once. Change any single rule and the difficulty becomes CUSTOM.");
            S = "RULES";
            Tog("diff_needs", "Survival needs", true, "difficulty", "Hunger, thirst, temperature and fatigue drain over time. Off = needs stay full (exploration / building).");
            Tog("world_permadeath", "Permadeath", false, "difficulty", "Death deletes ALL save files. For the brave.");
            Tog("world_godmode", "Invincible (testing)", false, "world", "Alex can't die. Same as F10.");
            Sld("diff_xp", "Experience gain", 1, 0.25f, 3f, 0.05f, "mul", "difficulty", "Multiplier for XP and skill training.");

            T = TabMetabolism;
            S = "NEEDS";
            Sld("diff_hunger", "Hunger rate", 1, 0.2f, 2.5f, 0.05f, "mul", "difficulty", "How fast Alex burns calories.");
            Sld("diff_thirst", "Thirst rate", 1, 0.2f, 2.5f, 0.05f, "mul", "difficulty", "How fast Alex loses water. Sweating in heat speeds it up further.");
            Sld("diff_fatigue", "Fatigue rate", 1, 0.2f, 2.5f, 0.05f, "mul", "difficulty", "How fast Alex gets tired and needs sleep.");
            Sld("diff_cold", "Cold & heat severity", 1, 0.2f, 2.5f, 0.05f, "mul", "difficulty", "How quickly body temperature follows the weather.");
            S = "BODY";
            Sld("diff_stamina", "Stamina drain", 1, 0.3f, 2f, 0.05f, "mul", "difficulty", "Stamina used while sprinting.");
            Sld("diff_regen", "Health regeneration", 1, 0.2f, 3f, 0.05f, "mul", "difficulty", "Natural healing while fed, watered and not bleeding.");

            T = TabDamage;
            S = "INJURIES";
            Sld("diff_bleed", "Bleeding & poison damage", 1, 0.2f, 2.5f, 0.05f, "mul", "difficulty", "Damage from wounds and food poisoning.");
            Sld("diff_condition", "Starvation & exposure damage", 1, 0.2f, 2.5f, 0.05f, "mul", "difficulty", "Damage from hunger, dehydration, hypothermia and heatstroke.");
            Sld("diff_fall", "Fall damage", 1, 0f, 2.5f, 0.05f, "mul", "difficulty", "0 = no fall damage.");
            S = "COMBAT";
            Sld("diff_enemy_dmg", "Animal damage to Alex", 1, 0.1f, 3f, 0.05f, "mul", "difficulty", "How hard wolves, boars and other animals hit.");
            Sld("diff_player_dmg", "Alex's melee damage", 1, 0.25f, 3f, 0.05f, "mul", "difficulty", "Damage dealt with fists, knives, axes and spears.");
            S = "ITEMS";
            Sld("diff_wear", "Tool & weapon wear", 1, 0f, 3f, 0.05f, "mul", "difficulty", "Durability lost per use. 0 = unbreakable.");
            Sld("diff_spoil", "Food spoilage speed", 1, 0f, 3f, 0.05f, "mul", "difficulty", "How fast food rots. 0 = never.");

            T = TabWildlife;
            S = "ANIMALS";
            Sld("diff_awareness", "Animal awareness", 1, 0.3f, 2.5f, 0.05f, "mul", "difficulty", "Distance at which animals notice Alex.");
            Sld("diff_courage", "Animal aggression", 1, 0.2f, 2f, 0.05f, "mul", "difficulty", "Higher = predators keep fighting longer before fleeing.");
            Sld("diff_animals", "Animal population", 1, 0f, 3f, 0.25f, "mul", "difficulty", "Max animals alive around Alex per spawner. 0 = no hostile spawns.");

            T = TabWorld;
            S = "TIME OF DAY";
            Tog("world_daycycle", "Day / night cycle", true, "world", "Off = the clock is frozen at the hour below.");
            Sld("world_daylen", "Day length", 72, 10, 240, 2, "min", "world", "Real minutes per in-game day.").visible = () => On("world_daycycle");
            Sld("world_nightspeed", "Night speed", 1f, 0.25f, 4f, 0.25f, "mul", "world", "How fast time passes at night compared to the day. ×2 = nights go by twice as fast.").visible = () => On("world_daycycle");
            Sld("world_fixedhour", "Frozen time of day", 12, 6, 20, 0.5f, "hour", "world", "Hour used when the day / night cycle is off.").visible = () => !On("world_daycycle");
            Sld("world_nightdark", "Night-time darkness", 0f, -1f, 1f, 0.05f, "signedpct", "world", "Darker or brighter nights. +100% = pitch black without a light, -100% = bright moonlight.");
            S = "RESOURCES";
            Sld("world_loot_respawn", "Container loot respawn time", 1f, 0.25f, 4f, 0.25f, "mul", "world", "Game hours until emptied crates and lockers refill, relative to normal.");
            Sld("world_regrow", "Resource regrowth time", 1f, 0.25f, 4f, 0.25f, "mul", "world", "Game hours until trees, bushes and rocks grow back, relative to normal.");

            T = TabSaving;
            S = "SAVING";
            Ch("save_autosave", "Autosave", 2, new[] { "OFF", "2 MIN", "5 MIN", "10 MIN", "20 MIN" }, "save", "How often the game saves to the autosave slot.");
            Tog("save_continue", "Continue last save on start", true, "save", "Start straight into your latest save.");
            Tog("save_onquit", "Autosave when quitting", true, "save", "Writes the autosave slot when you quit from the menu.");
            Tog("save_quickkeys", "Quicksave / quickload keys", true, "save", "Enable the quicksave and quickload hotkeys (see Controls).");

            // ################################################################ SETTINGS
            T = TabGame;
            S = "HUD";
            Tog("ui_hud", "Show HUD", true, "ui", "Hide everything for screenshots and cinematic play.");
            Sld("ui_scale", "Interface size", 1f, 0.7f, 1.4f, 0.05f, "pct", "ui", "Scale of the HUD and inventory windows.");
            Sld("ui_opacity", "HUD opacity", 1f, 0.2f, 1f, 0.05f, "pct", "ui", "Makes HUD bars and hotbar see-through.");
            Sld("ui_toast_time", "Notification duration", 1f, 0.5f, 3f, 0.1f, "mul", "ui", "How long pop-up messages stay.");
            Tog("ui_tips", "Show tips", true, "ui", "Helpful hints the first time you do something.");
            Btn("ui_tips_reset", "Reset tips", () => { Hints.ResetAll(); OptionsMenu.ToastStatic("Tips reset - Alex forgot everything again"); }, "Show all tips again.");
            S = "CAMERA";
            Sld("disp_fov", "Field of view", 60, 45, 100, 1, "deg", "camera", "Vertical field of view.");
            Sld("cam_distance", "Camera distance", 4.5f, 1.5f, 10f, 0.1f, "m", "camera", "How far the camera sits behind Alex.");
            Sld("cam_height", "Camera height", 1.55f, 1f, 2.4f, 0.05f, "m", "camera", "Pivot height above Alex's feet.");
            Sld("mouse_smooth", "Camera follow smoothing", 20f, 4f, 40f, 1f, "int", "camera", "Lower = floatier, more cinematic camera. Higher = snappier.");
            S = "UNITS";
            Ch("ui_temp", "Temperature", 0, new[] { "CELSIUS", "FAHRENHEIT" }, "ui", "Units used on the HUD and body screen.");
            Ch("ui_clock", "Clock format", 0, new[] { "24 HOUR", "12 HOUR" }, "ui", "Time display.");
            S = "MENU STYLE";
            Ch("ui_accent", "Menu accent colour", 0, new[] { "CYAN", "MAGENTA", "TOXIC GREEN", "SOLAR YELLOW", "ULTRAVIOLET" }, "menu", "Highlight colour of this menu.");
            Sld("ui_menu_scale", "Menu size", 1f, 0.75f, 1.25f, 0.05f, "pct", "menu", "Scale of this menu.");
            Tog("ui_scanlines", "CRT scanlines", true, "menu", "Retro-future scanline overlay on the menu.");
            Tog("ui_glitch", "Glitch effects", true, "menu", "Little glitch flickers on the title and when switching tabs.");
            Tog("ui_menu_pause", "Pause game in menu", true, "menu", "Freeze the world while this menu is open.");
            Tog("ui_menu_blur", "Dim world behind menu", true, "menu", "Darkens the game behind the menu.");
            S = "ACCESSIBILITY";
            Ch("ui_colorblind", "Colour vision", 0, new[] { "NORMAL", "PROTANOPIA", "DEUTERANOPIA", "TRITANOPIA" }, "volume", "Colour-blind friendly world colours.");
            Tog("ui_reduce_flash", "Reduce flashing", false, "menu", "Turns off glitch effects and fast flicker.");

            T = TabControls;
            S = "MOUSE";
            Sld("mouse_sens", "Mouse sensitivity", 1f, 0.1f, 4f, 0.05f, "mul", "camera", "Overall camera turn speed.");
            Sld("mouse_sens_y", "Vertical sensitivity", 1f, 0.3f, 2f, 0.05f, "mul", "camera", "Extra multiplier for up / down.");
            Tog("mouse_invert_y", "Invert vertical", false, "camera", "Push the mouse forward to look down.");
            Tog("mouse_invert_x", "Invert horizontal", false, "camera", "Mirror left / right camera turning.");
            Sld("mouse_zoom", "Scroll zoom speed", 1f, 0f, 3f, 0.1f, "mul", "camera", "0 disables scroll zoom.");
            Tog("mouse_zoom_invert", "Invert scroll zoom", false, "camera", "Scroll up to zoom out.");
            S = "MOVEMENT STYLE";
            Ch("ctl_sprint_mode", "Sprint mode", 0, new[] { "HOLD", "TOGGLE" }, "input", "Toggle: tap once to run, stops when you stop moving.");
            Ch("ctl_crouch_mode", "Crouch mode", 0, new[] { "TOGGLE", "HOLD" }, "input", "Hold: crouch only while the key is down.");
            foreach (var g in new[] { "MOVEMENT", "ACTIONS", "INTERACTION", "MENUS", "HOTBAR", "SYSTEM" })
            {
                S = "KEYS · " + g;
                foreach (var a in SmileInput.Actions) if (a.group == g) Key(a.id, a.label, a.desc + "\nClick a box, then press a key or mouse button. ESC cancels, BACKSPACE clears the slot.");
            }
            S = "RESET";
            Btn("ctl_reset", "Reset all key bindings", () => { SmileInput.ResetAll(); Changed?.Invoke(null); OptionsMenu.ToastStatic("Key bindings reset"); }, "Back to the default layout.");

            T = TabGraphics;
            S = "PRESET";
            Ch("gfx_preset", "Graphics preset", 2, new[] { "LOW", "MEDIUM", "HIGH", "ULTRA", "CUSTOM" }, "gfxpreset", "Sets the quality options below. Changing one of them makes it CUSTOM.");
            Ch("gfx_quality_level", "Render pipeline profile", 0, Array.Empty<string>(), "quality", "The project's HDRP quality levels (separate render settings per level).").dynChoices = () => QualitySettings.names.Select(n => n.ToUpperInvariant()).ToArray();
            S = "UPSCALING & ANTI-ALIASING";
            Ch("gfx_upscaler", "Upscaler", 0, new[] { "OFF (NATIVE)", "NVIDIA DLSS", "AMD FSR 2", "UNITY STP / TAAU" }, "camera",
               "Renders at a lower resolution and reconstructs a sharp image - big FPS boost. DLSS needs an NVIDIA RTX card; FSR 2 runs on any GPU.");
            Ch("gfx_dlss", "DLSS mode", 1, new[] { "DLAA (NATIVE AA)", "QUALITY", "BALANCED", "PERFORMANCE", "ULTRA PERFORMANCE" }, "camera", "DLAA = no upscaling, best anti-aliasing.").visible = () => Idx("gfx_upscaler") == 1;
            Ch("gfx_fsr", "FSR 2 mode", 0, new[] { "QUALITY", "BALANCED", "PERFORMANCE", "ULTRA PERFORMANCE" }, "camera", "Quality renders at 67 %, Performance at 50 %.").visible = () => Idx("gfx_upscaler") == 2;
            Sld("gfx_renderscale", "Render scale", 1f, 0.5f, 1f, 0.01f, "pct", "camera", "Internal resolution for STP / TAAU.").visible = () => Idx("gfx_upscaler") == 3;
            Sld("gfx_sharpness", "Sharpening", 0.5f, 0f, 1f, 0.05f, "pct", "camera", "Counteracts the softness of upscaling and TAA.");
            Ch("gfx_aa", "Anti-aliasing", 3, new[] { "OFF", "FXAA", "SMAA", "TAA" }, "camera", "Ignored while DLSS / FSR are on (they do their own).").visible = () => Idx("gfx_upscaler") == 0;
            Ch("gfx_taa_q", "TAA quality", 1, new[] { "LOW", "MEDIUM", "HIGH" }, "camera", "Higher = less ghosting.").visible = () => Idx("gfx_aa") == 3 && Idx("gfx_upscaler") == 0;
            S = "TEXTURES & DETAIL";
            Ch("gfx_textures", "Texture quality", 0, new[] { "FULL", "HALF", "QUARTER", "EIGHTH" }, "quality", "Lower saves video memory.");
            Ch("gfx_aniso", "Anisotropic filtering", 2, new[] { "OFF", "PER TEXTURE", "FORCED 16x" }, "quality", "Sharpens textures seen at grazing angles (roads, floors).");
            Ch("gfx_lod", "Level of detail", 2, new[] { "LOW", "MEDIUM", "HIGH", "ULTRA", "INSANE" }, "quality", "How far models keep their detailed versions.");
            Sld("gfx_lod_max", "Skip finest LODs", 0, 0, 2, 1, "int", "quality", "Never use the most detailed model versions (0 = use all). Saves memory on weak PCs.");
            S = "SHADOWS & LIGHTING";
            Ch("gfx_shadow_dist", "Shadow distance", 0, new[] { "SCENE DEFAULT", "60 m", "120 m", "250 m", "500 m", "1000 m" }, "volume", "Distance up to which shadows are drawn.");
            Ch("gfx_shadow_res", "Sun shadow resolution", 2, new[] { "512", "1024", "2048", "4096" }, "lights", "Sharpness of the sun's shadows.");
            Ch("gfx_cascades", "Shadow cascades", 0, new[] { "SCENE DEFAULT", "1", "2", "3", "4" }, "volume", "More cascades = sharper shadows near and far.");
            Ch("gfx_contact", "Contact shadows", 0, new[] { "SCENE DEFAULT", "OFF", "ON" }, "volume", "Tiny shadows where objects touch the ground.");
            Ch("gfx_micro", "Micro shadows", 0, new[] { "SCENE DEFAULT", "OFF", "ON" }, "volume", "Fine shadows inside surface detail.");
            Ch("gfx_ao", "Ambient occlusion (SSAO)", 0, SceneQ, "volume", "Darkens corners and crevices.");
            Ch("gfx_ssr", "Screen-space reflections", 0, SceneQ, "volume", "Reflections on water, wet and shiny surfaces.");
            Ch("gfx_ssgi", "Global illumination (SSGI)", 0, SceneQ, "volume", "Bounced light. Expensive.");
            Sld("gfx_lights", "Light draw distance", 1f, 0.25f, 2f, 0.05f, "mul", "lights", "How far lamps and other point / spot lights stay on.");
            S = "ATMOSPHERE";
            Ch("gfx_volfog", "Volumetric fog", 0, SceneQ, "volume", "God rays and light shafts through fog.");
            Ch("gfx_clouds", "Volumetric clouds", 0, new[] { "SCENE DEFAULT", "OFF", "ON" }, "volume", "3D clouds (if the scene uses them).");
            Ch("gfx_fog", "Distance fog", 0, new[] { "SCENE DEFAULT", "OFF", "ON" }, "volume", "Atmospheric fog over distance.");
            S = "POST PROCESSING";
            Ch("gfx_bloom", "Bloom", 0, new[] { "SCENE DEFAULT", "OFF", "LOW", "MEDIUM", "HIGH" }, "volume", "Glow around bright lights and the sun.");
            Ch("gfx_motionblur", "Motion blur", 1, new[] { "SCENE DEFAULT", "OFF", "LOW", "MEDIUM", "HIGH" }, "volume", "Blur when the camera moves fast.");
            Ch("gfx_dof", "Depth of field", 0, new[] { "SCENE DEFAULT", "OFF" }, "volume", "Background blur.");
            Ch("gfx_grain", "Film grain", 0, new[] { "SCENE DEFAULT", "OFF", "LOW", "HIGH" }, "volume", "Cinematic noise.");
            Ch("gfx_chroma", "Chromatic aberration", 0, new[] { "SCENE DEFAULT", "OFF", "LOW", "HIGH" }, "volume", "Colour fringes at the screen edges.");
            Ch("gfx_vignette", "Vignette", 0, new[] { "SCENE DEFAULT", "OFF", "LOW", "HIGH" }, "volume", "Darker screen corners.");
            Ch("gfx_flare", "Lens flares", 0, new[] { "SCENE DEFAULT", "OFF", "ON" }, "volume", "Screen-space lens flares from bright sources.");
            S = "TERRAIN & VEGETATION";
            Sld("gfx_grass_dist", "Grass draw distance", 80, 0, 250, 5, "m", "terrain", "0 hides grass and small plants entirely.");
            Sld("gfx_grass_density", "Grass density", 1f, 0.1f, 1f, 0.05f, "pct", "terrain", "Fewer grass blades = more FPS.");
            Sld("gfx_tree_dist", "Tree draw distance", 2000, 250, 5000, 50, "m", "terrain", "How far trees are drawn.");
            Sld("gfx_billboard", "Tree detail distance", 150, 30, 600, 10, "m", "terrain", "Beyond this trees turn into flat billboards.");
            Ch("gfx_terrain_q", "Terrain quality", 2, Quality4, "terrain", "Terrain mesh precision.");

            T = TabDisplay;
            S = "SCREEN";
            Ch("disp_mode", "Display mode", 1, new[] { "FULLSCREEN", "BORDERLESS", "WINDOWED" }, "display", "Borderless is best for alt-tabbing.").needsConfirm = true;
            var res = Ch("disp_res", "Resolution", 0, Array.Empty<string>(), "display", "Screen resolution and refresh rate.");
            res.needsConfirm = true; res.dynChoices = OptionsRuntime.ResolutionNames;
            Ch("disp_monitor", "Monitor", 0, Array.Empty<string>(), "display", "Which screen the game uses.").dynChoices = OptionsRuntime.MonitorNames;
            Ch("disp_vsync", "V-Sync", 0, new[] { "OFF", "ON", "HALF RATE" }, "display", "Removes tearing. Adds a little input lag.");
            Ch("disp_fps", "Frame rate limit", 0, new[] { "UNLIMITED", "30", "60", "75", "90", "120", "144", "165", "240" }, "display", "Caps FPS to save power and heat.");
            Tog("disp_hdr", "HDR output", false, "display", "Needs an HDR monitor with HDR enabled in Windows.").visible = () => OptionsRuntime.HdrAvailable;
            Tog("disp_bg", "Keep running in background", true, "display", "Off = the game pauses when you alt-tab.");
            S = "PICTURE";
            Sld("disp_bright", "Brightness", 0f, -2f, 2f, 0.05f, "ev", "volume", "Overall exposure in stops.");
            Sld("disp_gamma", "Gamma", 0f, -0.5f, 0.5f, 0.01f, "signed", "volume", "Brightens or darkens mid-tones.");
            Sld("disp_contrast", "Contrast", 0f, -50f, 50f, 1f, "signed", "volume", "Difference between dark and bright.");
            Sld("disp_saturation", "Colour saturation", 0f, -100f, 60f, 1f, "signed", "volume", "-100 = black and white.");
            Ch("disp_filter", "Colour filter", 0, new[] { "NONE", "WARM", "COLD", "NEON NIGHT", "NOIR" }, "volume", "Quick colour grading styles.");
            S = "PERFORMANCE";
            Ch("disp_counter", "Performance overlay", 0, new[] { "OFF", "FPS", "FPS + FRAME TIME", "FULL" }, "ui", "FPS counter in the top-left corner.");

            T = TabAudio;
            S = "VOLUME";
            Sld("aud_master", "Master volume", 1f, 0f, 1f, 0.01f, "pct", "audio", "Everything.");
            Sld("aud_music", "Music", 0.8f, 0f, 1f, 0.01f, "pct", "audio", "Soundtrack and looping non-positional music.");
            Sld("aud_sfx", "Effects", 1f, 0f, 1f, 0.01f, "pct", "audio", "Footsteps, combat, tools, animals.");
            Sld("aud_ambient", "Ambience", 1f, 0f, 1f, 0.01f, "pct", "audio", "Wind, water, birds and other looping world sounds.");
            Sld("aud_voice", "Voices", 1f, 0f, 1f, 0.01f, "pct", "audio", "Robots and characters talking.");
            Sld("aud_ui", "Interface", 0.8f, 0f, 1f, 0.01f, "pct", "audio", "Menu clicks and notifications.");
            S = "OUTPUT";
            Tog("aud_mute", "Mute all", false, "audio", "Quick mute.");
            Tog("aud_mute_bg", "Mute when game is in background", false, "audio", "Silence the game when you alt-tab.");
            Ch("aud_dist", "Sound distance", 1, new[] { "NEAR", "NORMAL", "FAR" }, "audio", "How far away 3D sounds are still heard.");
        }
        static Opt find(string id) => byId[id];

        // ------------------------------------------------------------------ formatting
        public static string Format(Opt o, float v)
        {
            switch (o.kind)
            {
                case OptKind.Toggle: return v > 0.5f ? "ON" : "OFF";
                case OptKind.Choice: { var c = o.Choices; int i = Mathf.RoundToInt(v); return c != null && i >= 0 && i < c.Length ? c[i] : "—"; }
                case OptKind.Key: return SmileInput.Display(o.id.Substring(4));
                case OptKind.Button: return "";
            }
            switch (o.fmt)
            {
                case "pct": return Mathf.RoundToInt(v * 100) + "%";
                case "mul": return "×" + v.ToString("0.00");
                case "int": return Mathf.RoundToInt(v).ToString();
                case "m": return (v < 20 ? v.ToString("0.0") : Mathf.RoundToInt(v).ToString()) + " m";
                case "deg": return Mathf.RoundToInt(v) + "°";
                case "min": return Mathf.RoundToInt(v) + " min";
                case "hour": { int h = (int)v; int m = Mathf.RoundToInt((v - h) * 60); return $"{h:00}:{m:00}"; }
                case "ev": return (v >= 0 ? "+" : "") + v.ToString("0.00") + " EV";
                case "signedpct": return (v > 0 ? "+" : "") + Mathf.RoundToInt(v * 100) + "%";
                case "signed": return (v > 0 ? "+" : "") + (Mathf.Abs(v) < 2 ? v.ToString("0.00") : Mathf.RoundToInt(v).ToString());
                case "nits": return Mathf.RoundToInt(v) + " nits";
            }
            return v.ToString("0.##");
        }

        // ------------------------------------------------------------------ presets
        static readonly string[] diffIds = { "diff_hunger", "diff_thirst", "diff_fatigue", "diff_cold", "diff_stamina", "diff_regen", "diff_bleed", "diff_condition", "diff_fall", "diff_spoil", "diff_wear", "diff_xp", "diff_enemy_dmg", "diff_player_dmg", "diff_awareness", "diff_courage", "diff_animals" };
        static readonly float[][] diffPresets =
        {
            new[]{ .4f, .4f, .5f, .4f, .6f, 2f, .5f, .4f, .3f, .5f, .5f, 1.5f, .4f, 1.6f, .7f, .6f, .5f },     // story
            new[]{ .7f, .7f, .8f, .7f, .8f, 1.4f, .75f, .7f, .7f, .75f, .75f, 1.2f, .7f, 1.25f, .85f, .8f, .75f }, // easy
            new[]{ 1f, 1f, 1f, 1f, 1f, 1f, 1f, 1f, 1f, 1f, 1f, 1f, 1f, 1f, 1f, 1f, 1f },                     // normal
            new[]{ 1.3f, 1.3f, 1.2f, 1.3f, 1.15f, .7f, 1.25f, 1.3f, 1.3f, 1.3f, 1.3f, .9f, 1.4f, .85f, 1.2f, 1.3f, 1.5f }, // hard
            new[]{ 1.6f, 1.6f, 1.4f, 1.6f, 1.3f, .5f, 1.5f, 1.6f, 1.6f, 1.6f, 1.6f, .8f, 1.8f, .75f, 1.4f, 1.6f, 2f },    // hardcore
        };
        public static void ApplyDifficultyPreset()
        {
            int p = Idx("diff_preset"); if (p < 0 || p > 4) return;
            suppressPreset = true;
            for (int i = 0; i < diffIds.Length; i++) Set(diffIds[i], diffPresets[p][i], false);
            Set("diff_needs", p == 0 ? 0 : 1, false);
            Set("world_permadeath", p == 4 ? 1 : 0, false);
            if (p >= 1) Set("world_godmode", 0, false);
            suppressPreset = false;
            OptionsRuntime.ApplyGroup("difficulty");
            OptionsRuntime.ApplyGroup("world");
        }

        static readonly string[] gfxIds = { "gfx_textures", "gfx_aniso", "gfx_lod", "gfx_shadow_dist", "gfx_shadow_res", "gfx_ao", "gfx_ssr", "gfx_ssgi", "gfx_volfog", "gfx_grass_dist", "gfx_grass_density", "gfx_tree_dist", "gfx_billboard", "gfx_terrain_q", "gfx_lights", "gfx_contact" };
        static readonly float[][] gfxPresets =
        {
            new[]{ 1f, 1, 0, 1, 1, 1, 1, 1, 1, 30, .4f, 900, 60, 0, .5f, 1 },     // low
            new[]{ 0f, 1, 1, 2, 1, 2, 2, 1, 2, 60, .7f, 1500, 100, 1, .75f, 1 },  // medium
            new[]{ 0f, 2, 2, 3, 2, 0, 0, 0, 0, 90, 1, 2200, 160, 2, 1, 0 },       // high (scene defaults for the fancy stuff)
            new[]{ 0f, 2, 3, 4, 3, 4, 4, 0, 4, 150, 1, 3500, 260, 3, 1.5f, 2 },   // ultra
        };
        public static void ApplyGraphicsPreset()
        {
            int p = Idx("gfx_preset"); if (p < 0 || p > 3) return;
            for (int i = 0; i < gfxIds.Length; i++) { cache[gfxIds[i]] = gfxPresets[p][i]; PlayerPrefs.SetFloat("smile.opt." + gfxIds[i], gfxPresets[p][i]); }
            OptionsRuntime.ApplyAll();
        }
        public static bool IsGraphicsPresetMember(string id) => Array.IndexOf(gfxIds, id) >= 0;
        public static void MarkGraphicsCustom() { cache["gfx_preset"] = 4; PlayerPrefs.SetFloat("smile.opt.gfx_preset", 4); }
    }

    /// <summary>Survival rule multipliers read by SurvivalStats, WildAnimal, PlayerMelee, spawners...</summary>
    public static class Difficulty
    {
        public static float Hunger => GameOptions.Get("diff_hunger");
        public static float Thirst => GameOptions.Get("diff_thirst");
        public static float Fatigue => GameOptions.Get("diff_fatigue");
        public static float Cold => GameOptions.Get("diff_cold");
        public static float StaminaDrain => GameOptions.Get("diff_stamina");
        public static float Regen => GameOptions.Get("diff_regen");
        public static float Bleed => GameOptions.Get("diff_bleed");
        public static float Condition => GameOptions.Get("diff_condition");
        public static float Fall => GameOptions.Get("diff_fall");
        public static float Spoil => GameOptions.Get("diff_spoil");
        public static float Wear => GameOptions.Get("diff_wear");
        public static float Xp => GameOptions.Get("diff_xp");
        public static float EnemyDamage => GameOptions.Get("diff_enemy_dmg");
        public static float PlayerDamage => GameOptions.Get("diff_player_dmg");
        public static float Awareness => GameOptions.Get("diff_awareness");
        public static float Courage => GameOptions.Get("diff_courage");
        public static float Animals => GameOptions.Get("diff_animals");
        public static float LootRespawn => GameOptions.Get("world_loot_respawn");
        public static float Regrow => GameOptions.Get("world_regrow");
    }
}
