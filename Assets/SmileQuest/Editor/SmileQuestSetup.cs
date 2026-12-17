#if UNITY_EDITOR
using System.Collections.Generic;
using System.IO;
using UnityEditor;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.HighDefinition;

namespace SmileQuest.EditorTools
{
    /// <summary>
    /// Tools > Smile Quest:
    ///  1. Create / update the Quest Book  - makes Assets/SmileQuest/Resources/SmileQuest/QuestBook.asset with the first
    ///     people and quests. Run it again any time: it only ADDS people and quests that are missing, your edits stay.
    ///  2. Bake map picture                - photographs the world from straight above (no fog, no clouds) for the
    ///     minimap and the big map. Run again after big changes to the map.
    ///  3. Bake simple map                 - a drawn map from the terrain heights, if the photo comes out wrong.
    /// </summary>
    public static class SmileQuestSetup
    {
        const string Folder = "Assets/SmileQuest/Resources/SmileQuest";
        const string BookPath = Folder + "/QuestBook.asset";
        const string MapPath = Folder + "/WorldMap.png";

        // ================================================================ 1. quest book
        [MenuItem("Tools/Smile Quest/1. Create or update the Quest Book", priority = 1)]
        public static void CreateBook()
        {
            var book = LoadOrCreateBook();
            int people = 0, quests = 0;
            foreach (var p in ExamplePeople()) if (book.Person(p.id) == null) { book.people.Add(p); people++; }
            foreach (var q in ExampleQuests()) if (book.Quest(q.id) == null) { book.quests.Add(q); quests++; }
            EditorUtility.SetDirty(book);
            AssetDatabase.SaveAssets();
            Selection.activeObject = book;
            Debug.Log($"[SmileQuest] Quest Book: {book.people.Count} people ({people} new), {book.quests.Count} quests ({quests} new). {BookPath}");
        }

        static QuestBook LoadOrCreateBook()
        {
            var book = AssetDatabase.LoadAssetAtPath<QuestBook>(BookPath);
            if (book) return book;
            Directory.CreateDirectory(Folder);
            AssetDatabase.Refresh();
            book = ScriptableObject.CreateInstance<QuestBook>();
            AssetDatabase.CreateAsset(book, BookPath);
            return book;
        }

        static QuestLine L(string t) => new QuestLine(t);
        static List<QuestLine> Ls(params string[] t) { var l = new List<QuestLine>(); foreach (var s in t) l.Add(new QuestLine(s)); return l; }

        static QuestPerson Person(string id, string name, string obj, params string[] greet) =>
            new QuestPerson { id = id, displayName = name, sceneObject = obj, greetings = Ls(greet) };

        static IEnumerable<QuestPerson> ExamplePeople()
        {
            yield return Person("bubba", "Bubba", "NPC_Bubba",
                "If it's got a bolt, I can fix it. If it's got feelings, that's extra.",
                "Pumps are dry, radio's dead, coffee's terrible. Living the dream.");
            yield return Person("lena", "Lena", "NPC_Lena",
                "Kitchen's open. Menu's whatever walked past this morning.",
                "Sit anywhere. The robots never tip, so you're already my favourite.");
            yield return Person("scavenger", "Old Scrap", "NPC_Scavenger",
                "Everything's for sale. Except my hat. The hat stays.",
                "Found a toaster this morning. Pretty sure it found me first.");
            yield return Person("seb", "Seb", "NPC_Seb",
                "Watch your step around town. The robots sweep, but they sweep badly.",
                "Ever notice the drones always hum the same tune? Gets stuck in your head.");
            yield return Person("mara", "Mara", "NPC_Mara",
                "Fish aren't biting. Too busy staring at the lights, probably.",
                "The lake's deeper than it looks. Everything here is.");
            yield return Person("winston", "Dr. Winston", "NPC_Winston",
                "Hm? Oh. Another visitor. Mind the cables, they bite.");
        }

        static QuestStep Step(StepKind k, string target, int count = 1, string text = "", params string[] lines) =>
            new QuestStep { kind = k, target = target, count = count, text = text, lines = Ls(lines) };

