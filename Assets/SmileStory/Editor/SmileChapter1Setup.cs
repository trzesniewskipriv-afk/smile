#if UNITY_EDITOR
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using SmileQuest;
using SmileSurvival;
using UnityEditor;
using UnityEditor.Animations;
using UnityEditor.Rendering.HighDefinition;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Rendering.HighDefinition;
using UnityEngine.SceneManagement;
using Object = UnityEngine.Object;

namespace SmileStory.EditorTools
{
    /// <summary>
    /// Tools > Smile Story > Chapter 1. Puts the first chapter of the story into the game:
    ///  1. Backup     - copies the item database, the quest book and SmileMap.unity (as last saved) to smile_Backups.
    ///  2. Items      - new tools and parts (crowbar, wrench, flashlight, sledgehammer, hacksaw, needle and thread,
    ///                  copper wire, duct tape, power cell, fur hat and coat, an old boot), forge/workbench recipes,
    ///                  and icons for the hunting items that had none. Only ADDS; existing items are left alone.
    ///  3. Quests     - Flush the toilet robot (prologue), Doc Seb the town's mad scientist, Kowal the blacksmith,
    ///                  Mara and the Frogman on the lake piers, Bubba's submarine, the bandits and Adam waking up.
    ///  4. Frogman    - builds NPC_Frogman from the genSuit model (own humanoid avatar, wet-look suit: he dives in a business suit).
    ///  5. World      - one root object in SmileMap, "Story World (Chapter 1)": two piers facing each other across the
    ///                  lake with fishing spots, Mara and the Frogman on them, Kowal at the forge (with a forge crafting
    ///                  station), Doc Seb's street lab, the bandit camp by the tanks, new trader stock and a better
    ///                  starting backpack. Everything is one Undo step; "Remove the story world" takes it out again
    ///                  and puts Mara and Seb back the way they were.
    /// Re-runnable: running a step again replaces what that step made before.
    /// </summary>
    public static class SmileChapter1Setup
    {
        private const string Menu = "Tools/Smile Story/Chapter 1/";
        private const string DbPath = "Assets/SmileSurvival/Resources/SmileSurvival/ItemDatabase.asset";
        private const string BookPath = "Assets/SmileQuest/Resources/SmileQuest/QuestBook.asset";
        private const string CharRoot = "Assets/SmileStory/Characters";
        private const string PrefabDir = CharRoot + "/Prefabs";
        private const string AnimDir = CharRoot + "/Animators";
        private const string FrogMatDir = CharRoot + "/Materials/Frogman";
        private const string ControllerPath = AnimDir + "/StoryNpc.controller";
        private const string RootName = "Story World (Chapter 1)";
        private const string DockA = "Assets/Flooded_Grounds/Prefabs/Buildings/Structures1/Struct_Docking_A.prefab";
        private const string DockB = "Assets/Flooded_Grounds/Prefabs/Buildings/Structures1/Struct_Docking_B.prefab";
        private const string DV = "Assets/SmileSurvival/Art/Devion/Inventory System/Examples/UI/";
        private const string FlatIcons = "Assets/SmileSurvival/Art/Devion/Flat GUI/Icons/";
        private const string NorthKit = "Assets/SmileSurvival/Art/NorthKit/Inventory/Art/Icons/Icons.png";
        private const string RestoreMara = "~restore NPC_Mara";
        private const string RestoreSeb = "~restore NPC_Seb";

        // ================================================================ menu

        [MenuItem(Menu + "Run everything (backs up first)", priority = 0)]
        public static void RunAllMenu() => Debug.Log(RunAll());

        [MenuItem(Menu + "1. Back up item, quest and map files", priority = 11)]
        public static void BackupMenu() => Debug.Log("[SmileStory] Chapter 1\n" + Backup());

        [MenuItem(Menu + "2. Tools, parts and recipes", priority = 12)]
        public static void ItemsMenu() => Debug.Log("[SmileStory] Chapter 1\n" + BuildItems());

        [MenuItem(Menu + "3. People and quests", priority = 13)]
        public static void QuestsMenu() => Debug.Log("[SmileStory] Chapter 1\n" + BuildQuests());

        [MenuItem(Menu + "4. Build the Frogman", priority = 14)]
        public static void FrogmanMenu() => Debug.Log("[SmileStory] Chapter 1\n" + BuildFrogman());

        [MenuItem(Menu + "5. Build the story world (piers, NPCs, camp)", priority = 15)]
        public static void WorldMenu() => Debug.Log("[SmileStory] Chapter 1\n" + BuildWorld());

        [MenuItem(Menu + "Remove the story world (quests and items stay)", priority = 40)]
        public static void RemoveMenu()
        {
            var scene = SceneManager.GetSceneByName("SmileMap");
            if (!scene.IsValid() || !scene.isLoaded) { Debug.LogWarning("[SmileStory] Open SmileMap first."); return; }
            var log = new StringBuilder("[SmileStory] Chapter 1: removing the story world\n");
            Undo.IncrementCurrentGroup();
            int group = Undo.GetCurrentGroup();
            Undo.SetCurrentGroupName("Remove Chapter 1 story world");
            RemoveWorld(scene, log);
            Undo.CollapseUndoOperations(group);
            EditorSceneManager.MarkSceneDirty(scene);
            Debug.Log(log.ToString());
        }

        public static string RunAll()
        {
            var sb = new StringBuilder("[SmileStory] Chapter 1 setup\n");
            sb.Append(Backup());
            sb.Append(BuildItems());
            sb.Append(BuildQuests());
            sb.Append(BuildFrogman());
            sb.Append(BuildWorld());
            return sb.ToString();
        }

        // ================================================================ 1. backup

        public static string Backup()
        {
            string project = Path.GetDirectoryName(Application.dataPath);
            string dir = Path.GetFullPath(Path.Combine(project, "..", "smile_Backups", "story_chapter1_" + DateTime.Now.ToString("yyyyMMdd_HHmmss")));
            Directory.CreateDirectory(dir);
            var files = new List<string> { DbPath, BookPath };
            var map = SceneManager.GetSceneByName("SmileMap");
            if (map.IsValid() && !string.IsNullOrEmpty(map.path)) files.Add(map.path);
            int n = 0;
            foreach (var f in files)
            {
                string src = Path.Combine(project, f);
                if (!File.Exists(src)) continue;
                File.Copy(src, Path.Combine(dir, Path.GetFileName(f)), true);
                n++;
            }
            return $"  Backup: {n} files (item database, quest book, SmileMap as last saved) in {dir}\n";
        }

        // ================================================================ 2. items and recipes

        public static string BuildItems()
        {
            var db = AssetDatabase.LoadAssetAtPath<ItemDatabase>(DbPath);
            if (db == null) return "  Items: no ItemDatabase at " + DbPath + "\n";
            Undo.RecordObject(db, "Chapter 1 items");
            int added = 0, icons = 0, recipes = 0;
            foreach (var d in NewItems())
            {
                var have = db.Get(d.id);
                if (have == null) { db.items.Add(d); added++; }
                else if (have.icon == null && d.icon != null) { have.icon = d.icon; have.iconTint = d.iconTint; icons++; }
            }
            foreach (var (id, icon, tint) in MissingIcons())
            {
                var d = db.Get(id);
                if (d != null && d.icon == null && icon != null) { d.icon = icon; d.iconTint = tint; icons++; }
            }
            var skipped = new List<string>();
            foreach (var r in NewRecipes())
            {
                var missing = r.ingredients.Select(i => i.id).Append(r.output.id).Where(id => db.Get(id) == null).ToList();
                if (missing.Count > 0) { skipped.Add($"{r.id} (missing {string.Join(", ", missing)})"); continue; }
                db.recipes.RemoveAll(x => x.id == r.id);
                db.recipes.Add(r);
                recipes++;
            }
            EditorUtility.SetDirty(db);
            AssetDatabase.SaveAssets();
            var log = $"  Items: {added} new tools/parts, {icons} icons filled in, {recipes} recipes added or updated (now {db.items.Count} items, {db.recipes.Count} recipes).\n";
            if (skipped.Count > 0) log += "    skipped: " + string.Join("; ", skipped) + "\n";
            return log;
        }

        private static IEnumerable<ItemDef> NewItems()
        {
            Sprite head = Dev("Equipment Slots/Head"), coat = Dev("Equipment Slots/Shoulders"), feet = Dev("Equipment Slots/Feet");
            yield return AsTool(Item("crowbar", "Crowbar", ItemCategory.Tool, Dev("Items/Nail"), Rgb(0.9f, 0.3f, 0.25f), 1, 3, 1, 1.4f, 45,
                "Opens crates, doors and stubborn conversations. Also a very convincing melee argument."), "crowbar,pry", 400, 20, EquipSlot.Melee);
            yield return AsTool(Item("wrench", "Adjustable Wrench", ItemCategory.Tool, Dev("Items/Hammer"), Rgb(0.75f, 0.85f, 1f), 1, 2, 1, 0.6f, 35,
                "Tightens bolts, loosens robots. Bubba swears by it. And at it."), "wrench,repair", 300, 12, EquipSlot.Melee);
            yield return AsTool(Item("flashlight", "Wind-up Flashlight", ItemCategory.Tool, Dev("Items/Copper"), Rgb(1f, 0.9f, 0.35f), 1, 2, 1, 0.35f, 40,
                "Keep it in your backpack and press Y to switch it on or off. Crank powered, so the batteries are your arms."), "light", 0, 0, EquipSlot.None);
            yield return AsTool(Item("needle_thread", "Needle & Thread", ItemCategory.Tool, Dev("Items/Nail"), Rgb(0.95f, 0.92f, 0.82f), 1, 1, 1, 0.05f, 20,
                "A bone needle and sinew thread. For fur clothes and emergency trouser repairs."), "sewing", 60, 0, EquipSlot.None);
            yield return AsTool(Item("hacksaw", "Hacksaw", ItemCategory.Tool, Dev("Items/Rusty Sword"), Rgb(0.8f, 0.9f, 1f), 1, 2, 1, 0.5f, 35,
                "Cuts planks neatly out of firewood. Cuts fingers too, so pay attention."), "saw", 250, 10, EquipSlot.Melee);
            yield return AsTool(Item("sledgehammer", "Sledgehammer", ItemCategory.Tool, Dev("Items/Hammer"), Rgb(0.6f, 0.6f, 0.68f), 2, 3, 1, 4.5f, 60,
                "For rocks, rusty doors and robots that won't take no for an answer. Breaks rock like a pickaxe, just louder."), "hammer,pickaxe,smash", 400, 35, EquipSlot.Primary);
            yield return Item("copper_wire", "Copper Wire", ItemCategory.Resource, Dev("Items/Copper"), Color.white, 1, 1, 20, 0.05f, 4,
                "Salvaged copper wire. Robots run on it. So do Doc Seb's experiments.");
            yield return Item("duct_tape", "Duct Tape", ItemCategory.Resource, Dev("Items/Silver"), Rgb(0.75f, 0.75f, 0.8f), 1, 1, 10, 0.15f, 6,
                "Fixes everything. If it doesn't, you didn't use enough.");
            yield return Item("power_cell", "Power Cell", ItemCategory.Resource, Dev("Items/Silver"), Rgb(0.45f, 1f, 0.75f), 1, 1, 5, 0.4f, 40,
                "A heavy little battery stamped with a 'W'. Still warm, somehow.");
            yield return AsWear(Item("fur_hat", "Fur Hat", ItemCategory.Clothing, head, Rgb(0.75f, 0.6f, 0.45f), 1, 1, 1, 0.25f, 30,
                "Wolf fur hat. Warm, itchy, and slightly judgemental."), EquipSlot.Head, 4f, 0.2f);
            yield return AsWear(Item("fur_coat", "Fur Coat", ItemCategory.Clothing, coat, Rgb(0.7f, 0.55f, 0.4f), 3, 3, 1, 2.4f, 70,
                "Wolf fur and boar hide stitched with sinew. Smells like adventure. Mostly like wolf."), EquipSlot.Jacket, 12f, 0.35f, 2, 2);
            yield return Item("old_boot", "Old Boot", ItemCategory.Misc, feet, Rgb(0.45f, 0.5f, 0.35f), 2, 2, 1, 0.6f, 1,
                "A soggy boot fished out of the lake. Somewhere out there, someone is hopping. Cut it up for rags.");
        }