        static IEnumerable<QuestDef> ExampleQuests()
        {
            yield return new QuestDef
            {
                id = "q_arrival", title = "Someone Out Here", giver = "",
                description = "You wake up in the woods near the old farm. There's a gas station along the road to the east. Maybe someone there knows where \"here\" is.",
                steps = { Step(StepKind.TalkTo, "bubba", 1, "Find someone at the gas station (east)",
                    "Well I'll be. A real human, walking on purpose. Name's Bubba. I fix things: engines, pumps, robots who forgot they're robots.",
                    "Lost? Everybody's a little lost out here. You want answers, the diner up north hears every rumour going.") },
                complete = Ls("Come back when you want work, kid. I always need hands with fingers on 'em."),
                xp = 30f,
                rumour = "Bubba says the people at the diner up north hear every rumour going.",
            };
            yield return new QuestDef
            {
                id = "q_toolbox", title = "Bubba's Toolbox", giver = "bubba", requires = { "q_arrival" },
                description = "Bubba's toolbox was raided, probably by robots who like shiny things. He wants scrap metal and nails to start over.",
                offer = Ls("My toolbox got raided. Robots, probably. They love nails like magpies love spoons.",
                           "Bring me 6 scrap metal and 8 nails and I'll tell you something worth knowing."),
                waiting = L("Toolbox is still looking mighty empty, kid."),
                steps =
                {
                    Step(StepKind.Collect, "scrap_metal", 6),
                    Step(StepKind.Collect, "nails", 8),
                    Step(StepKind.HandIn, "bubba", 1, "Bring it all to Bubba", "Ha! Now that's the good stuff. Smells like rust and progress."),
                },
                complete = Ls("Here's your something worth knowing. Lean in, the pumps have ears."),
                items = { new ItemReward { item = "rope", count = 2 } },
                xp = 80f,
                rumour = "An old scientist lives on the farm on the hill. Built himself a metal man, they say. Never got it to walk.",
            };
            yield return new QuestDef
            {
                id = "q_diner_meat", title = "Meat for the Grill", giver = "lena", requires = { "q_arrival" },
                description = "Lena's diner is out of meat, and the wolves around it are getting cheeky.",
                offer = Ls("Kitchen's out of meat and the wolves are getting cheeky.",
                           "Hunt three wolves and bring me four pieces of raw meat. I pay in food and gossip, and the gossip's better."),
                waiting = L("Grill's still cold, hon."),
                steps =
                {
                    Step(StepKind.Kill, "Wolf", 3, "Hunt wolves"),
                    Step(StepKind.Collect, "raw_meat", 4),
                    Step(StepKind.HandIn, "lena", 1, "Bring the meat to Lena", "Now that's dinner. Wipe your boots, you're dripping wolf."),
                },
                complete = Ls("Best customers I've had all week, and they were wolves."),
                items = { new ItemReward { item = "cooked_meat", count = 3 } },
                xp = 100f,
                rumour = "Mara, the fisher by the lake, swears she sees lights moving under the water at night.",
            };
            yield return new QuestDef
            {
                id = "q_lake_lights", title = "Lights Under the Lake", giver = "mara", requires = { "q_diner_meat" },
                description = "Mara has seen lights moving deep under the lake. She wants someone else to see them too.",
                offer = Ls("Lena sent you? Then you heard about the lights.",
                           "Go out to the middle of the lake, by the ring of big rocks, and look down. Then come tell me I'm not crazy."),
                waiting = L("Middle of the lake. The big rocks. Go on, the fish won't tell anyone you were scared."),
                steps =
                {
                    new QuestStep { kind = StepKind.GoTo, target = "", text = "Look for the lights in the middle of the lake", position = new Vector3(2048f, 0f, 2048f), radius = 90f },
                    Step(StepKind.TalkTo, "mara", 1, "Tell Mara what you saw", "You saw it too? I knew it. Something's down there. Something old, and it's still switched on."),
                },
                complete = Ls("Here's the thing nobody believes either..."),
                xp = 120f,
                rumour = "Mara says there's a wrecked little submarine in the reeds on the west shore. Only Bubba could fix a thing like that.",
            };
            yield return new QuestDef
            {
                id = "q_scrap_bargain", title = "Old Scrap's Bargain", giver = "scavenger",
                description = "Old Scrap the trader wants firewood. He won't say why. He trades in parts and secrets.",
                offer = Ls("Firewood. Five bundles. Don't ask why, and I won't ask what you do with all those nails."),
                waiting = L("Five bundles. Wood. The stuff trees are made of."),
                steps =
                {
                    Step(StepKind.Collect, "firewood", 5),
                    Step(StepKind.HandIn, "scavenger", 1, "Bring the firewood to Old Scrap", "Lovely. Dry as my sense of humour."),
                },
                complete = Ls("A deal's a deal. Here, have some scrap, and a story."),
                items = { new ItemReward { item = "scrap_metal", count = 4 } },
                xp = 60f,
                rumour = "Old Scrap saw masked bandits pulling parts off a dead robot near the big industrial tanks. Parts like that don't come cheap.",
            };
            yield return new QuestDef
            {
                id = "q_farm_on_hill", title = "The Farm on the Hill", giver = "seb",
                description = "Seb says nobody goes up to the old farm since its lights started blinking on their own.",
                offer = Ls("You live near the old farm? Nobody goes up there since the lights started blinking on their own.",
                           "Have a look at the big hangar. If anything walks out, run. If it waves, run faster."),
                waiting = L("The hangar on the hill. I'll wait here. Bravely."),
                steps =
                {
                    new QuestStep { kind = StepKind.GoTo, target = "", text = "Have a look at the farm's hangar", position = HangarPosition(), radius = 45f },
                },
                xp = 60f,
                rumour = "Seb heard the old scientist shouting at a robot called Adam, years ago. Then nothing. Just humming.",
            };
        }