        private static IEnumerable<(string, Sprite, Color)> MissingIcons()
        {
            var coat = Dev("Equipment Slots/Shoulders");
            yield return ("raw_meat", NK(3), Rgb(1f, 0.55f, 0.55f));
            yield return ("cooked_meat", NK(7), Color.white);
            yield return ("animal_fat", NK(2), Rgb(1f, 0.97f, 0.85f));
            yield return ("wolf_fur", coat, Rgb(0.6f, 0.6f, 0.65f));
            yield return ("boar_hide", coat, Rgb(0.55f, 0.4f, 0.3f));
            yield return ("bone", Dev("Items/Nail"), Rgb(0.95f, 0.93f, 0.85f));
            yield return ("sinew", SpriteAt(FlatIcons + "Link.png"), Rgb(0.9f, 0.6f, 0.55f));
        }

        private static IEnumerable<Recipe> NewRecipes()
        {
            string[] none = new string[0], knife = { "knife" }, hammer = { "hammer" }, saw = { "saw" }, sewing = { "sewing" };
            // tools anyone can make
            yield return Rec("ch1_hammer", "Hammer (stone head)", "Tools", "hammer", 1, "", none, 6f, 0, 15, ("stick", 1), ("stone", 2), ("rope", 1));
            yield return Rec("ch1_hatchet", "Hatchet", "Tools", "hatchet", 1, "", knife, 8f, 1, 25, ("stick", 2), ("flint", 2), ("rope", 1), ("tree_resin", 1));
            yield return Rec("ch1_fishing_rod", "Fishing Rod", "Tools", "fishing_rod", 1, "", knife, 6f, 0, 15, ("stick", 2), ("rope", 2), ("nails", 1));
            yield return Rec("ch1_needle", "Needle & Thread", "Tools", "needle_thread", 1, "", knife, 4f, 0, 10, ("bone", 1), ("sinew", 2));
            yield return Rec("ch1_flashlight", "Wind-up Flashlight", "Tools", "flashlight", 1, "workbench", knife, 10f, 1, 30, ("scrap_metal", 2), ("copper_wire", 2), ("duct_tape", 1));
            // Kowal's forge (hammer + standing at the forge)
            yield return Rec("ch1_pickaxe", "Pickaxe (forged)", "Tools", "pickaxe", 1, "forge", hammer, 12f, 1, 35, ("stick", 2), ("scrap_metal", 4), ("rope", 1));
            yield return Rec("ch1_shovel", "Shovel (forged)", "Tools", "shovel", 1, "forge", hammer, 10f, 1, 30, ("planks", 1), ("scrap_metal", 3));
            yield return Rec("ch1_crowbar", "Crowbar", "Tools", "crowbar", 1, "forge", hammer, 8f, 1, 25, ("scrap_metal", 3));
            yield return Rec("ch1_wrench", "Adjustable Wrench", "Tools", "wrench", 1, "forge", hammer, 8f, 1, 25, ("scrap_metal", 2));
            yield return Rec("ch1_knife", "Hunting Knife (forged)", "Tools", "knife", 1, "forge", hammer, 8f, 1, 25, ("scrap_metal", 2), ("stick", 1), ("rope", 1));
            yield return Rec("ch1_pot", "Cooking Pot", "Tools", "cooking_pot", 1, "forge", hammer, 10f, 1, 25, ("scrap_metal", 3));
            yield return Rec("ch1_sledge", "Sledgehammer", "Tools", "sledgehammer", 1, "forge", hammer, 14f, 2, 45, ("scrap_metal", 6), ("planks", 1), ("rope", 1));
            yield return Rec("ch1_hacksaw", "Hacksaw", "Tools", "hacksaw", 1, "forge", hammer, 10f, 1, 30, ("scrap_metal", 2), ("planks", 1), ("nails", 2));
            // parts
            yield return Rec("ch1_copper_wire", "Strip Copper Wire", "Survival", "copper_wire", 1, "", knife, 4f, 0, 6, ("scrap_metal", 2));
            yield return Rec("ch1_duct_tape", "Duct Tape (sort of)", "Survival", "duct_tape", 1, "", none, 4f, 0, 6, ("rag", 2), ("tree_resin", 2));
            yield return Rec("ch1_planks_saw", "Saw Planks", "Survival", "planks", 2, "", saw, 5f, 0, 10, ("firewood", 2));
            yield return Rec("ch1_boot_rags", "Recycle the Old Boot", "Survival", "rag", 2, "", knife, 3f, 0, 4, ("old_boot", 1));
            // fur clothes (stage 1 of Alex's clothing)
            yield return Rec("ch1_fur_hat", "Fur Hat", "Clothing", "fur_hat", 1, "", sewing, 10f, 1, 20, ("wolf_fur", 2), ("sinew", 1));
            yield return Rec("ch1_fur_coat", "Fur Coat", "Clothing", "fur_coat", 1, "", sewing, 18f, 2, 45, ("wolf_fur", 5), ("boar_hide", 2), ("sinew", 3));
        }

        private static ItemDef Item(string id, string name, ItemCategory cat, Sprite icon, Color tint, int w, int h, int stack, float kg, int value, string desc) =>
            new ItemDef
            {
                id = id, displayName = name, category = cat, icon = icon, iconTint = tint, width = w, height = h, maxStack = stack,
                weight = kg, value = value, description = desc, maxCharges = 1, useSeconds = 2f, useAnimation = "Loot_Eat",
            };

        private static ItemDef AsTool(ItemDef d, string tags, float durability, float damage, EquipSlot slot)
        {
            d.toolTags = tags; d.maxDurability = durability; d.damage = damage; d.slot = slot;
            d.rollsRarity = durability > 0f && damage > 0f;
            return d;
        }

        private static ItemDef AsWear(ItemDef d, EquipSlot slot, float insulation, float waterproof, int pocketsW = 0, int pocketsH = 0)
        {
            d.slot = slot; d.insulation = insulation; d.waterproof = waterproof; d.pocketsW = pocketsW; d.pocketsH = pocketsH;
            d.maxStack = 1; d.rollsRarity = true;
            return d;
        }

        private static Recipe Rec(string id, string name, string category, string output, int outCount, string station, string[] tools,
            float seconds, int level, float xp, params (string id, int n)[] ingredients) =>
            new Recipe
            {
                id = id, displayName = name, category = category, output = new ItemAmount(output, outCount), station = station,
                tools = tools, ingredients = ingredients.Select(i => new ItemAmount(i.id, i.n)).ToArray(),
                seconds = seconds, skill = "Crafting", skillLevel = level, xp = xp,
            };

        private static Color Rgb(float r, float g, float b) => new Color(r, g, b, 1f);
        private static Sprite Dev(string name) => SpriteAt(DV + name + ".png");
        private static Sprite NK(int i) => AssetDatabase.LoadAllAssetsAtPath(NorthKit).OfType<Sprite>().FirstOrDefault(s => s.name == "Icons_" + i);

        /// <summary>The sprite in a PNG; Devion's PNGs came in as plain textures, so switch them to sprites the first time.</summary>
        private static Sprite SpriteAt(string path)
        {
            var s = AssetDatabase.LoadAllAssetsAtPath(path).OfType<Sprite>().FirstOrDefault();
            if (s != null) return s;
            if (!(AssetImporter.GetAtPath(path) is TextureImporter ti)) return null;
            ti.textureType = TextureImporterType.Sprite;
            ti.spriteImportMode = SpriteImportMode.Single;
            ti.alphaIsTransparency = true;
            ti.mipmapEnabled = false;
            ti.SaveAndReimport();
            return AssetDatabase.LoadAllAssetsAtPath(path).OfType<Sprite>().FirstOrDefault();
        }

        // ================================================================ 3. people and quests

        public static string BuildQuests()
        {
            var book = AssetDatabase.LoadAssetAtPath<QuestBook>(BookPath);
            if (book == null) return "  Quests: no Quest Book yet. Run Tools > Smile Quest > 1. Create or update the Quest Book first.\n";
            Undo.RecordObject(book, "Chapter 1 quests");

            int people = 0, quests = 0;
            foreach (var p in People()) { Upsert(book.people, p, x => string.Equals(x.id, p.id, StringComparison.OrdinalIgnoreCase)); people++; }
            foreach (var q in Quests()) { Upsert(book.quests, q, x => x.id == q.id); quests++; }

            // Bubba's toolbox now also pays out his spare wrench.
            var toolbox = book.Quest("q_toolbox");
            if (toolbox != null && !toolbox.items.Any(i => i.item == "wrench"))
            {
                toolbox.items.Add(new ItemReward { item = "wrench", count = 1 });
                toolbox.complete.Add(L("And take this wrench. It's seen things. Mostly the insides of engines."));
            }

            EditorUtility.SetDirty(book);
            AssetDatabase.SaveAssets();
            return $"  Quests: {people} people and {quests} quests written (book now has {book.people.Count} people, {book.quests.Count} quests).\n";
        }

        private static void Upsert<T>(List<T> list, T item, Predicate<T> same)
        {
            int i = list.FindIndex(same);
            if (i >= 0) list[i] = item; else list.Add(item);
        }

        private static QuestLine L(string t) => new QuestLine(t);
        private static List<QuestLine> Ls(params string[] t) => t.Select(x => new QuestLine(x)).ToList();
        private static QuestPerson Person(string id, string name, string obj, params string[] greet) =>
            new QuestPerson { id = id, displayName = name, sceneObject = obj, greetings = Ls(greet) };
        private static QuestStep Talk(string who, string text, params string[] lines) =>
            new QuestStep { kind = StepKind.TalkTo, target = who, count = 1, text = text, lines = Ls(lines) };
        private static QuestStep HandIn(string who, string text, params string[] lines) =>
            new QuestStep { kind = StepKind.HandIn, target = who, count = 1, text = text, lines = Ls(lines) };
        private static QuestStep Collect(string item, int n, string text = "") =>
            new QuestStep { kind = StepKind.Collect, target = item, count = n, text = text };
        private static QuestStep Kill(string what, int n, string text) =>
            new QuestStep { kind = StepKind.Kill, target = what, count = n, text = text };
        private static QuestStep GoTo(Vector3 where, float radius, string text) =>
            new QuestStep { kind = StepKind.GoTo, target = "", position = where, radius = radius, text = text };
        private static List<ItemReward> Pay(params (string id, int n)[] r) => r.Select(x => new ItemReward { item = x.id, count = x.n }).ToList();
        private static List<string> Req(params string[] ids) => ids.ToList();

        private static IEnumerable<QuestPerson> People()
        {
            yield return Person("seb", "Doc Seb", "NPC_Seb",
                "Ah! A test subject! I mean... a visitor. Hello, visitor. Please don't touch the jar.",
                "Science never sleeps. I tried. It kept waking me up with ideas.",
                "Winston and I studied together. He got the hair. I got the volume.");
            yield return Person("mara", "Mara", "NPC_Mara",
                "Mind the planks. Half of them hold you up, the other half are just optimistic.",
                "Fish aren't biting. Too busy staring at the lights, probably.",
                "See the pier across the lake? The Frogman dives in a three-piece suit. Never seen him dry. Never seen him without a tie.");
            yield return Person("kowal", "Kowal", "NPC_Kowal",
                "Kowal means blacksmith. My parents had one job for me.",
                "Hot iron, cold tea, honest work. Two out of three today.",
                "Bring me scrap and I'll make you something that hits back.");
            yield return Person("frogman", "Frogman", "NPC_Frogman",
                "Blub.",
                "Blub blub. (He points at the lake, then at you, then gives you a very serious thumbs up.)",
                "(The Frogman straightens his soaking-wet tie with enormous dignity. Lake water drips from his business suit.)",
                "Blub. (He taps his wristwatch. It is full of water. A tiny fish is living in it.)");
            yield return Person("flush", "Flush", "ToiletMech",
                "Flush, sanitation unit seven, at your service. Please wash your hands. I insist.",
                "I was built to keep things clean. Then the maker vanished and everything got... messy.",
                "If you find the maker, tell him I kept the seat down. Every single day.");
            yield return Person("adam", "Adam", "Adam",
                "...systems idle... Smile module: not found...",
                "(Adam's eyes flicker. He seems to be dreaming about walking.)");
            yield return Person("bandit", "Jackal", "NPC_Bandit",
                "Keep walking, tourist. Unless you're selling robot heads.",
                "The Collector pays in real food. Do YOU pay in real food? Thought not.");
        }

        private static IEnumerable<QuestDef> Quests()
        {
            var lab = GameObject.Find("LabRoot");
            Vector3 labPos = lab ? lab.transform.position : new Vector3(1757f, 115.2f, 1141f);
            var hangar = GameObject.Find("MadScientistCyberfarm/Hangar/HangarRoot");
            Vector3 hangarPos = hangar ? hangar.transform.position : new Vector3(1775f, 120f, 1150f);

            // ---------------------------------------------------------- prologue
            yield return new QuestDef
            {
                id = "q_arrival", title = "Stranded", giver = "",
                description = "A storm, a rockslide, and the road home is gone. Somebody near the old shed is calling for help, and it sounds... like plumbing.",
                steps =
                {
                    Talk("flush", "Find whoever is calling for help by the old shed",
                        "Hello? Anyone? I am... a little bit stuck. Also a toilet. Mostly stuck.",
                        "Oh! A human! The storm dropped half a mountain on me. I am Flush, sanitation unit seven.",
                        "My maker went missing about a year ago. All of us robots went out looking for him. I got as far as this shed. Then the rocks.",
                        "The road down the mountain goes to Bubba's gas station. Bubba fixes things. Maybe he can fix... all of this."),
                    Talk("bubba", "Follow the road down to Bubba's gas station",
                        "Well I'll be. A real human, walking on purpose. Name's Bubba. I fix things: engines, pumps, robots who forgot they're robots.",
                        "Rockslide took the valley road, huh? Then you're stuck here with the rest of us. Welcome to the club. Membership's free, leaving costs extra."),
                },
                complete = Ls("Come back when you want work, kid. I always need hands with fingers on 'em."),
                xp = 40f,
                rumour = "Flush says his maker vanished a year ago, and every robot in the valley went looking for him.",
            };
            yield return new QuestDef
            {
                id = "q_flush_clean", title = "Hygiene Is Important", giver = "flush", requires = Req("q_arrival"),
                description = "Flush the toilet robot would like to be clean again. Very clean. Sparkling, ideally.",
                offer = Ls("My sensors detect... dirt. On me. Everywhere. This is a code brown emergency.",
                           "Please bring me 3 cloth rags. You can tear up an old shirt with a knife. A clean robot is a happy robot."),
                waiting = L("Three rags, please. I am trying very hard not to think about the mud."),
                steps =
                {
                    Collect("rag", 3, "Bring Flush 3 cloth rags"),
                    HandIn("flush", "Give the rags to Flush", "Sparkling. I could cry. I can't, but I could."),
                },
                complete = Ls("Take these bandages. Hygiene first, then heroics."),
                items = Pay(("bandage", 2)),
                xp = 40f,
                rumour = "Flush says some of the robots who went looking for the maker came back strange. Some came back angry.",
            };

            // ---------------------------------------------------------- Doc Seb and Adam
            yield return new QuestDef
            {
                id = "q_farm_on_hill", title = "The Farm on the Hill", giver = "seb",
                description = "Doc Seb, the town's resident mad scientist, wants someone to look inside Winston's old hangar on the hill.",
                offer = Ls("You! You have the face of someone who isn't afraid of a little electricity. Excellent.",
                           "The old farm on the hill is Winston's. His lights blink on their own at night. Blink, blink. In morse, I suspect.",
                           "Go and look at the big hangar. Take notes. If anything walks out, run. If it waves, run faster. If it smiles... call me immediately."),
                waiting = L("The hangar on the hill. I'd go myself, but my lab coat is dry clean only."),
                steps =
                {
                    GoTo(hangarPos, 45f, "Have a look at Winston's hangar on the hill"),
                    Talk("seb", "Tell Doc Seb what you saw",
                        "Robots everywhere? And a metal man lying in the dust, under the hangar? Fascinating. FASCINATING.",
                        "Winston, you magnificent fraud. You almost did it."),
                },
                complete = Ls("Here. Science demands we share. It's mostly a sandwich."),
                items = Pay(("energy_bar", 2)),
                xp = 80f,
                rumour = "Doc Seb says Winston shouted at a robot called Adam for years. Then one day, silence. Just humming.",
            };
            yield return new QuestDef
            {
                id = "q_seb_sparks", title = "Spark of Genius", giver = "seb", requires = Req("q_farm_on_hill"),
                description = "Doc Seb needs copper wire and scrap for an experiment he calls perfectly safe, probably.",
                offer = Ls("Adam! The metal man! If Winston built him, Winston powered him with something ridiculous. I must build something MORE ridiculous.",
                           "Bring me 3 copper wire and 2 scrap metal. Strip the wire out of scrap with a knife, it's in your crafting book under Survival.",
                           "Don't ask what it's for. I don't know yet. That's science."),
                waiting = L("Copper. Wire. Three. The experiment grows impatient. So does the jar."),
                steps =
                {
                    Collect("copper_wire", 3),
                    Collect("scrap_metal", 2),
                    HandIn("seb", "Bring the wire and scrap to Doc Seb", "IT'S ALIVE! ...the jar, I mean. The jar is alive now. Don't worry about the jar."),
                },
                complete = Ls("For your trouble: a flashlight I improved, and a power cell I definitely didn't borrow from Winston's lab.",
                              "Take the cell to Adam. Tell him Seb says hello. Loudly."),
                items = Pay(("flashlight", 1), ("power_cell", 1)),
                xp = 120f,
                rumour = "Doc Seb thinks Adam only needs a power cell, some copper and a gentle kick to wake up.",
            };
            yield return new QuestDef
            {
                id = "q_adam_wakes", title = "Adam Walks... Almost", giver = "seb", requires = Req("q_seb_sparks"),
                description = "Wake Adam, Winston's unfinished robot, in the lab under the farm on the hill.",
                offer = Ls("Off you go, to the lab under the hangar. Take the lift down. Plug the cell into the metal man. If he explodes, take notes.",
                           "Kidding! Mostly. Bring spare copper and scrap too. Winston never finished a wire in his life."),
                waiting = L("Adam, lab, power cell. I'd come, but I'm allergic to explosions."),
                steps =
                {
                    GoTo(labPos, 18f, "Find Adam in the lab under the hangar"),
                    Talk("adam", "Wake Adam up",
                        "...boot sequence... boot sequence... ah.",
                        "Are you... my maker?",
                        "(You tell him: not exactly. But you can fix him.)",
                        "Then please do. My left leg has been asleep for one year, two months and nine days."),
                    Collect("power_cell", 1),
                    Collect("copper_wire", 2),
                    Collect("scrap_metal", 4),
                    HandIn("adam", "Fix Adam with the power cell, wire and scrap",
                        "Power: rising. Legs: wobbly. Morale: surprisingly good.",
                        "Smile module... three percent charged."),
                },
                complete = Ls("(Adam takes one step. Then another. Then sits down, very proudly.)",
                              "I will need upgrades. And a name tag. But walking is a start."),
                xp = 250f,
                rumour = "Adam remembers Winston leaving by the lake road, carrying a glowing case. The lake knows where he went.",
            };

            // ---------------------------------------------------------- Kowal the blacksmith
            yield return new QuestDef
            {
                id = "q_forge_cold", title = "Cold Forge", giver = "kowal",
                description = "Kowal the blacksmith's forge went cold in the storm. No fire, no tools, no fun.",
                offer = Ls("Forge went cold in the storm. A blacksmith with a cold forge is just a big man with a hammer and feelings.",
                           "Bring me 6 firewood and 4 stones and I'll light her up. Then I can make you proper tools."),
                waiting = L("Six firewood, four stones. The forge is getting cold and so is my tea."),
                steps =
                {
                    Collect("firewood", 6),
                    Collect("stone", 4),
                    HandIn("kowal", "Bring the firewood and stones to Kowal", "Hah! Listen to her roar. That's the sound of progress. And mild danger."),
                },
                complete = Ls("Forge is open. Bring scrap and make yourself pickaxes, crowbars, wrenches, pots, the works. Craft them here at the forge, Tools tab.",
                              "And take this hammer. A smith's hammer, not your rock on a stick."),
                items = Pay(("hammer", 1)),
                xp = 80f,
                rumour = "Kowal says robots bring him broken parts at night and leave fish as payment. He has never seen who eats the fish.",
            };
            yield return new QuestDef
            {
                id = "q_forge_wolves", title = "Pelts for Winter", giver = "kowal", requires = Req("q_forge_cold"),
                description = "Winter is coming and Kowal's coat has more holes than a robot's excuse.",
                offer = Ls("Winter's coming and my coat has more holes than a robot's excuse.",
                           "Hunt three wolves and bring me three wolf furs. I'll give you a pickaxe that could split a mountain. Or a medium hill."),
                waiting = L("Three wolf furs. The wolves won't volunteer, I asked."),
                steps =
                {
                    Kill("Wolf", 3, "Hunt wolves"),
                    Collect("wolf_fur", 3),
                    HandIn("kowal", "Bring the furs to Kowal", "Thick, warm, only slightly bitey. Perfect."),
                },
                complete = Ls("Here's your pickaxe. And a needle. Sew yourself a fur hat, you'll look ridiculous and you'll be warm. Mostly the second one."),
                items = Pay(("pickaxe", 1), ("needle_thread", 1)),
                xp = 140f,
                rumour = "Kowal heard the masked bandits get paid for robot heads. Somebody called the Collector wants them.",
            };

            // ---------------------------------------------------------- the lake: Mara and the Frogman
            yield return new QuestDef
            {
                id = "q_mara_fish", title = "Fish Story", giver = "mara",
                description = "Mara has a pier, a rod and zero fish. She suspects the fish know who she is.",
                offer = Ls("Welcome to my pier! Mind the planks.",
                           "The fish won't bite for me. I think they recognise me. Catch three for me?",
                           "Fish from the end of a pier. No rod? Two sticks, two rope, a nail and a knife will do."),
                waiting = L("Three fish. Any fish. I'm not picky. They are."),
                steps =
                {
                    Collect("raw_fish", 3, "Catch 3 fish (fish at a pier)"),
                    HandIn("mara", "Bring the fish to Mara", "Look at them! Ugly, slimy, perfect. Dinner's on me. Literally, I'm cooking."),
                },
                complete = Ls("Grilled. Don't tell the fish."),
                items = Pay(("cooked_fish", 2), ("rope", 2)),
                xp = 90f,
                rumour = "Mara says the Frogman on the far pier dives every night and comes back up holding things that hum.",
            };
            yield return new QuestDef
            {
                id = "q_lake_message", title = "The Frogman's Secret", giver = "mara", requires = Req("q_mara_fish"),
                description = "Mara wants you to visit the silent diver on the pier across the lake and find out what he keeps finding.",
                offer = Ls("See the pier across the lake? Straight across from mine. That's the Frogman's.",
                           "He dives every night and never says a word. Well. He says one word. Go and ask him what's down there."),
                waiting = L("Straight across the lake. Look for the wetsuit. He never takes it off. Ever."),
                steps =
                {
                    Talk("frogman", "Ask the Frogman what's under the lake",
                        "Blub.",
                        "Blub blub. (He draws a round door in the wet planks with his finger. Then a little light above it.)",
                        "BLUB. (He points down, very seriously, then at the middle of the lake.)"),
                    Talk("mara", "Tell Mara what the Frogman said",
                        "A door? Under the lake? With a LIGHT? I knew it. Something old is down there, and it's still switched on."),
                },
                complete = Ls("We'll need a way down. Bubba fixes everything that floats. And plenty of things that don't."),
                xp = 120f,
                rumour = "The Frogman drew a round door with a light above it, somewhere at the bottom of the lake.",
            };
            yield return new QuestDef
            {
                id = "q_frogman_rope", title = "Blub Means Rope", giver = "frogman", requires = Req("q_lake_message"),
                description = "The Frogman needs rope. Five of it. He was very clear about the five.",
                offer = Ls("Blub. (He holds up a frayed rope, then holds up five fingers.)",
                           "Blub? (He looks at you hopefully. His shiny office shoes squelch.)"),
                waiting = L("Blub. (Five fingers. Very patiently.)"),
                steps =
                {
                    Collect("rope", 5),
                    HandIn("frogman", "Give the Frogman 5 rope", "BLUB! (He hugs the rope. Then, more awkwardly, he hugs you.)"),
                },
                complete = Ls("(He reaches into his wetsuit and hands you a bundle of copper wire. It's warm. You decide not to ask.)"),
                items = Pay(("copper_wire", 3), ("scrap_metal", 2)),
                xp = 100f,
                rumour = "The Frogman ties his ropes to something deep under the lake. Something heavy. Something with a hatch.",
            };
            yield return new QuestDef
            {
                id = "q_bubba_sub", title = "Something That Floats", giver = "bubba", requires = Req("q_lake_lights"),
                description = "Bubba wants to fix the wrecked little submarine from the lake. He needs parts.",
                offer = Ls("Lights under the lake? And a wrecked sub in the reeds? Kid, you just said my two favourite words: broken submarine.",
                           "I'll need 8 scrap metal, 2 duct tape and 3 copper wire. Make the tape from rags and resin. Don't tell real duct tape."),
                waiting = L("Eight scrap, two tape, three wire. The sub's not gonna fix itself. I asked nicely."),
                steps =
                {
                    Collect("scrap_metal", 8),
                    Collect("duct_tape", 2),
                    Collect("copper_wire", 3),
                    HandIn("bubba", "Bring the sub parts to Bubba", "Now we're cooking. With diesel. Which you should never cook with."),
                },
                complete = Ls("Engine's coughing, hull's mostly hull. Give me a few days and we'll see what's under that lake.",
                              "Take my old sledge meanwhile. If a rock's in your way, introduce them."),
                items = Pay(("sledgehammer", 1)),
                xp = 200f,
                rumour = "Bubba says the sub still needs a pressure seal from the old factory. Bandits have been camping out there.",
            };

            // ---------------------------------------------------------- bandits, diner
            yield return new QuestDef
            {
                id = "q_bandit_parts", title = "Parts Unknown", giver = "scavenger", requires = Req("q_scrap_bargain"),
                description = "Old Scrap wants to know who is stripping dead robots by the big industrial tanks.",
                offer = Ls("Those masked folk by the tanks? They're pulling parts off dead robots. Good parts. MY parts, by the ancient law of finders keepers.",
                           "Go and have a chat. A polite one. If it goes badly, run in a zig-zag."),
                waiting = L("The big tanks, west of here. Masks, bad manners. You can't miss them."),
                steps =
                {
                    Talk("bandit", "Talk to the masked bandit by the tanks",
                        "Well, well. A tourist. Lost, are we?",
                        "Robot parts? Never heard of them. These? These are... decorations.",
                        "Tell Old Scrap the Collector pays better. And tell him to stop sending tourists."),
                    Talk("scavenger", "Report back to Old Scrap",
                        "The Collector? Huh. That's a name I hoped I'd never hear again.",
                        "Here, take this crowbar. If they come for you, you'll want something with leverage."),
                },
                complete = Ls("And kid? Keep your robot friends close. The Collector likes them in pieces."),
                items = Pay(("crowbar", 1)),
                xp = 130f,
                rumour = "Somebody called the Collector pays bandits for robot heads. Nobody knows who the Collector is, or where the heads go.",
            };
            yield return new QuestDef
            {
                id = "q_lena_coffee", title = "Coffee Emergency", giver = "lena", requires = Req("q_diner_meat"),
                description = "The diner ran out of coffee. Lena is improvising with herbs and running out of patience.",
                offer = Ls("We're out of coffee. The robots brought me a coffee TABLE. I didn't have the heart to tell them.",
                           "Bring me 4 fireweed and 3 raspberries. I'll brew something. It won't be coffee, but it'll be hot and legally a drink."),
                waiting = L("Fireweed and raspberries, hon. My regulars are getting twitchy."),
                steps =
                {
                    Collect("herbs", 4),
                    Collect("raspberries", 3),
                    HandIn("lena", "Bring the herbs and berries to Lena", "Smells like a meadow got angry. Perfect."),
                },
                complete = Ls("Three cups for the road. Free refills if you ever find actual coffee."),
                items = Pay(("herbal_tea", 3)),
                xp = 70f,
                rumour = "Lena says Doc Seb once powered his whole house with a jar of eels. The eels moved out.",
            };
        }