        static Vector3 HangarPosition()
        {
            var h = GameObject.Find("MadScientistCyberfarm/Hangar/HangarRoot");
            return h ? h.transform.position : new Vector3(1775f, 120f, 1150f);
        }

        // ================================================================ 2. map photo
        [MenuItem("Tools/Smile Quest/2. Bake map picture (photo from above)", priority = 20)]
        public static void BakeMapPhoto() => BakePhoto(2048);

        [MenuItem("Tools/Smile Quest/2b. Bake map picture (sharper, 4096)", priority = 21)]
        public static void BakeMapPhotoSharp() => BakePhoto(4096);

        static bool WorldBounds(out Bounds b, out Terrain[] terrains)
        {
            terrains = Object.FindObjectsByType<Terrain>();
            b = default;
            bool any = false;
            foreach (var t in terrains)
            {
                if (!t.terrainData || !t.isActiveAndEnabled) continue;
                var tb = new Bounds(t.transform.position + t.terrainData.size / 2f, t.terrainData.size);
                if (!any) { b = tb; any = true; } else b.Encapsulate(tb);
            }
            return any;
        }

        static void BakePhoto(int res)
        {
            if (!WorldBounds(out var b, out var terrains)) { Debug.LogError("[SmileQuest] No terrain in the open scene. Open SmileMap first."); return; }
            var saved = new List<(Terrain t, float pe, float tree, float bb)>();
            var suns = new List<(Light l, Quaternion rot)>();
            float lodBias = QualitySettings.lodBias;
            GameObject camGo = null, volGo = null;
            VolumeProfile profile = null;
            RenderTexture rt = null;
            try
            {
                EditorUtility.DisplayProgressBar("Smile Quest", "Photographing the world from above...", 0.2f);
                foreach (var t in terrains)
                {
                    saved.Add((t, t.heightmapPixelError, t.treeDistance, t.treeBillboardDistance));
                    t.heightmapPixelError = 1f; t.treeDistance = 6000f; t.treeBillboardDistance = 6000f;
                }
                QualitySettings.lodBias = 6f;
                // high sun from the north-west for the photo (like a printed map), so evening shadows don't hide half the world
                foreach (var l in Object.FindObjectsByType<Light>())
                    if (l.type == LightType.Directional && l.isActiveAndEnabled) { suns.Add((l, l.transform.rotation)); l.transform.rotation = Quaternion.Euler(62f, 135f, 0f); }

                // no fog or clouds for the photo
                volGo = new GameObject("~MapBake Volume") { hideFlags = HideFlags.HideAndDontSave };
                var vol = volGo.AddComponent<Volume>(); vol.isGlobal = true; vol.priority = 100000f;
                profile = ScriptableObject.CreateInstance<VolumeProfile>();
                var fog = profile.Add<Fog>(true); fog.enabled.Override(false);
                var clouds = profile.Add<VolumetricClouds>(true); clouds.enable.Override(false);
                var dof = profile.Add<DepthOfField>(true); dof.focusMode.Override(DepthOfFieldMode.Off);
                var vig = profile.Add<Vignette>(true); vig.intensity.Override(0f);
                vol.sharedProfile = profile;

                camGo = new GameObject("~MapBake Camera") { hideFlags = HideFlags.HideAndDontSave };
                var cam = camGo.AddComponent<Camera>();
                cam.orthographic = true;
                cam.orthographicSize = Mathf.Max(b.size.x, b.size.z) / 2f;
                cam.aspect = 1f;
                cam.transform.position = new Vector3(b.center.x, b.max.y + 600f, b.center.z);
                cam.transform.rotation = Quaternion.Euler(90f, 0f, 0f);   // looking down, +Z (north) at the top
                cam.nearClipPlane = 1f; cam.farClipPlane = b.size.y + 1400f;
                camGo.AddComponent<HDAdditionalCameraData>();
                rt = new RenderTexture(res, res, 24, RenderTextureFormat.ARGB32, RenderTextureReadWrite.sRGB) { antiAliasing = 1 };
                rt.Create();
                cam.targetTexture = rt;

                var req = new RenderPipeline.StandardRequest { destination = rt };
                bool viaRequest = RenderPipeline.SupportsRenderRequest(cam, req);
                for (int i = 0; i < 6; i++)   // a few frames so exposure and history settle
                {
                    if (viaRequest) RenderPipeline.SubmitRenderRequest(cam, req); else cam.Render();
                }

                var prev = RenderTexture.active; RenderTexture.active = rt;
                var tex = new Texture2D(res, res, TextureFormat.RGB24, false, false);
                tex.ReadPixels(new Rect(0, 0, res, res), 0, 0); tex.Apply();
                RenderTexture.active = prev;

                if (LooksEmpty(tex))
                {
                    Debug.LogWarning("[SmileQuest] The photo came out almost one colour (fog or an HDRP hiccup). Drawing a simple map from the terrain instead.");
                    Object.DestroyImmediate(tex);
                    BakeSimple();
                    return;
                }
                SaveMap(tex, b);
                Object.DestroyImmediate(tex);
            }
            finally
            {
                foreach (var s in saved) if (s.t) { s.t.heightmapPixelError = s.pe; s.t.treeDistance = s.tree; s.t.treeBillboardDistance = s.bb; }
                QualitySettings.lodBias = lodBias;
                foreach (var s in suns) if (s.l) s.l.transform.rotation = s.rot;
                if (camGo) { var c = camGo.GetComponent<Camera>(); if (c) c.targetTexture = null; Object.DestroyImmediate(camGo); }
                if (volGo) Object.DestroyImmediate(volGo);
                if (profile) Object.DestroyImmediate(profile);
                if (rt) { rt.Release(); Object.DestroyImmediate(rt); }
                EditorUtility.ClearProgressBar();
            }
        }