        // ================================================================ 4. the Frogman

        public static string BuildFrogman()
        {
            const string src = "Assets/genSuit/genSuit.fbx";
            var model = AssetDatabase.LoadAssetAtPath<GameObject>(src);
            if (model == null) return "  Frogman: " + src + " not found\n";
            var baseCtrl = AssetDatabase.LoadAssetAtPath<AnimatorController>(ControllerPath);
            if (baseCtrl == null) return "  Frogman: shared StoryNpc controller missing (run Tools > Smile Story > Build story characters)\n";
            EnsureFolder(FrogMatDir);
            var log = new StringBuilder();

            var root = new GameObject("NPC_Frogman");
            try
            {
                var inst = (GameObject)PrefabUtility.InstantiatePrefab(model, root.transform);
                inst.transform.localPosition = Vector3.zero;
                inst.transform.localRotation = Quaternion.identity;

                // the FBX has three LOD meshes; without a LOD group all three would draw on top of each other
                if (inst.GetComponentInChildren<LODGroup>() == null)
                    foreach (var r in inst.GetComponentsInChildren<Renderer>(true))
                        if (r.name.EndsWith("_LOD1") || r.name.EndsWith("_LOD2")) r.gameObject.SetActive(false);

                var mat = FrogmanMaterial(log);
                foreach (var r in inst.GetComponentsInChildren<Renderer>(true))
                {
                    var mats = r.sharedMaterials;
                    for (int i = 0; i < mats.Length; i++) mats[i] = mat;
                    r.sharedMaterials = mats;
                }

                var bounds = RendererBounds(inst);
                if (bounds.size.y > 3f || bounds.size.y < 1f)
                {
                    inst.transform.localScale *= 1.8f / Mathf.Max(0.01f, bounds.size.y);
                    log.Append($"    rescaled from {bounds.size.y:0.00} m to 1.8 m\n");
                    bounds = RendererBounds(inst);
                }

                var avatar = FrogmanAvatar(inst, log);
                var anim = inst.GetComponent<Animator>();
                if (anim == null) anim = inst.AddComponent<Animator>();
                anim.avatar = avatar;
                var idle = LoopingClip("MCU_am_Stand_Idle_StinkyPits", log) ?? LoopingClip("MCU_am_Stand_Idle_03_LookAround", log);
                anim.runtimeAnimatorController = idle != null ? (RuntimeAnimatorController)OverrideIdle("Frogman", baseCtrl, idle) : baseCtrl;
                anim.applyRootMotion = false;
                anim.cullingMode = AnimatorCullingMode.CullUpdateTransforms;

                var col = root.AddComponent<CapsuleCollider>();
                col.height = Mathf.Clamp(bounds.size.y, 1.2f, 2.3f);
                col.radius = 0.3f;
                col.center = new Vector3(0f, col.height * 0.5f, 0f);

                var npc = root.AddComponent<StoryNpc>();
                var so = new SerializedObject(npc);
                so.FindProperty("_displayName").stringValue = "Frogman";
                so.FindProperty("_storyRole").stringValue = "Silent diver in a soaking-wet business suit, on the pier across the lake from Mara. Only ever says 'Blub'. Knows what's under the lake.";
                so.FindProperty("_pose").enumValueIndex = (int)StoryNpcPose.Idle;
                so.ApplyModifiedPropertiesWithoutUndo();

                string path = PrefabDir + "/NPC_Frogman.prefab";
                PrefabUtility.SaveAsPrefabAsset(root, path);
                log.Insert(0, $"  Frogman: {path}, {bounds.size.y:0.00} m tall, avatar {(avatar != null && avatar.isHuman && avatar.isValid ? "humanoid" : "NOT humanoid (stands still)")}, idle {(idle ? idle.name : "none")}\n");
            }
            catch (Exception e) { log.Insert(0, "  Frogman: FAILED " + e.Message + "\n"); }
            finally { Object.DestroyImmediate(root); }
            AssetDatabase.SaveAssets();
            return log.ToString();
        }

        private static Material FrogmanMaterial(StringBuilder log)
        {
            string path = FrogMatDir + "/Frogman_Wetsuit.mat";
            var m = AssetDatabase.LoadAssetAtPath<Material>(path);
            if (m != null) return m;
            const string tex = "Assets/genSuit/Textures/Dark Blue/genSuit_DarkBlue_";
            m = new Material(Shader.Find("HDRP/Lit")) { name = "Frogman_Wetsuit" };
            var d = AssetDatabase.LoadAssetAtPath<Texture2D>(tex + "D.tif");
            var n = AssetDatabase.LoadAssetAtPath<Texture2D>(tex + "NM.tif");
            m.SetTexture("_BaseColorMap", d);
            m.SetColor("_BaseColor", d != null ? Color.white : new Color(0.1f, 0.14f, 0.22f));
            if (n != null && AssetImporter.GetAtPath(AssetDatabase.GetAssetPath(n)) is TextureImporter ti)
            {
                if (ti.textureType != TextureImporterType.NormalMap) { ti.textureType = TextureImporterType.NormalMap; ti.SaveAndReimport(); }
                m.SetTexture("_NormalMap", n);
                m.SetFloat("_NormalScale", 1f);
            }
            m.SetFloat("_Metallic", 0f);
            m.SetFloat("_Smoothness", 0.62f);   // wet rubber
            AssetDatabase.CreateAsset(m, path);
            HDShaderUtils.ResetMaterialKeywords(m);
            var smile = Shader.Find("Smile/Character");   // same look as the rest of the cast
            if (smile != null) m.shader = smile;
            EditorUtility.SetDirty(m);
            log.Append($"    material {path} ({m.shader.name})\n");
            return m;
        }

        /// <summary>
        /// genSuit is imported as Generic. Rather than changing the pack's import settings, build a humanoid avatar
        /// for its (Mixamo-style) bones, so the shared humanoid idle clips play on it.
        /// </summary>
        private static Avatar FrogmanAvatar(GameObject modelRoot, StringBuilder log)
        {
            string path = AnimDir + "/Frogman_Avatar.asset";
            var existing = AssetDatabase.LoadAssetAtPath<Avatar>(path);
            if (existing != null && existing.isHuman && existing.isValid) return existing;

            const string p = "genSuit_";
            var map = new Dictionary<string, string>
            {
                { "Hips", "Hips" }, { "Spine", "Spine" }, { "Chest", "Spine1" }, { "Neck", "Neck" }, { "Head", "Head" },
                { "LeftShoulder", "LeftShoulder" }, { "LeftUpperArm", "LeftArm" }, { "LeftLowerArm", "LeftForeArm" }, { "LeftHand", "LeftHand" },
                { "RightShoulder", "RightShoulder" }, { "RightUpperArm", "RightArm" }, { "RightLowerArm", "RightForeArm" }, { "RightHand", "RightHand" },
                { "LeftUpperLeg", "LeftUpLeg" }, { "LeftLowerLeg", "LeftLeg" }, { "LeftFoot", "LeftFoot" }, { "LeftToes", "LeftToeBase" },
                { "RightUpperLeg", "RightUpLeg" }, { "RightLowerLeg", "RightLeg" }, { "RightFoot", "RightFoot" }, { "RightToes", "RightToeBase" },
            };
            foreach (var side in new[] { "Left", "Right" })
                foreach (var (finger, bone) in new[] { ("Thumb", "Thumb"), ("Index", "Index"), ("Middle", "Middle") })
                {
                    map[$"{side} {finger} Proximal"] = $"{side}Hand{bone}1";
                    map[$"{side} {finger} Intermediate"] = $"{side}Hand{bone}2";
                    map[$"{side} {finger} Distal"] = $"{side}Hand{bone}3";
                }

            var all = modelRoot.GetComponentsInChildren<Transform>(true);
            var names = new HashSet<string>(all.Select(t => t.name));
            var human = map.Where(kv => names.Contains(p + kv.Value))
                .Select(kv => new HumanBone { humanName = kv.Key, boneName = p + kv.Value, limit = new HumanLimit { useDefaultValues = true } })
                .ToArray();
            var skeleton = all.Select(t => new SkeletonBone { name = t.name, position = t.localPosition, rotation = t.localRotation, scale = t.localScale }).ToArray();
            var desc = new HumanDescription
            {
                human = human, skeleton = skeleton,
                upperArmTwist = 0.5f, lowerArmTwist = 0.5f, upperLegTwist = 0.5f, lowerLegTwist = 0.5f,
                armStretch = 0.05f, legStretch = 0.05f, feetSpacing = 0f, hasTranslationDoF = false,
            };
            var avatar = AvatarBuilder.BuildHumanAvatar(modelRoot, desc);
            avatar.name = "Frogman_Avatar";
            if (!avatar.isValid || !avatar.isHuman)
            {
                log.Append($"    avatar build failed ({human.Length} bones mapped)\n");
                return null;
            }
            if (existing != null) AssetDatabase.DeleteAsset(path);
            AssetDatabase.CreateAsset(avatar, path);
            log.Append($"    avatar {path} ({human.Length} bones mapped)\n");
            return avatar;
        }