        static bool LooksEmpty(Texture2D t)
        {
            var px = t.GetPixels32();
            double sum = 0, sum2 = 0; int n = 0;
            for (int i = 0; i < px.Length; i += 97) { float l = (px[i].r + px[i].g + px[i].b) / 3f; sum += l; sum2 += l * l; n++; }
            double mean = sum / n, var = sum2 / n - mean * mean;
            return var < 40.0 || mean < 6.0;   // standard deviation under ~6 grey levels, or black
        }

        // ================================================================ 3. simple drawn map
        [MenuItem("Tools/Smile Quest/3. Bake simple map (drawn from the terrain)", priority = 22)]
        public static void BakeSimple()
        {
            if (!WorldBounds(out var b, out var terrains)) { Debug.LogError("[SmileQuest] No terrain in the open scene. Open SmileMap first."); return; }
            const int res = 2048;
            float water = float.NegativeInfinity;
            var lake = GameObject.Find("SmileMap/Water/Lake");
            if (lake) water = lake.transform.position.y + 0.3f;
            var tex = new Texture2D(res, res, TextureFormat.RGB24, false, false);
            var px = new Color32[res * res];
            Vector3 light = new Vector3(-0.5f, 0.75f, 0.45f).normalized;
            try
            {
                for (int y = 0; y < res; y++)
                {
                    if (y % 64 == 0) EditorUtility.DisplayProgressBar("Smile Quest", "Drawing the map...", y / (float)res);
                    float wz = b.min.z + (y + 0.5f) / res * b.size.z;
                    for (int x = 0; x < res; x++)
                    {
                        float wx = b.min.x + (x + 0.5f) / res * b.size.x;
                        Terrain t = null;
                        foreach (var tt in terrains)
                        {
                            Vector3 o = tt.transform.position, s = tt.terrainData.size;
                            if (wx >= o.x && wx <= o.x + s.x && wz >= o.z && wz <= o.z + s.z) { t = tt; break; }
                        }
                        Color c;
                        if (!t) c = new Color(0.05f, 0.07f, 0.1f);
                        else
                        {
                            Vector3 o = t.transform.position, s = t.terrainData.size;
                            float u = (wx - o.x) / s.x, v = (wz - o.z) / s.z;
                            float h = t.terrainData.GetInterpolatedHeight(u, v) + o.y;
                            Vector3 nrm = t.terrainData.GetInterpolatedNormal(u, v);
                            float shade = Mathf.Clamp01(Vector3.Dot(nrm, light)) * 0.75f + 0.35f;
                            float h01 = Mathf.InverseLerp(b.min.y, b.min.y + 300f, h);
                            if (h < water) c = Color.Lerp(new Color(0.12f, 0.3f, 0.42f), new Color(0.05f, 0.14f, 0.24f), Mathf.Clamp01((water - h) / 12f));
                            else
                            {
                                c = Color.Lerp(new Color(0.24f, 0.36f, 0.2f), new Color(0.42f, 0.42f, 0.36f), h01);
                                float steep = 1f - nrm.y;
                                c = Color.Lerp(c, new Color(0.45f, 0.43f, 0.4f), Mathf.Clamp01(steep * 3f));
                                c *= shade;
                            }
                        }
                        px[y * res + x] = c;
                    }
                }
                tex.SetPixels32(px); tex.Apply();
                SaveMap(tex, b);
            }
            finally
            {
                Object.DestroyImmediate(tex);
                EditorUtility.ClearProgressBar();
            }
        }

        // ================================================================ shared
        static void SaveMap(Texture2D tex, Bounds b)
        {
            Directory.CreateDirectory(Folder);
            File.WriteAllBytes(MapPath, tex.EncodeToPNG());
            AssetDatabase.ImportAsset(MapPath, ImportAssetOptions.ForceUpdate);
            if (AssetImporter.GetAtPath(MapPath) is TextureImporter ti)
            {
                ti.textureType = TextureImporterType.Default;
                ti.sRGBTexture = true;
                ti.mipmapEnabled = true;
                ti.wrapMode = TextureWrapMode.Clamp;
                ti.maxTextureSize = 4096;
                ti.textureCompression = TextureImporterCompression.CompressedHQ;
                ti.SaveAndReimport();
            }
            var book = LoadOrCreateBook();
            book.mapTexture = AssetDatabase.LoadAssetAtPath<Texture2D>(MapPath);
            book.mapMin = new Vector2(b.min.x, b.min.z);
            book.mapSize = new Vector2(b.size.x, b.size.z);
            EditorUtility.SetDirty(book);
            AssetDatabase.SaveAssets();
            Debug.Log($"[SmileQuest] Map saved: {MapPath} ({tex.width}px, covers {b.size.x:0} x {b.size.z:0} m from {b.min.x:0},{b.min.z:0}).");
        }
    }
}
#endif