        /// <summary>Finds a MoCap Central clip by name and makes sure it loops (the pack imports some clips as one-shots).</summary>
        private static AnimationClip LoopingClip(string name, StringBuilder log)
        {
            string path = AssetDatabase.FindAssets(name).Select(g => AssetDatabase.GUIDToAssetPath(g))
                .FirstOrDefault(x => x.EndsWith(".fbx", StringComparison.OrdinalIgnoreCase) && Path.GetFileNameWithoutExtension(x) == name);
            if (path == null) { log.Append($"    clip {name} not found\n"); return null; }
            var clip = LoadClip(path);
            if (clip != null && !clip.isLooping && AssetImporter.GetAtPath(path) is ModelImporter mi)
            {
                var clips = mi.clipAnimations;
                if (clips == null || clips.Length == 0) clips = mi.defaultClipAnimations;
                foreach (var c in clips) c.loopTime = true;
                mi.clipAnimations = clips;
                mi.SaveAndReimport();
                clip = LoadClip(path);
                log.Append($"    {name}: set to loop\n");
            }
            return clip;
        }

        private static AnimationClip LoadClip(string path) =>
            AssetDatabase.LoadAllAssetsAtPath(path).OfType<AnimationClip>().FirstOrDefault(c => !c.name.StartsWith("__preview"));

        /// <summary>Per-character copy of the shared StoryNpc animator whose Idle plays the given clip (same as the cast builder).</summary>
        private static AnimatorOverrideController OverrideIdle(string id, AnimatorController baseCtrl, AnimationClip idle)
        {
            string path = $"{AnimDir}/StoryNpc_{id}.overrideController";
            var ov = AssetDatabase.LoadAssetAtPath<AnimatorOverrideController>(path);
            if (ov == null)
            {
                ov = new AnimatorOverrideController(baseCtrl);
                AssetDatabase.CreateAsset(ov, path);
            }
            ov.runtimeAnimatorController = baseCtrl;
            var idleState = baseCtrl.layers[0].stateMachine.states.Select(s => s.state).FirstOrDefault(s => s.name == "Idle");
            var shared = idleState != null ? idleState.motion as AnimationClip : null;
            var pairs = new List<KeyValuePair<AnimationClip, AnimationClip>>();
            ov.GetOverrides(pairs);
            for (int i = 0; i < pairs.Count; i++)
                pairs[i] = new KeyValuePair<AnimationClip, AnimationClip>(pairs[i].Key, pairs[i].Key == shared ? idle : null);
            ov.ApplyOverrides(pairs);
            EditorUtility.SetDirty(ov);
            return ov;
        }

        // ================================================================ 5. the story world

        public static string BuildWorld()
        {
            var scene = SceneManager.GetSceneByName("SmileMap");
            if (!scene.IsValid() || !scene.isLoaded) return "  World: open SmileMap first\n";
            var log = new StringBuilder("  World:\n");
            Undo.IncrementCurrentGroup();
            int group = Undo.GetCurrentGroup();
            Undo.SetCurrentGroupName("Chapter 1 story world");
            try
            {
                RemoveWorld(scene, log);
                var root = new GameObject(RootName);
                SceneManager.MoveGameObjectToScene(root, scene);
                Undo.RegisterCreatedObjectUndo(root, "Story world");

                LakeInfo(out var center, out float water, log);
                BuildPiers(root.transform, center, water, log);
                PlaceKowal(root.transform, log);
                DocSeb(root.transform, log);
                BanditCamp(root.transform, log);
                StockTraders(log);
                StartingKit(log);
                EditorSceneManager.MarkSceneDirty(scene);
            }
            catch (Exception e) { log.AppendLine("    FAILED: " + e); }
            Undo.CollapseUndoOperations(group);
            return log.ToString();
        }

        private static void RemoveWorld(Scene scene, StringBuilder log)
        {
            var root = scene.GetRootGameObjects().FirstOrDefault(g => g.name == RootName);
            if (root == null) return;
            var maraSpot = root.transform.Find(RestoreMara);
            var mara = FindInScene(scene, "NPC_Mara");
            if (maraSpot != null && mara != null)
            {
                Undo.RecordObject(mara.transform, "Restore Mara");
                mara.transform.SetPositionAndRotation(maraSpot.position, maraSpot.rotation);
            }
            var seb = FindInScene(scene, "NPC_Seb");
            if (root.transform.Find(RestoreSeb) != null && seb != null)
            {
                var npc = seb.GetComponent<StoryNpc>();
                if (npc != null && PrefabUtility.IsPartOfPrefabInstance(npc)) PrefabUtility.RevertObjectOverride(npc, InteractionMode.UserAction);
                var anim = seb.GetComponentInChildren<Animator>();
                if (anim != null && PrefabUtility.IsPartOfPrefabInstance(anim)) PrefabUtility.RevertObjectOverride(anim, InteractionMode.UserAction);
            }
            Undo.DestroyObjectImmediate(root);
            log.AppendLine("    removed the previous story world (Mara and Seb put back)");
        }

        // ---------------------------------------------------------------- lake and piers

        private static void LakeInfo(out Vector3 center, out float water, StringBuilder log)
        {
            center = new Vector3(2048f, 40f, 2048f);
            water = 40f;
            var lake = GameObject.Find("SmileMap/Water/Lake");
            if (lake == null) { log.AppendLine("    lake object not found, using (2048, 40, 2048)"); return; }
            var r = lake.GetComponent<Renderer>();
            if (r != null)
            {
                center = r.bounds.center;
                water = r.bounds.max.y;
            }
            else water = lake.transform.position.y;
            center.y = water;
            log.AppendLine($"    lake centre ({center.x:0}, {center.z:0}), water at {water:0.00}");
        }

        private sealed class Piece
        {
            public GameObject Prefab;
            public Vector3 Along;   // local direction from the pivot into the piece
            public Vector3 Across;  // local sideways axis
            public float Near, Length, Deck, Width, AcrossCenter;
        }

        /// <summary>Measures a pier prefab: which way it runs from its pivot, how long and wide it is, and its deck height.</summary>
        private static Piece Measure(GameObject prefab)
        {
            var temp = (GameObject)PrefabUtility.InstantiatePrefab(prefab);
            try
            {
                temp.transform.SetPositionAndRotation(new Vector3(0f, -2000f, 0f), Quaternion.identity);
                Physics.SyncTransforms();
                var b = RendererBounds(temp);
                Vector3 min = b.min - temp.transform.position, max = b.max - temp.transform.position;
                var piece = new Piece { Prefab = prefab };
                bool alongX = (max.x - min.x) >= (max.z - min.z);
                if (alongX)
                {
                    bool negative = -min.x > max.x;
                    piece.Along = negative ? Vector3.left : Vector3.right;
                    piece.Near = negative ? -max.x : min.x;
                    piece.Length = max.x - min.x;
                    piece.Width = max.z - min.z;
                    piece.Across = Vector3.forward;
                    piece.AcrossCenter = (min.z + max.z) * 0.5f;
                }
                else
                {
                    bool negative = -min.z > max.z;
                    piece.Along = negative ? Vector3.back : Vector3.forward;
                    piece.Near = negative ? -max.z : min.z;
                    piece.Length = max.z - min.z;
                    piece.Width = max.x - min.x;
                    piece.Across = Vector3.right;
                    piece.AcrossCenter = (min.x + max.x) * 0.5f;
                }
                // deck height: shoot down at the middle of the piece and keep the top hit on the piece itself
                piece.Deck = max.y;
                Vector3 mid = temp.transform.position + piece.Along * (piece.Near + piece.Length * 0.5f);
                foreach (var h in Physics.RaycastAll(mid + Vector3.up * 30f, Vector3.down, 60f, ~0, QueryTriggerInteraction.Ignore).OrderBy(x => x.distance))
                    if (h.collider.transform.IsChildOf(temp.transform)) { piece.Deck = h.point.y - temp.transform.position.y; break; }
                return piece;
            }
            finally { Object.DestroyImmediate(temp); }
        }

        private static void BuildPiers(Transform root, Vector3 center, float water, StringBuilder log)
        {
            var a = AssetDatabase.LoadAssetAtPath<GameObject>(DockA);
            var b = AssetDatabase.LoadAssetAtPath<GameObject>(DockB);
            if (a == null || b == null) { log.AppendLine("    pier pieces (Flooded Grounds docking) not found, no piers"); return; }
            var pa = Measure(a);
            var pb = Measure(b);
            log.AppendLine($"    pier piece A {pa.Length:0.0} x {pa.Width:0.0} m deck +{pa.Deck:0.00}, B {pb.Length:0.0} x {pb.Width:0.0} m deck +{pb.Deck:0.00}");

            var pieces = new[] { pa, pa, pb };

            // pier 1: straight out from the lake cabin towards the middle of the lake
            var cabin = GameObject.Find("Cabin1_DM");
            Vector3 c = cabin != null ? cabin.transform.position : new Vector3(2214.9f, 45.45f, 2205f);
            Vector3 dir1 = Flat(center - c).normalized;
            Vector3 front = CabinFront(cabin, c, dir1);
            Vector3 base1 = FindShore(front, dir1, water);
            var near1 = ObstaclesNear(base1, 70f);
            var pier1 = BuildPier(root, "Pier - Cabin (Mara)", base1, dir1, water, pieces, log);
            if (pier1 != null) PushRocksAside(pier1, near1, pieces, log);

            // pier 2: the same line, on the far side of the lake, facing back at pier 1,
            // nudged along the shore (at most 12 degrees round the lake) to the clearest spot
            Vector3 mirror = center + Flat(center - c);
            var near2 = ObstaclesNear(mirror, 120f);
            Vector3 dir2 = Flat(center - mirror).normalized;
            Vector3 base2 = FindShore(mirror - dir2 * 30f, dir2, water);
            int best = int.MaxValue;
            float bestAngle = 0f;
            foreach (float ang in new[] { 0f, 3f, -3f, 6f, -6f, 9f, -9f, 12f, -12f })
            {
                Vector3 m = center + Quaternion.Euler(0f, ang, 0f) * Flat(mirror - center);
                Vector3 d2 = Flat(center - m).normalized;
                Vector3 b2 = FindShore(m - d2 * 30f, d2, water);
                float g = TerrainHeight(b2);
                if (float.IsNaN(g)) continue;
                int n = InTheWay(near2, b2, d2, Mathf.Max(water + 0.45f, g + 0.1f), pieces).Count;
                if (n < best) { best = n; base2 = b2; dir2 = d2; bestAngle = ang; }
                if (n == 0) break;
            }
            if (bestAngle != 0f) log.AppendLine($"    far pier nudged {bestAngle:+0;-0} degrees along the shore, where nothing pokes through the planks");
            var pier2 = BuildPier(root, "Pier - Far Shore (Frogman)", base2, dir2, water, pieces, log);
            if (pier2 != null) PushRocksAside(pier2, near2, pieces, log);

            // Mara moves from the north shore to her pier; remember where she stood
            var scene = root.gameObject.scene;
            var mara = FindInScene(scene, "NPC_Mara");
            if (mara != null && pier1 != null)
            {
                var spot = new GameObject(RestoreMara);
                Undo.RegisterCreatedObjectUndo(spot, "restore spot");
                spot.transform.SetParent(root, false);
                spot.transform.SetPositionAndRotation(mara.transform.position, mara.transform.rotation);
                spot.SetActive(false);
                Undo.RecordObject(mara.transform, "Mara to her pier");
                mara.transform.SetPositionAndRotation(OnDeck(pier1, pier1.End + pier1.Side * 1.3f), Quaternion.LookRotation(pier1.Dir));
                log.AppendLine($"    Mara moved to her pier at ({mara.transform.position.x:0.0}, {mara.transform.position.y:0.00}, {mara.transform.position.z:0.0})");
            }
            else log.AppendLine("    NPC_Mara not found, pier 1 has no one on it");

            var frogPrefab = AssetDatabase.LoadAssetAtPath<GameObject>(PrefabDir + "/NPC_Frogman.prefab");
            if (frogPrefab != null && pier2 != null)
            {
                var frog = (GameObject)PrefabUtility.InstantiatePrefab(frogPrefab, scene);
                Undo.RegisterCreatedObjectUndo(frog, "Frogman");
                frog.transform.SetParent(root, true);
                frog.transform.SetPositionAndRotation(OnDeck(pier2, pier2.End + pier2.Side * 1.3f), Quaternion.LookRotation(pier2.Dir));
                log.AppendLine($"    Frogman on the far pier at ({frog.transform.position.x:0.0}, {frog.transform.position.y:0.00}, {frog.transform.position.z:0.0})");
            }
            else log.AppendLine("    NPC_Frogman prefab missing (run step 4), pier 2 has no one on it");

            if (pier1 != null) FishingSpotOn(pier1, "Mara's pier", water, log);
            if (pier2 != null) FishingSpotOn(pier2, "Frogman's pier", water, log);
            if (pier1 != null) Lantern(pier1, new Color(1f, 0.78f, 0.5f));
            if (pier2 != null) Lantern(pier2, new Color(0.45f, 0.95f, 1f));   // the Frogman likes the lake lights
        }

        private sealed class PierInfo
        {
            public Transform Root;
            public Vector3 Dir, Side, Base, End, Middle;
            public float Deck;
        }

        private static PierInfo BuildPier(Transform root, string name, Vector3 start, Vector3 dir, float water, Piece[] pieces, StringBuilder log)
        {
            float ground = TerrainHeight(start);
            if (float.IsNaN(ground)) { log.AppendLine($"    {name}: no terrain at ({start.x:0}, {start.z:0}), skipped"); return null; }
            float deck = Mathf.Max(water + 0.45f, ground + 0.1f);

            var pier = new GameObject(name);
            Undo.RegisterCreatedObjectUndo(pier, name);
            pier.transform.SetParent(root, false);
            pier.transform.position = new Vector3(start.x, deck, start.z);

            float d = 0f;
            foreach (var p in pieces)
            {
                var go = (GameObject)PrefabUtility.InstantiatePrefab(p.Prefab, root.gameObject.scene);
                Undo.RegisterCreatedObjectUndo(go, "pier piece");
                go.transform.SetParent(pier.transform, true);
                float yaw = Mathf.Atan2(dir.x, dir.z) * Mathf.Rad2Deg - Mathf.Atan2(p.Along.x, p.Along.z) * Mathf.Rad2Deg;
                var rot = Quaternion.Euler(0f, yaw, 0f);
                go.transform.rotation = rot;
                go.transform.position = new Vector3(start.x, deck - p.Deck, start.z) + dir * (d - p.Near) - rot * (p.Across * p.AcrossCenter);
                d += p.Length - 0.06f;
            }

            var info = new PierInfo
            {
                Root = pier.transform, Dir = dir, Side = Vector3.Cross(Vector3.up, dir).normalized, Deck = deck,
                Base = new Vector3(start.x, deck, start.z),
            };
            info.End = info.Base + dir * (d - pieces[pieces.Length - 1].Length * 0.35f);
            info.Middle = info.Base + dir * (pieces[0].Length * 1.5f);
            Physics.SyncTransforms();
            info.End.y = DeckAt(pier.transform, info.End, deck);
            info.Middle.y = DeckAt(pier.transform, info.Middle, deck);

            float endDepth = water - TerrainHeight(info.Base + dir * d);
            log.AppendLine($"    {name}: starts on the shore at ({start.x:0.0}, {start.z:0.0}), ground {ground:0.00}, deck {deck:0.00}, {d:0} m long, water {endDepth:0.0} m deep at the end");
            ReportClutter(pier.transform, info, d, pieces.Max(p => p.Width), log);
            return info;
        }

        /// <summary>The point on the planks; if it would be off the edge, the same distance along the middle of the pier.</summary>
        private static Vector3 OnDeck(PierInfo pier, Vector3 p)
        {
            foreach (var h in Physics.RaycastAll(new Vector3(p.x, pier.Deck + 6f, p.z), Vector3.down, 12f, ~0, QueryTriggerInteraction.Ignore).OrderBy(x => x.distance))
                if (h.collider.transform.IsChildOf(pier.Root)) return h.point;
            return pier.End;
        }

        /// <summary>Top of the pier's own colliders under a point (so NPCs stand on the planks, not in them).</summary>
        private static float DeckAt(Transform pier, Vector3 p, float fallback)
        {
            foreach (var h in Physics.RaycastAll(new Vector3(p.x, fallback + 6f, p.z), Vector3.down, 12f, ~0, QueryTriggerInteraction.Ignore).OrderBy(x => x.distance))
                if (h.collider.transform.IsChildOf(pier)) return h.point.y;
            return fallback;
        }

        /// <summary>Logs anything already standing where the pier goes (rocks, plants, trees). Nothing is moved or deleted.</summary>
        private static void ReportClutter(Transform pier, PierInfo info, float length, float width, StringBuilder log)
        {
            var mid = info.Base + info.Dir * (length * 0.5f) + Vector3.up * 1.5f;
            var rot = Quaternion.LookRotation(info.Dir);
            var half = new Vector3(width * 0.5f, 1.4f, length * 0.5f);
            var hits = Physics.OverlapBox(mid, half, rot, ~0, QueryTriggerInteraction.Ignore)
                .Where(h => !h.transform.IsChildOf(pier) && !(h is TerrainCollider))
                .Select(h => h.transform.root.name + "/" + h.name).Distinct().Take(8).ToList();
            int trees = 0;
            foreach (var t in Terrain.activeTerrains)
            {
                var td = t.terrainData;
                if (td == null) continue;
                Vector3 o = t.transform.position, s = td.size;
                foreach (var ti in td.treeInstances)
                {
                    var wp = Vector3.Scale(ti.position, s) + o;
                    var local = Quaternion.Inverse(rot) * (wp - mid);
                    if (Mathf.Abs(local.x) < half.x + 0.5f && Mathf.Abs(local.z) < half.z && wp.y < mid.y + 1.5f && wp.y > mid.y - 8f) trees++;
                }
            }
            if (hits.Count > 0 || trees > 0)
                log.AppendLine($"      already there: {string.Join(", ", hits)}{(trees > 0 ? $" + {trees} terrain trees" : "")} (left as they are)");
        }

        private static void FishingSpotOn(PierInfo pier, string label, float water, StringBuilder log)
        {
            var go = new GameObject("Fishing Spot - " + label);
            Undo.RegisterCreatedObjectUndo(go, "fishing spot");
            go.transform.SetParent(pier.Root, false);
            go.transform.SetPositionAndRotation(pier.Middle - pier.Side * 1.0f, Quaternion.LookRotation(-pier.Side));
            var spot = go.AddComponent<FishingSpot>();
            var actor = go.GetComponent<QuestActor>();
            actor.Setup("fishing_" + label.ToLowerInvariant().Replace("'", "").Replace(' ', '_'), label, "Fish at");
            var so = new SerializedObject(spot);
            so.FindProperty("_spotName").stringValue = label;
            so.FindProperty("_waterHeight").floatValue = water;
            so.FindProperty("_castDistance").floatValue = 5.5f;
            so.ApplyModifiedPropertiesWithoutUndo();
            EditorUtility.SetDirty(actor);
            log.AppendLine($"    fishing spot \"{label}\" on the middle of the pier");
        }

        private static void Lantern(PierInfo pier, Color color)
        {
            var go = new GameObject("Pier Lantern");
            Undo.RegisterCreatedObjectUndo(go, "pier lantern");
            go.transform.SetParent(pier.Root, false);
            go.transform.position = pier.End - pier.Side * 1.6f + Vector3.up * 2.2f;
            var l = go.AddComponent<Light>();
            if (go.GetComponent<HDAdditionalLightData>() == null) go.AddComponent<HDAdditionalLightData>();
            l.type = LightType.Point;
            l.color = color;
            l.range = 9f;
            l.intensity = 500f;
            l.shadows = LightShadows.None;
        }

        /// <summary>Walks from the cabin towards the lake until it is out of the cabin's colliders, plus a little porch room.</summary>
        private static Vector3 CabinFront(GameObject cabin, Vector3 c, Vector3 dir)
        {
            if (cabin == null) return c + dir * 10f;
            Physics.SyncTransforms();
            var colliders = cabin.GetComponentsInChildren<Collider>();
            var renderers = cabin.GetComponentsInChildren<Renderer>();
            for (float s = 0f; s < 40f; s += 0.5f)
            {
                var p = c + dir * s;
                bool inside;
                if (colliders.Length > 0)
                    inside = Physics.RaycastAll(new Vector3(p.x, c.y + 20f, p.z), Vector3.down, 60f, ~0, QueryTriggerInteraction.Ignore)
                        .Any(h => h.collider.transform.IsChildOf(cabin.transform));
                else
                    inside = renderers.Any(r => r.bounds.Contains(new Vector3(p.x, r.bounds.center.y, p.z)));
                if (!inside) return p + dir * 2.5f;
            }
            return c + dir * 12f;
        }

        /// <summary>From a point on land, walks towards the lake to where the ground is just above the water.</summary>
        private static Vector3 FindShore(Vector3 from, Vector3 dir, float water)
        {
            for (float s = 0f; s < 200f; s += 0.5f)
            {
                var p = from + dir * s;
                float g = TerrainHeight(p);
                if (!float.IsNaN(g) && g <= water + 0.15f) return p - dir * 1f;
            }
            return from;
        }

        // ---------------------------------------------------------------- keeping the planks clear

        /// <summary>A boulder from a SmileMap rock field (Field set) or a terrain tree (Field null), flattened to a circle.</summary>
        private sealed class Obstacle
        {
            public Vector3 Center;
            public float Radius, Top;
            public global::SmileMap.InstancedRockField Field;
            public int Index;
        }

        /// <summary>
        /// Rock-field boulders and terrain trees (grass left out) near a point. The rock fields draw their boulders
        /// without GameObjects and only get colliders in play mode, so physics checks in the editor can't see them.
        /// </summary>
        private static List<Obstacle> ObstaclesNear(Vector3 around, float radius)
        {
            var list = new List<Obstacle>();
            float r2 = radius * radius;
            foreach (var f in Object.FindObjectsByType<global::SmileMap.InstancedRockField>(FindObjectsInactive.Exclude))
            {
                if (f.protos == null || f.protos.Length == 0 || f.data == null) continue;
                for (int i = 0; i < f.Count; i++)
                {
                    var m = f.InstanceMatrix(i);
                    if (Flat(m.GetPosition() - around).sqrMagnitude > r2) continue;
                    var b = WorldBounds(m, f.protos[Mathf.Clamp(f.InstanceProto(i), 0, f.protos.Length - 1)].localBounds);
                    list.Add(new Obstacle { Center = b.center, Radius = Mathf.Max(b.extents.x, b.extents.z) * 0.85f, Top = b.max.y, Field = f, Index = i });
                }
            }
            var sizes = new Dictionary<GameObject, Bounds>();
            foreach (var t in Terrain.activeTerrains)
            {
                var td = t != null ? t.terrainData : null;
                if (td == null) continue;
                Vector3 o = t.transform.position, size = td.size;
                if (around.x < o.x - radius || around.x > o.x + size.x + radius || around.z < o.z - radius || around.z > o.z + size.z + radius) continue;
                var protos = td.treePrototypes;
                foreach (var ti in td.treeInstances)
                {
                    var wp = Vector3.Scale(ti.position, size) + o;
                    if (Flat(wp - around).sqrMagnitude > r2) continue;
                    if (ti.prototypeIndex < 0 || ti.prototypeIndex >= protos.Length) continue;
                    var prefab = protos[ti.prototypeIndex].prefab;
                    if (prefab == null || prefab.name.StartsWith("Prefab_grass", StringComparison.OrdinalIgnoreCase)) continue;
                    if (!sizes.TryGetValue(prefab, out var b)) sizes[prefab] = b = PrefabMeshBounds(prefab);
                    float r = Mathf.Max(Mathf.Abs(b.min.x), b.max.x, Mathf.Abs(b.min.z), b.max.z) * ti.widthScale * 0.8f;
                    list.Add(new Obstacle { Center = wp, Radius = r, Top = wp.y + b.max.y * ti.heightScale });
                }
            }
            return list;
        }

        /// <summary>Each piece's stretch along the pier (from its base) and half its width, as BuildPier lays them.</summary>
        private static List<(float start, float end, float half)> Spans(Piece[] pieces)
        {
            var spans = new List<(float start, float end, float half)>();
            float d = 0f;
            foreach (var p in pieces) { spans.Add((d, d + p.Length, p.Width * 0.5f)); d += p.Length - 0.06f; }
            return spans;
        }

        /// <summary>The obstacles that would stick up through the planks of a pier on this line, and how far each must go sideways to clear them.</summary>
        private static List<(Obstacle o, float push, float across)> InTheWay(List<Obstacle> obstacles, Vector3 start, Vector3 dir, float deck, Piece[] pieces)
        {
            var spans = Spans(pieces);
            var side = Vector3.Cross(Vector3.up, dir).normalized;
            var hits = new List<(Obstacle o, float push, float across)>();
            foreach (var o in obstacles)
            {
                if (o.Top < deck - 0.25f) continue;
                var rel = Flat(o.Center - start);
                float along = Vector3.Dot(rel, dir), across = Vector3.Dot(rel, side);
                float half = -1f;
                foreach (var s in spans)
                    if (along > s.start - o.Radius && along < s.end + o.Radius) half = Mathf.Max(half, s.half);
                if (half < 0f || Mathf.Abs(across) >= half + o.Radius) continue;
                hits.Add((o, half + o.Radius + 0.3f - Mathf.Abs(across), across));
            }
            return hits;
        }

        /// <summary>
        /// Rolls rock-field boulders that stick up through the planks off to the side of the pier, following the ground
        /// (recorded for Ctrl+Z; removing the story world leaves them where they now lie). Terrain trees and plants are only counted.
        /// </summary>
        private static void PushRocksAside(PierInfo pier, List<Obstacle> obstacles, Piece[] pieces, StringBuilder log)
        {
            var touched = new HashSet<global::SmileMap.InstancedRockField>();
            int moved = 0, left = 0;
            foreach (var (o, push, across) in InTheWay(obstacles, pier.Base, pier.Dir, pier.Deck, pieces))
            {
                if (o.Field == null) { left++; continue; }
                var f = o.Field;
                if (touched.Add(f)) Undo.RecordObject(f, "Roll rocks off the pier");
                var oldPos = f.InstanceMatrix(o.Index).GetPosition();
                var newPos = oldPos + pier.Side * (across >= 0f ? push : -push);
                float g0 = TerrainHeight(oldPos), g1 = TerrainHeight(newPos);
                if (!float.IsNaN(g0) && !float.IsNaN(g1)) newPos.y += g1 - g0;
                var local = f.transform.InverseTransformPoint(newPos);
                int k = o.Index * global::SmileMap.InstancedRockField.Stride;
                f.data[k + 1] = local.x;
                f.data[k + 2] = local.y;
                f.data[k + 3] = local.z;
                o.Center += newPos - oldPos;
                moved++;
            }
            foreach (var f in touched) { f.Build(); EditorUtility.SetDirty(f); }
            if (moved > 0) log.AppendLine($"      rolled {moved} boulder{(moved == 1 ? "" : "s")} off the planks to the side");
            if (left > 0) log.AppendLine($"      {left} terrain stone{(left == 1 ? "" : "s")}/plant{(left == 1 ? "" : "s")} still poke through the planks (left as they are)");
        }

        /// <summary>Mesh bounds of a prefab in its own space (works on prefab assets, whose renderers have no bounds).</summary>
        private static Bounds PrefabMeshBounds(GameObject prefab)
        {
            var b = new Bounds();
            bool any = false;
            var inv = prefab.transform.worldToLocalMatrix;
            foreach (var mf in prefab.GetComponentsInChildren<MeshFilter>(true))
            {
                if (mf.sharedMesh == null) continue;
                var mb = WorldBounds(inv * mf.transform.localToWorldMatrix, mf.sharedMesh.bounds);
                if (!any) { b = mb; any = true; } else b.Encapsulate(mb);
            }
            return b;
        }

        private static Bounds WorldBounds(Matrix4x4 m, Bounds b)
        {
            var e = b.extents;
            var ax = m.MultiplyVector(new Vector3(e.x, 0f, 0f));
            var ay = m.MultiplyVector(new Vector3(0f, e.y, 0f));
            var az = m.MultiplyVector(new Vector3(0f, 0f, e.z));
            var ext = new Vector3(Mathf.Abs(ax.x) + Mathf.Abs(ay.x) + Mathf.Abs(az.x),
                                  Mathf.Abs(ax.y) + Mathf.Abs(ay.y) + Mathf.Abs(az.y),
                                  Mathf.Abs(ax.z) + Mathf.Abs(ay.z) + Mathf.Abs(az.z));
            return new Bounds(m.MultiplyPoint3x4(b.center), ext * 2f);
        }

        // ---------------------------------------------------------------- Kowal at the forge

        private static void PlaceKowal(Transform root, StringBuilder log)
        {
            var prefab = AssetDatabase.LoadAssetAtPath<GameObject>(PrefabDir + "/NPC_Butcher.prefab");
            var forge = GameObject.Find("BlacksmithForge");
            if (prefab == null || forge == null) { log.AppendLine("    Kowal: NPC_Butcher prefab or BlacksmithForge not found, skipped"); return; }
            Physics.SyncTransforms();

            var anvil = forge.GetComponentsInChildren<Transform>().FirstOrDefault(t => t.name.ToLowerInvariant().Contains("anvil"));
            Vector3 work = anvil != null ? anvil.position : forge.transform.position;
            var stand = FreeStandSpot(work, 0.9f, 1.8f, forge.transform);

            var kowal = (GameObject)PrefabUtility.InstantiatePrefab(prefab, root.gameObject.scene);
            Undo.RegisterCreatedObjectUndo(kowal, "Kowal");
            kowal.name = "NPC_Kowal";
            kowal.transform.SetParent(root, true);
            kowal.transform.SetPositionAndRotation(stand, Quaternion.LookRotation(Flat(work - stand).normalized));
            SetStoryNpc(kowal, "Kowal", "Village blacksmith at the forge in the hills. Gives forge quests; crafts tools from scrap at his forge.", StoryNpcPose.Workbench);

            var station = new GameObject("Forge Crafting Station");
            Undo.RegisterCreatedObjectUndo(station, "forge station");
            station.transform.SetParent(root, false);
            station.transform.position = work;
            var cs = station.AddComponent<CraftingStation>();
            cs.stationId = "forge";
            cs.displayName = "Forge";
            cs.radius = 6f;
            log.AppendLine($"    Kowal at the {(anvil != null ? anvil.name : "forge")} ({stand.x:0.0}, {stand.y:0.00}, {stand.z:0.0}), forge crafting station r=6 m");
        }

        // ---------------------------------------------------------------- Doc Seb

        private static void DocSeb(Transform root, StringBuilder log)
        {
            var scene = root.gameObject.scene;
            var seb = FindInScene(scene, "NPC_Seb");
            if (seb == null) { log.AppendLine("    NPC_Seb not found, no Doc Seb"); return; }

            var marker = new GameObject(RestoreSeb);
            Undo.RegisterCreatedObjectUndo(marker, "restore marker");
            marker.transform.SetParent(root, false);
            marker.SetActive(false);

            SetStoryNpc(seb, "Doc Seb", "The town's mad scientist and Winston's old lab partner (and rival). Wants to wake Adam, mostly to prove he could.", null);
            var baseCtrl = AssetDatabase.LoadAssetAtPath<AnimatorController>(ControllerPath);
            var tmp = new StringBuilder();
            var idle = LoopingClip("MCU_am_Stand_React_Excited_01_Loop", tmp) ?? LoopingClip("MCU_am_SpellBook_02_Read_Loop_02", tmp);
            var anim = seb.GetComponentInChildren<Animator>();
            if (anim != null && baseCtrl != null && idle != null)
            {
                Undo.RecordObject(anim, "Doc Seb idle");
                anim.runtimeAnimatorController = OverrideIdle("DocSeb", baseCtrl, idle);
                PrefabUtility.RecordPrefabInstancePropertyModifications(anim);
            }

            // a little street lab behind him
            Physics.SyncTransforms();
            var lab = new GameObject("Doc Seb's Street Lab");
            Undo.RegisterCreatedObjectUndo(lab, "street lab");
            lab.transform.SetParent(root, false);
            Vector3 back = -Flat(seb.transform.forward).normalized;
            Vector3 anchor = FreeArea(seb.transform.position, back, 2.5f, 6f, new Vector3(2.2f, 1f, 2.2f), seb.transform);
            lab.transform.SetPositionAndRotation(anchor, Quaternion.LookRotation(Flat(seb.transform.position - anchor).normalized));

            int placed = 0;
            var desk = Prop(lab.transform, "Cyber_Box", Vector3.zero, 0f);
            if (desk != null)
            {
                placed++;
                float top = RendererBounds(desk).max.y;
                var pc = Prop(lab.transform, "Soviet_Computer Variant", new Vector3(-0.15f, 0f, 0f), 180f, top);
                var lamp = Prop(lab.transform, "Old_USSR_Lamp_01", new Vector3(0.45f, 0f, 0.1f), 150f, top);
                if (pc != null) placed++;
                if (lamp != null) placed++;
            }
            foreach (var (name, offset, yaw) in new[]
            {
                ("CRM_Reactor_Canister_01", new Vector3(-1.6f, 0f, 0.6f), 20f),
                ("CRM_Reactor_PowerModule", new Vector3(1.5f, 0f, 0.4f), -30f),
                ("CRM_Reactor_HoseReel", new Vector3(-1.1f, 0f, -0.9f), 60f),
                ("CRM_Reactor_FilterUnit", new Vector3(1.9f, 0f, -0.7f), 10f),
                ("CRM_Reactor_Light_03", new Vector3(-0.6f, 0f, 1.3f), 0f),
            })
                if (Prop(lab.transform, name, offset, yaw) != null) placed++;

            var glow = new GameObject("Experiment Glow");
            Undo.RegisterCreatedObjectUndo(glow, "glow");
            glow.transform.SetParent(lab.transform, false);
            glow.transform.localPosition = new Vector3(-1.6f, 1.4f, 0.6f);
            var l = glow.AddComponent<Light>();
            glow.AddComponent<HDAdditionalLightData>();
            l.type = LightType.Point; l.color = new Color(0.4f, 1f, 0.55f); l.range = 6f; l.intensity = 400f; l.shadows = LightShadows.None;

            log.AppendLine($"    Seb is now Doc Seb ({(idle != null ? idle.name : "old idle")}); street lab with {placed} props at ({anchor.x:0.0}, {anchor.z:0.0})");
        }

        // ---------------------------------------------------------------- bandit camp

        private static void BanditCamp(Transform root, StringBuilder log)
        {
            var tank = GameObject.Find("Large Tank");
            var factory = GameObject.Find("AbandonedFactory");
            var prefab = AssetDatabase.LoadAssetAtPath<GameObject>(PrefabDir + "/NPC_Bandit.prefab");
            if (tank == null || prefab == null) { log.AppendLine("    bandit camp: Large Tank or NPC_Bandit prefab not found, skipped"); return; }
            Physics.SyncTransforms();
            Vector3 away = factory != null ? Flat(tank.transform.position - factory.transform.position).normalized : Vector3.left;
            Vector3 center = FreeArea(tank.transform.position, away, 14f, 26f, new Vector3(3.5f, 1f, 3.5f), tank.transform);

            var camp = new GameObject("Bandit Camp");
            Undo.RegisterCreatedObjectUndo(camp, "bandit camp");
            camp.transform.SetParent(root, false);
            camp.transform.SetPositionAndRotation(center, Quaternion.LookRotation(away));

            bool fire = CopyCampfire(camp.transform, center, log);

            var bandit = (GameObject)PrefabUtility.InstantiatePrefab(prefab, root.gameObject.scene);
            Undo.RegisterCreatedObjectUndo(bandit, "bandit");
            bandit.transform.SetParent(camp.transform, true);
            Vector3 seat = Ground(center + camp.transform.right * 1.7f, camp.transform);
            bandit.transform.SetPositionAndRotation(seat, Quaternion.LookRotation(Flat(center - seat).normalized));
            SetStoryNpc(bandit, "Jackal", "Masked bandit at the camp by the industrial tanks. Strips dead robots for parts and sells robot heads to 'the Collector'.", StoryNpcPose.WarmHands);

            int props = 0;
            if (Prop(camp.transform, "CrateLarge", new Vector3(-2.4f, 0f, 1.6f), 25f) != null) props++;
            if (Prop(camp.transform, "CrateLarge", new Vector3(-2.9f, 0f, -0.4f), -10f) != null) props++;
            if (Prop(camp.transform, "crowbar", new Vector3(1.2f, 0.05f, -1.6f), 75f, float.NaN, new Vector3(0f, 0f, 90f)) != null) props++;
            log.AppendLine($"    bandit camp at ({center.x:0.0}, {center.z:0.0}), {(fire ? "campfire copied from the lake camp" : "no campfire")}, Jackal + {props} props");
        }

        /// <summary>Copies the LakeCampfire (stone ring, fire, light, logs) from the Terrain Sample scene, snapped to the ground here.</summary>
        private static bool CopyCampfire(Transform parent, Vector3 at, StringBuilder log)
        {
            var src = GameObject.Find("LakeCampfire");
            if (src == null) { log.AppendLine("      LakeCampfire not found (Terrain Sample scene closed?)"); return false; }
            var offsets = new Dictionary<string, float>();
            foreach (Transform ch in src.transform)
            {
                float g = GroundUnder(ch.position, src.transform);
                offsets[ch.name] = float.IsNaN(g) ? 0f : ch.position.y - g;
            }
            var copy = Object.Instantiate(src);
            Undo.RegisterCreatedObjectUndo(copy, "campfire");
            copy.name = "Bandit Campfire";
            copy.transform.SetParent(parent, true);
            copy.transform.position = at;
            Physics.SyncTransforms();
            foreach (Transform ch in copy.transform)
            {
                float g = GroundUnder(ch.position, copy.transform);
                if (float.IsNaN(g)) continue;
                var p = ch.position;
                p.y = g + (offsets.TryGetValue(ch.name, out float o) ? o : 0f);
                ch.position = p;
            }
            return true;
        }

        // ---------------------------------------------------------------- traders and starting kit

        private static void StockTraders(StringBuilder log)
        {
            var add = new (string id, int stock, float mult)[]
            {
                ("duct_tape", 4, 1f), ("copper_wire", 8, 1f), ("crowbar", 1, 1.2f), ("wrench", 1, 1f), ("flashlight", 1, 1.1f), ("needle_thread", 2, 1f),
            };
            int n = 0;
            foreach (var tr in Object.FindObjectsByType<Trader>(FindObjectsInactive.Include))
            {
                if (!tr.gameObject.scene.IsValid()) continue;
                Undo.RecordObject(tr, "trader stock");
                foreach (var (id, stock, mult) in add)
                    if (!tr.offers.Any(o => o.id == id)) { tr.offers.Add(new Trader.Offer { id = id, stock = stock, priceMult = mult, baseStock = stock }); n++; }
                if (PrefabUtility.IsPartOfPrefabInstance(tr)) PrefabUtility.RecordPrefabInstancePropertyModifications(tr);
                EditorUtility.SetDirty(tr);
            }
            log.AppendLine($"    traders: {n} new offers (tape, wire, crowbar, wrench, flashlight, needle)");
        }

        private static void StartingKit(StringBuilder log)
        {
            var inv = Object.FindAnyObjectByType<PlayerInventory>(FindObjectsInactive.Include);
            if (inv == null) { log.AppendLine("    no PlayerInventory in the scene, starting kit unchanged"); return; }
            Undo.RecordObject(inv, "starting kit");
            var added = new List<string>();
            foreach (var id in new[] { "knife", "hatchet", "fishing_rod", "flashlight" })
                if (!inv.startingItems.Any(a => a.id == id)) { inv.startingItems.Add(new ItemAmount(id, 1)); added.Add(id); }
            if (PrefabUtility.IsPartOfPrefabInstance(inv)) PrefabUtility.RecordPrefabInstancePropertyModifications(inv);
            EditorUtility.SetDirty(inv);
            log.AppendLine($"    Alex's starting backpack: {(added.Count > 0 ? "+ " + string.Join(", ", added) : "already had the tools")}");
        }

        // ================================================================ helpers

        private static void SetStoryNpc(GameObject go, string displayName, string role, StoryNpcPose? pose)
        {
            var npc = go.GetComponent<StoryNpc>();
            if (npc == null) return;
            var so = new SerializedObject(npc);
            so.FindProperty("_displayName").stringValue = displayName;
            so.FindProperty("_storyRole").stringValue = role;
            if (pose.HasValue) so.FindProperty("_pose").enumValueIndex = (int)pose.Value;
            so.ApplyModifiedProperties();   // with Undo
        }

        /// <summary>Instantiates the first prefab with this name, placed at a local offset in 'parent' and dropped onto the ground (or onto 'onTop').</summary>
        private static GameObject Prop(Transform parent, string prefabName, Vector3 local, float yaw, float onTop = float.NaN, Vector3? tilt = null)
        {
            string path = AssetDatabase.FindAssets(prefabName + " t:Prefab").Select(g => AssetDatabase.GUIDToAssetPath(g))
                .FirstOrDefault(p => Path.GetFileNameWithoutExtension(p) == prefabName);
            var prefab = path != null ? AssetDatabase.LoadAssetAtPath<GameObject>(path) : null;
            if (prefab == null) return null;
            var go = (GameObject)PrefabUtility.InstantiatePrefab(prefab, parent.gameObject.scene);
            Undo.RegisterCreatedObjectUndo(go, prefabName);
            go.transform.SetParent(parent, false);
            go.transform.localRotation = Quaternion.Euler(0f, yaw, 0f) * Quaternion.Euler(tilt ?? Vector3.zero);
            Vector3 world = parent.TransformPoint(new Vector3(local.x, 0f, local.z));
            float y = float.IsNaN(onTop) ? Ground(world, parent).y : onTop;
            go.transform.position = new Vector3(world.x, y, world.z);
            // pivots are not always at the bottom: lift so the lowest point sits on the ground
            var b = RendererBounds(go);
            if (b.size != Vector3.zero) go.transform.position += Vector3.up * (y - b.min.y + local.y);
            Physics.SyncTransforms();
            return go;
        }

        /// <summary>Ground point under p (highest surface hit), ignoring anything under 'ignore'.</summary>
        private static Vector3 Ground(Vector3 p, Transform ignore, float up = 4f)
        {
            float g = GroundUnder(p, ignore, up);
            if (float.IsNaN(g)) g = TerrainHeight(p);
            if (float.IsNaN(g)) g = p.y;
            return new Vector3(p.x, g, p.z);
        }

        private static float GroundUnder(Vector3 p, Transform ignore, float up = 4f)
        {
            foreach (var h in Physics.RaycastAll(new Vector3(p.x, p.y + up, p.z), Vector3.down, up + 30f, ~0, QueryTriggerInteraction.Ignore).OrderBy(x => x.distance))
            {
                if (ignore != null && h.collider.transform.IsChildOf(ignore)) continue;
                if (h.normal.y < 0.6f) continue;
                return h.point.y;
            }
            return float.NaN;
        }

        /// <summary>A spot 'r' metres from 'center' with room for a person (no colliders in a capsule), searched around the anvil.</summary>
        private static Vector3 FreeStandSpot(Vector3 center, float rMin, float rMax, Transform near)
        {
            Vector3 fallback = Ground(center + Vector3.forward * rMin, null, 1.2f);
            for (float r = rMin; r <= rMax + 0.01f; r += 0.3f)
                for (int i = 0; i < 16; i++)
                {
                    float a = i * Mathf.PI * 2f / 16f;
                    var p = Ground(center + new Vector3(Mathf.Sin(a), 0f, Mathf.Cos(a)) * r, null, 1.2f);
                    if (Mathf.Abs(p.y - center.y) > 1.6f) continue;
                    if (!Physics.CheckCapsule(p + Vector3.up * 0.45f, p + Vector3.up * 1.6f, 0.3f, ~0, QueryTriggerInteraction.Ignore)) return p;
                }
            return fallback;
        }

        /// <summary>
        /// Finds open ground for a group of props: starts in direction 'pref' from 'from' and swings left/right and further
        /// out until a box of 'half' size touches nothing but the ground.
        /// </summary>
        private static Vector3 FreeArea(Vector3 from, Vector3 pref, float rMin, float rMax, Vector3 half, Transform ignore)
        {
            Vector3 best = Ground(from + pref * rMin, ignore);
            float baseAngle = Mathf.Atan2(pref.x, pref.z);
            for (float r = rMin; r <= rMax; r += 1.5f)
                for (int k = 0; k < 13; k++)
                {
                    float a = baseAngle + (k % 2 == 0 ? 1 : -1) * ((k + 1) / 2) * 0.35f;
                    var p = Ground(from + new Vector3(Mathf.Sin(a), 0f, Mathf.Cos(a)) * r, ignore);
                    var hits = Physics.OverlapBox(p + Vector3.up * (half.y + 0.25f), half, Quaternion.identity, ~0, QueryTriggerInteraction.Ignore);
                    if (hits.All(h => h is TerrainCollider)) return p;
                }
            return best;
        }

        private static float TerrainHeight(Vector3 p)
        {
            foreach (var t in Terrain.activeTerrains)
            {
                if (t == null || t.terrainData == null) continue;
                Vector3 o = t.transform.position, s = t.terrainData.size;
                if (p.x >= o.x && p.x <= o.x + s.x && p.z >= o.z && p.z <= o.z + s.z) return t.SampleHeight(p) + o.y;
            }
            return float.NaN;
        }

        private static Bounds RendererBounds(GameObject go)
        {
            var rs = go.GetComponentsInChildren<Renderer>();
            if (rs.Length == 0) return new Bounds(go.transform.position, Vector3.zero);
            var b = rs[0].bounds;
            foreach (var r in rs) b.Encapsulate(r.bounds);
            return b;
        }

        private static Vector3 Flat(Vector3 v) { v.y = 0f; return v; }

        private static GameObject FindInScene(Scene scene, string name)
        {
            foreach (var root in scene.GetRootGameObjects())
            {
                if (root.name == name) return root;
                foreach (var t in root.GetComponentsInChildren<Transform>(true))
                    if (t.name == name) return t.gameObject;
            }
            return null;
        }

        private static void EnsureFolder(string path)
        {
            if (AssetDatabase.IsValidFolder(path)) return;
            var parent = Path.GetDirectoryName(path).Replace('\\', '/');
            EnsureFolder(parent);
            AssetDatabase.CreateFolder(parent, Path.GetFileName(path));
        }
    }
}
#endif
