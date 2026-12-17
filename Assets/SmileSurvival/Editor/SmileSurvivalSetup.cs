// Tools > Smile Survival > Setup  (re-run any time: rebuilds the item database + UI skin and (re)wires the scene)
using System.Collections.Generic;
using System.IO;
using System.Linq;
using SmileSurvival.UI;
using TMPro;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;

namespace SmileSurvival.EditorTools
{
    public static class SmileSurvivalSetup
    {
        const string Res = "Assets/SmileSurvival/Resources/SmileSurvival";
        const string SP = "Assets/Gentleland/SteampunkUI/Art/Steampunk_UI_";
        const string DV = "Assets/SmileSurvival/Art/Devion/Inventory System/Examples/UI/";
        const string FG = "Assets/SmileSurvival/Art/Devion/Flat GUI/Icons/";
        const string IK = "Assets/InterfaceKit/Sprites/";

        [MenuItem("Tools/Smile Survival/Setup (items, UI, scene)")]
        public static void Setup()
        {
            Directory.CreateDirectory(Res);
            AssetDatabase.Refresh();
            BuildSkin();
            BuildDatabase();
            WireScene();
            AssetDatabase.SaveAssets();
            Debug.Log("[Survival] Setup done. Play: Tab inventory, K character, V body, B crafting, Z rest, 1-9 hotbar.");
        }

        [MenuItem("Tools/Smile Survival/Rebuild item database only")]
        public static void DatabaseOnly() { Directory.CreateDirectory(Res); BuildDatabase(); AssetDatabase.SaveAssets(); }

        // ------------------------------------------------------------------ sprites
        static Sprite Steam(string sheet, int i) => AssetDatabase.LoadAllAssetsAtPath(SP + sheet + ".png").OfType<Sprite>().FirstOrDefault(s => s.name == $"Steampunk_UI_{sheet}_{i}");
        static Sprite File(string path) => AssetDatabase.LoadAllAssetsAtPath(path).OfType<Sprite>().FirstOrDefault() ?? MakeSprite(path);
        static Sprite Dev(string name) => File(DV + name + ".png");
        static Sprite Flat(string name) => File(FG + name + ".png");
        static Sprite Kit(string name) => File(IK + name + ".png");
        static Sprite NK(int i) => AssetDatabase.LoadAllAssetsAtPath("Assets/SmileSurvival/Art/NorthKit/Inventory/Art/Icons/Icons.png").OfType<Sprite>().FirstOrDefault(s => s.name == "Icons_" + i);

        /// <summary>Devion's PNGs were copied in as plain textures; switch them to sprites the first time.</summary>
        static Sprite MakeSprite(string path)
        {
            var ti = AssetImporter.GetAtPath(path) as TextureImporter;
            if (ti == null) return null;
            if (ti.textureType != TextureImporterType.Sprite) { ti.textureType = TextureImporterType.Sprite; ti.spriteImportMode = SpriteImportMode.Single; ti.alphaIsTransparency = true; ti.mipmapEnabled = false; ti.SaveAndReimport(); }
            return AssetDatabase.LoadAllAssetsAtPath(path).OfType<Sprite>().FirstOrDefault();
        }

        static T Load<T>(string path) where T : Object => AssetDatabase.LoadAssetAtPath<T>(path);

        // ------------------------------------------------------------------ skin
        static void BuildSkin()
        {
            var path = Res + "/UISkin.asset";
            var s = Load<UISkin>(path);
            if (s == null) { s = ScriptableObject.CreateInstance<UISkin>(); AssetDatabase.CreateAsset(s, path); }
            // panels, frames, slots, buttons and bars are generated in code (Neon.cs) - only icons, fonts and sounds live in the asset
            s.circle = Kit("Circle");
            s.close = Kit("close"); s.plus = Steam("gameplay_icons_1", 8);
            // the pack's SDF assets are pre-built for an older TMP and have no material here - make dynamic ones from its TTFs
            s.headerFont = MakeFont("Assets/Gentleland/SteampunkUI/Fonts/BebasNeue/BebasNeue.ttf", "Survival Header SDF");
            s.bodyFont = MakeFont("Assets/Gentleland/SteampunkUI/Fonts/RobotoSlab/RobotoSlab.ttf", "Survival Body SDF");
            s.silhouette = File("Assets/Gentleland/SteampunkUI/Art/Silhouette.png");
            s.slotHead = Dev("Equipment Slots/Head"); s.slotFace = Dev("Equipment Slots/Amulet"); s.slotTorso = Dev("Equipment Slots/Torso");
            s.slotJacket = Dev("Equipment Slots/Shoulders"); s.slotVest = Dev("Equipment Slots/Shield"); s.slotHands = Flat("Good");
            s.slotLegs = Dev("Equipment Slots/Legs"); s.slotFeet = Dev("Equipment Slots/Feet"); s.slotBack = Dev("Menu Icons/Bag");
            s.slotBelt = Flat("Link"); s.slotPrimary = Dev("Items/Bow"); s.slotSecondary = Dev("Equipment Slots/Sword"); s.slotMelee = Dev("Items/Axe");
            s.iconFood = Dev("Items/Bread"); s.iconWater = Steam("gameplay_icons_1", 37); s.iconCold = Flat("Earth"); s.iconHot = Flat("Star");
            s.iconWet = NK(2); s.iconBlood = Dev("Items/Health Potion"); s.iconSick = NK(3); s.iconSleep = Steam("gameplay_icons_1", 29);
            s.iconWeight = Dev("Menu Icons/Bag"); s.iconStamina = Steam("gameplay_icons_1", 41); s.iconFire = Dev("Items/Campfire");
            s.iconHealth = Dev("Items/Health Potion"); s.iconLevel = Steam("Lvl_Icon_Nmbrs_Ltrs", 4);
            s.tabInventory = Dev("Menu Icons/Bag"); s.tabCharacter = Steam("gameplay_icons_1", 33); s.tabBody = Dev("Menu Icons/Person"); s.tabCrafting = Dev("Menu Icons/Hammer"); s.tabGame = Dev("Menu Icons/Settings");
            s.click = Load<AudioClip>("Assets/SmileSurvival/Art/Devion/Inventory System/Examples/Sounds/Click.wav");
            s.equip = Load<AudioClip>("Assets/SmileSurvival/Art/Devion/Third Person Controller/Example/Sounds/Equip.wav");
            s.drop = Load<AudioClip>("Assets/SmileSurvival/Art/Devion/Inventory System/Examples/Sounds/Metal Drop.wav");
            s.open = Load<AudioClip>("Assets/SmileSurvival/Art/Devion/Inventory System/Examples/Sounds/Open Chest.wav");
            s.craft = Load<AudioClip>("Assets/SmileSurvival/Art/Devion/Third Person Controller/Example/Sounds/Swing.wav");
            s.levelUp = Load<AudioClip>("Assets/SmileSurvival/Art/Devion/Third Person Controller/Example/Sounds/Buff.wav");
            EditorUtility.SetDirty(s);
        }

        static TMP_FontAsset MakeFont(string ttf, string name)
        {
            var path = Res + "/" + name + ".asset";
            var existing = Load<TMP_FontAsset>(path);
            if (existing != null && existing.material != null) return existing;
            if (existing != null) AssetDatabase.DeleteAsset(path);
            var font = Load<Font>(ttf);
            if (font == null) return null;
            var fa = TMP_FontAsset.CreateFontAsset(font, 90, 9, UnityEngine.TextCore.LowLevel.GlyphRenderMode.SDFAA, 1024, 1024, AtlasPopulationMode.Dynamic, true);
            fa.name = name;
            AssetDatabase.CreateAsset(fa, path);
            fa.material.name = name + " Material";
            AssetDatabase.AddObjectToAsset(fa.material, fa);
            for (int i = 0; i < fa.atlasTextures.Length; i++) { fa.atlasTextures[i].name = name + " Atlas " + i; AssetDatabase.AddObjectToAsset(fa.atlasTextures[i], fa); }
            EditorUtility.SetDirty(fa);
            return fa;
        }

        // ------------------------------------------------------------------ items
        static ItemDef I(string id, string name, ItemCategory cat, Sprite icon, int w, int h, int stack, float kg, string desc, Color? tint = null)
            => new ItemDef { id = id, displayName = name, category = cat, icon = icon, width = w, height = h, maxStack = stack, weight = kg, description = desc, iconTint = tint ?? Color.white, maxCharges = 1, useSeconds = 2f, useAnimation = "Loot_Eat" };

        static ItemDef Food(this ItemDef d, float kcal, float water, float p, float c, float f, float vit, float vol, float spoil = 0, float poison = 0)
        { d.kcal = kcal; d.water = water; d.protein = p; d.carbs = c; d.fat = f; d.vitamins = vit; d.volume = vol; d.spoilHours = spoil; d.poisonChance = poison; return d; }
        static ItemDef Drink(this ItemDef d, float water, int charges = 1) { d.water = water; d.maxCharges = charges; d.useAnimation = "Loot_Drink"; d.useSeconds = 2.2f; d.volume = 0; return d; }
        static ItemDef Wear(this ItemDef d, EquipSlot slot, float ins, float wp = 0, float armor = 0, int pw = 0, int ph = 0, float carry = 0)
        { d.slot = slot; d.insulation = ins; d.waterproof = wp; d.armor = armor; d.pocketsW = pw; d.pocketsH = ph; d.carryBonus = carry; d.maxStack = 1; return d; }
        static ItemDef Tool(this ItemDef d, string tags, float dur = 0, float dmg = 0, EquipSlot slot = EquipSlot.None) { d.toolTags = tags; d.maxDurability = dur; d.damage = dmg; d.slot = slot; return d; }
        static ItemDef Med(this ItemDef d, float hp, bool bleed, bool cure = false) { d.health = hp; d.stopsBleeding = bleed; d.curesPoisoning = cure; d.useAnimation = "Loot_Gather"; d.useSeconds = 3f; return d; }

        static void BuildDatabase()
        {
            var path = Res + "/ItemDatabase.asset";
            var db = Load<ItemDatabase>(path);
            if (db == null) { db = ScriptableObject.CreateInstance<ItemDatabase>(); AssetDatabase.CreateAsset(db, path); }
            var C = ItemCategory.Clothing;
            Color Rgb(float r, float g, float b) => new Color(r, g, b);

            var items = new List<ItemDef>
            {
                // ---------------- food
                I("berries", "Wild Berries", ItemCategory.Food, NK(0), 1, 1, 10, 0.05f, "Sweet forest berries. A little energy and vitamins.").Food(35, 20, 0, 8, 0, 6, 40, 48),
                I("raspberries", "Raspberries", ItemCategory.Food, NK(1), 1, 1, 10, 0.05f, "Juicy and full of vitamins.").Food(30, 25, 0, 7, 0, 9, 40, 36),
                I("brown_mushroom", "Bolete Mushroom", ItemCategory.Food, NK(7), 1, 1, 8, 0.1f, "An edible bolete. Better cooked.").Food(25, 15, 3, 3, 0, 3, 50, 30, 0.08f),
                I("red_mushroom", "Fly Agaric", ItemCategory.Food, NK(3), 1, 1, 8, 0.1f, "Red with white dots - poisonous! Don't eat it.").Food(15, 10, 1, 1, 0, 0, 50, 30, 0.85f),
                I("cooked_mushroom", "Roasted Mushrooms", ItemCategory.Food, NK(7), 1, 1, 5, 0.12f, "Mushrooms roasted over a fire. Safe and filling.", Rgb(0.75f, 0.6f, 0.45f)).Food(70, 5, 6, 6, 2, 3, 70, 24),
                I("carrot", "Wild Carrot", ItemCategory.Food, NK(6), 1, 1, 8, 0.1f, "Crunchy root, rich in vitamins.").Food(40, 40, 1, 9, 0, 12, 80, 120),
                I("onion", "Onion", ItemCategory.Food, NK(8), 1, 1, 8, 0.15f, "Keeps for a long time. Great in soup.").Food(45, 35, 1, 10, 0, 8, 90, 200),
                I("bread", "Bread Loaf", ItemCategory.Food, Dev("Items/Bread"), 2, 1, 2, 0.4f, "Dense bread. Two big portions.").Food(520, 0, 18, 100, 6, 2, 300, 72),
                I("canned_food", "Canned Beans", ItemCategory.Food, Dev("Items/Bowl"), 1, 1, 4, 0.45f, "Beans in tomato sauce. Lasts forever, lots of protein.", Rgb(0.9f, 0.55f, 0.4f)).Food(380, 120, 22, 50, 8, 6, 300),
                I("energy_bar", "Energy Bar", ItemCategory.Food, Dev("Items/Copper"), 1, 1, 6, 0.06f, "Oats, nuts and honey. Quick energy for the trail.", Rgb(0.7f, 0.5f, 0.3f)).Food(240, 0, 6, 32, 10, 4, 50),
                I("raw_fish", "Raw Fish", ItemCategory.Food, Dev("Items/Raw Fish"), 2, 1, 3, 0.6f, "Fresh from the lake. Cook it first or risk food poisoning.").Food(150, 40, 30, 0, 5, 2, 200, 18, 0.35f),
                I("cooked_fish", "Grilled Fish", ItemCategory.Food, Dev("Items/Cooked Fish"), 2, 1, 3, 0.5f, "Fish grilled over the fire. Excellent protein.").Food(240, 20, 34, 0, 7, 3, 200, 36),
                I("vegetable_soup", "Vegetable Soup", ItemCategory.Food, Dev("Items/Bowl"), 1, 1, 2, 0.6f, "Hot soup - fills you up, hydrates and warms you.", Rgb(1f, 0.75f, 0.45f)).Food(260, 350, 6, 30, 4, 30, 450, 30),
                // ---------------- drinks
                I("water_bottle", "Water Bottle", ItemCategory.Drink, Dev("Items/Health Potion"), 1, 2, 1, 0.25f, "1 litre bottle. Drink at the lake [H] to refill it, boil lake water at a fire.", Rgb(0.55f, 0.8f, 1f)).Drink(1000, 4),
                I("fresh_water", "Cup of Water", ItemCategory.Drink, Steam("gameplay_icons_1", 37), 1, 1, 3, 0.3f, "A cup of clean water.").Drink(300),
                I("herbal_tea", "Herbal Tea", ItemCategory.Drink, Steam("gameplay_icons_1", 37), 1, 1, 3, 0.35f, "Hot fireweed tea. Warms you up and settles the stomach.", Rgb(0.7f, 1f, 0.6f)).Drink(300),
                // ---------------- medical
                I("bandage", "Bandage", ItemCategory.Medical, Flat("Plus"), 1, 1, 5, 0.05f, "Sterile bandage. Stops bleeding and heals a little.", Rgb(1f, 0.35f, 0.3f)).Med(8, true),
                I("rag", "Cloth Rag", ItemCategory.Medical, Flat("File"), 1, 1, 10, 0.05f, "Torn fabric. Improvised bandage and crafting material.", Rgb(0.9f, 0.85f, 0.7f)).Med(2, true),
                I("herbal_poultice", "Herbal Poultice", ItemCategory.Medical, Dev("Items/Scoparius"), 1, 1, 5, 0.08f, "Crushed healing herbs wrapped in cloth.").Med(18, true),
                I("medicine", "Antibiotics", ItemCategory.Medical, Dev("Items/Health Potion"), 1, 1, 3, 0.05f, "Cures food poisoning and infections.", Rgb(1f, 0.5f, 0.5f)).Med(15, false, true),
                // ---------------- resources
                I("stone", "Stone", ItemCategory.Resource, NK(11), 1, 1, 10, 0.6f, "A fist-sized stone. Tools, fire rings, throwing."),
                I("flint", "Flint", ItemCategory.Resource, NK(12), 1, 1, 10, 0.3f, "Hard, sharp-edged stone. Arrowheads and sparks."),
                I("stick", "Stick", ItemCategory.Resource, NK(14), 1, 2, 10, 0.3f, "A straight branch."),
                I("firewood", "Firewood", ItemCategory.Resource, Dev("Items/Wood"), 2, 1, 5, 1.2f, "Split logs. Fuel and building material."),
                I("dry_grass", "Dry Grass", ItemCategory.Resource, NK(4), 1, 1, 20, 0.02f, "Tinder for fires, fibre for rope."),
                I("herbs", "Fireweed", ItemCategory.Resource, NK(5), 1, 1, 10, 0.02f, "Medicinal herb for tea and poultices."),
                I("tree_resin", "Tree Resin", ItemCategory.Resource, NK(2), 1, 1, 10, 0.05f, "Sticky pine resin. Glue and fire starter."),
                I("rope", "Rope", ItemCategory.Resource, Flat("Link"), 1, 1, 5, 0.2f, "Twisted fibre rope.", Rgb(0.85f, 0.7f, 0.45f)),
                I("scrap_metal", "Scrap Metal", ItemCategory.Resource, Dev("Items/Iron"), 1, 1, 10, 0.5f, "Bits of old metal."),
                I("nails", "Nails", ItemCategory.Resource, Dev("Items/Nail"), 1, 1, 50, 0.01f, "A handful of nails."),
                I("planks", "Wooden Planks", ItemCategory.Resource, Dev("Items/Fence"), 2, 1, 5, 1f, "Rough planks for building."),
                // ---------------- tools & weapons
                I("knife", "Hunting Knife", ItemCategory.Tool, NK(18), 1, 2, 1, 0.25f, "A sturdy knife. Needed for most crafting.").Tool("knife", 150, 15, EquipSlot.Melee),
                I("stone_knife", "Stone Knife", ItemCategory.Tool, NK(18), 1, 2, 1, 0.3f, "Sharpened flint on a stick. Wears out fast.", Rgb(0.65f, 0.65f, 0.6f)).Tool("knife", 30, 8, EquipSlot.Melee),
                I("matches", "Matches", ItemCategory.Tool, Flat("Star"), 1, 1, 1, 0.02f, "A box of matches. Each fire uses one.", Rgb(1f, 0.6f, 0.25f)).Tool("fire", 20),
                I("lighter", "Lighter", ItemCategory.Tool, Dev("Items/Silver"), 1, 1, 1, 0.03f, "Refillable lighter. Lights fires.", Rgb(1f, 0.4f, 0.3f)).Tool("fire", 100),
                I("hatchet", "Hatchet", ItemCategory.Tool, Dev("Items/Axe"), 2, 2, 1, 0.9f, "Chops wood. Decent melee weapon.").Tool("axe,knife", 200, 25, EquipSlot.Melee),
                I("pickaxe", "Pickaxe", ItemCategory.Tool, Dev("Items/Pickaxe"), 2, 3, 1, 2.2f, "Breaks rock.").Tool("pickaxe", 250, 22, EquipSlot.Primary),
                I("shovel", "Shovel", ItemCategory.Tool, Dev("Items/Spade"), 1, 3, 1, 1.6f, "Digs.").Tool("shovel", 250, 18, EquipSlot.Primary),
                I("hammer", "Hammer", ItemCategory.Tool, Dev("Items/Hammer"), 1, 2, 1, 0.7f, "For building with nails.").Tool("hammer", 300, 14, EquipSlot.Melee),
                I("cooking_pot", "Cooking Pot", ItemCategory.Tool, NK(9), 2, 2, 1, 1.2f, "Hang it over a fire to cook soup, tea and boil water.").Tool("cooking"),
                I("fishing_rod", "Fishing Rod", ItemCategory.Tool, Dev("Items/Fishing Rod"), 1, 4, 1, 0.8f, "For catching fish in the lake.").Tool("fishing", 120),
                I("wooden_spear", "Wooden Spear", ItemCategory.Weapon, Dev("Items/Arrow"), 1, 4, 1, 1.1f, "Fire-hardened spear. Hunting and defence.", Rgb(0.8f, 0.65f, 0.45f)).Tool("spear", 80, 20, EquipSlot.Primary),
                I("bow", "Improvised Bow", ItemCategory.Weapon, Dev("Items/Bow"), 2, 4, 1, 0.9f, "Bent branch and rope. Needs arrows.").Tool("bow", 100, 30, EquipSlot.Primary),
                I("arrows", "Arrows", ItemCategory.Weapon, Dev("Items/Arrow"), 1, 2, 20, 0.04f, "Flint-tipped arrows."),
                I("machete", "Rusty Machete", ItemCategory.Weapon, Dev("Items/Rusty Sword"), 1, 3, 1, 0.8f, "Old, but still cuts through brush.").Tool("knife,axe", 160, 24, EquipSlot.Melee),
                // ---------------- clothing (each with its own pockets)
                I("tshirt_red", "Red T-Shirt", C, Dev("Equipment Slots/Torso"), 2, 2, 1, 0.2f, "Alex's red t-shirt. Breathable, not warm.", Rgb(0.95f, 0.3f, 0.25f)).Wear(EquipSlot.Torso, 1.5f, 0, 0, 2, 1),
                I("hoodie", "Grey Hoodie", C, Dev("Equipment Slots/Torso"), 2, 2, 1, 0.6f, "Warm cotton hoodie with a kangaroo pocket.", Rgb(0.6f, 0.6f, 0.62f)).Wear(EquipSlot.Torso, 4.5f, 0.05f, 0, 4, 2),
                I("jeans", "Blue Jeans", C, Dev("Equipment Slots/Legs"), 2, 2, 1, 0.7f, "Tough denim, four pockets.", Rgb(0.4f, 0.55f, 0.9f)).Wear(EquipSlot.Legs, 2.5f, 0.1f, 1, 4, 2),
                I("cargo_pants", "Cargo Pants", C, Dev("Equipment Slots/Legs"), 2, 2, 1, 0.8f, "Lots of pockets.", Rgb(0.55f, 0.6f, 0.4f)).Wear(EquipSlot.Legs, 3f, 0.15f, 1, 6, 3),
                I("sneakers", "Sneakers", C, Dev("Equipment Slots/Feet"), 2, 2, 1, 0.6f, "Light running shoes.", Rgb(0.95f, 0.95f, 0.95f)).Wear(EquipSlot.Feet, 1f),
                I("hiking_boots", "Hiking Boots", C, Dev("Equipment Slots/Feet"), 2, 2, 1, 1.2f, "Waterproof leather boots.", Rgb(0.65f, 0.45f, 0.3f)).Wear(EquipSlot.Feet, 2.5f, 0.6f, 2),
                I("winter_jacket", "Winter Jacket", C, Dev("Equipment Slots/Shoulders"), 3, 3, 1, 1.6f, "Down-filled jacket. Very warm, deep pockets.", Rgb(0.35f, 0.45f, 0.4f)).Wear(EquipSlot.Jacket, 9f, 0.5f, 2, 4, 3),
                I("rain_poncho", "Rain Poncho", C, Dev("Equipment Slots/Shoulders"), 2, 2, 1, 0.4f, "Keeps the rain and lake splash off.", Rgb(1f, 0.85f, 0.25f)).Wear(EquipSlot.Jacket, 1f, 0.95f),
                I("tactical_vest", "Tactical Vest", C, Dev("Equipment Slots/Shield"), 3, 3, 1, 1.8f, "Padded vest with pouches.", Rgb(0.45f, 0.5f, 0.35f)).Wear(EquipSlot.Vest, 2f, 0.2f, 10, 4, 2, 2),
                I("beanie", "Wool Beanie", C, Dev("Equipment Slots/Head"), 1, 1, 1, 0.1f, "Keeps your head warm.", Rgb(0.7f, 0.2f, 0.2f)).Wear(EquipSlot.Head, 2f),
                I("cap", "Baseball Cap", C, Dev("Equipment Slots/Head"), 1, 1, 1, 0.1f, "Shade for your eyes.", Rgb(0.3f, 0.4f, 0.8f)).Wear(EquipSlot.Head, 0.5f),
                I("gloves", "Wool Gloves", C, Flat("Good"), 1, 1, 1, 0.1f, "Warm hands work better.", Rgb(0.6f, 0.5f, 0.4f)).Wear(EquipSlot.Hands, 1.5f),
                I("scarf", "Scarf", C, Dev("Equipment Slots/Amulet"), 1, 1, 1, 0.15f, "Wrap it around your face against the wind.", Rgb(0.9f, 0.3f, 0.3f)).Wear(EquipSlot.Face, 1.5f),
                I("utility_belt", "Utility Belt", C, Flat("Link"), 2, 1, 1, 0.4f, "Leather belt with pouches.", Rgb(0.6f, 0.4f, 0.25f)).Wear(EquipSlot.Belt, 0, 0, 0, 4, 1, 1),
                I("hiking_backpack", "Hiking Backpack", ItemCategory.Backpack, Dev("Menu Icons/Bag"), 3, 4, 1, 1.5f, "Alex's big trekking backpack. Huge storage and a hip belt that helps carry weight.", Rgb(1f, 0.6f, 0.3f)).Wear(EquipSlot.Back, 1f, 0.3f, 0, 8, 8, 10),
                I("improvised_backpack", "Improvised Backpack", ItemCategory.Backpack, Dev("Menu Icons/Bag"), 3, 3, 1, 1f, "Sticks, rope and rags. Better than nothing.", Rgb(0.7f, 0.6f, 0.45f)).Wear(EquipSlot.Back, 0.5f, 0, 0, 5, 5, 3),
                // ---------------- books (read for skill XP)
                Book("survival_guide", "Survival Guide", "Survival", Rgb(0.6f, 0.9f, 0.5f)),
                Book("medical_handbook", "Field Medicine Handbook", "Medical", Rgb(1f, 0.5f, 0.5f)),
                Book("cookbook", "Campfire Cookbook", "Cooking", Rgb(1f, 0.75f, 0.4f)),
                Book("craft_manual", "Bushcraft Manual", "Crafting", Rgb(0.6f, 0.75f, 1f)),
                Book("running_magazine", "Trail Running Magazine", "Running", Rgb(0.95f, 0.95f, 0.6f)),
                // ---------------- placeables & misc
                Place(I("campfire_kit", "Campfire Kit", ItemCategory.Placeable, NK(17), 2, 2, 1, 2.5f, "Wood, stones and tinder. Use it to build a campfire (warmth, cooking, drying)."), "campfire"),
                Place(I("wooden_crate", "Wooden Crate", ItemCategory.Placeable, NK(15), 3, 3, 1, 6f, "Place it to get a 8x8 storage box."), "crate"),
                I("gold_coin", "Old Coin", ItemCategory.Misc, Dev("Items/Gold"), 1, 1, 50, 0.01f, "Worthless out here... or is it?"),
                I("map", "Area Map", ItemCategory.Misc, Dev("Menu Icons/Map"), 1, 1, 1, 0.05f, "A hand-drawn map of the valley."),
                // ---------------- foundation: workbench, locks, blueprints, stims
                Place(I("workbench_kit", "Workbench Kit", ItemCategory.Placeable, Dev("Menu Icons/Hammer"), 3, 2, 1, 9f, "Flat-packed workbench. Place it to unlock workbench recipes nearby."), "workbench"),
                I("lockpick", "Lockpick", ItemCategory.Tool, Dev("Items/Nail"), 1, 1, 5, 0.02f, "Bent wire. Opens locked crates if your hands are steady. Can snap.", Rgb(0.4f, 0.95f, 1f)),
                I("farm_key", "Rusty Farm Key", ItemCategory.Misc, Dev("Items/Silver"), 1, 1, 1, 0.03f, "Stamped with a cog. Something on the old farm takes it.", Rgb(1f, 0.75f, 0.3f)),
                I("stim_pack", "Stim Pack", ItemCategory.Medical, Dev("Items/Health Potion"), 1, 1, 3, 0.1f, "Scientist-grade stim: big heal and stamina rush. Your heart needs a minute between doses.", Rgb(0.2f, 1f, 0.9f)).Med(35, false),
                Blueprint("bp_workshop", "Blueprint: Workshop Basics", "reinforced_spear,stim_pack,lockpick", Rgb(0.3f, 0.9f, 1f)),
            };
            var bottle = items.First(x => x.id == "water_bottle"); bottle.refillWith = "water";
            items.First(x => x.id == "lockpick").opensLock = "any";
            items.First(x => x.id == "farm_key").opensLock = "farm_shed";
            var stim = items.First(x => x.id == "stim_pack"); stim.stamina = 60; stim.cooldown = 45f; stim.useSeconds = 1.2f;
            var tea = items.First(x => x.id == "herbal_tea"); tea.warmth = 1.2f; tea.vitamins = 6; tea.fatigue = 10; tea.kcal = 5;
            var soup = items.First(x => x.id == "vegetable_soup"); soup.warmth = 1f; soup.maxCharges = 1;
            var bread = items.First(x => x.id == "bread"); bread.maxCharges = 2;
            var beans = items.First(x => x.id == "canned_food"); beans.maxCharges = 2;
            items.First(x => x.id == "matches").maxStack = 1;
            db.items = items;

            // ---------------- recipes
            ItemAmount A(string id, int n = 1) => new ItemAmount(id, n);
            Recipe R(string id, string name, string cat, ItemAmount output, ItemAmount[] ing, string[] tools = null, bool fire = false, float sec = 3f, string skill = "Crafting", int lvl = 0, float xp = 10f)
                => new Recipe { id = id, displayName = name, category = cat, output = output, ingredients = ing, tools = tools ?? new string[0], needsFire = fire, seconds = sec, skill = skill, skillLevel = lvl, xp = xp };
            db.recipes = new List<Recipe>
            {
                R("campfire_kit", "Campfire Kit", "Survival", A("campfire_kit"), new[] { A("stick", 4), A("stone", 3), A("dry_grass", 2) }, new[] { "fire" }, false, 5f, "Survival", 0, 15),
                R("rope", "Rope", "Survival", A("rope"), new[] { A("dry_grass", 6) }, null, false, 4f, "Crafting", 0, 8),
                R("firewood", "Firewood Bundle", "Survival", A("firewood"), new[] { A("stick", 3) }, new[] { "knife" }, false, 3f, "Survival", 0, 5),
                R("wooden_crate", "Wooden Crate", "Survival", A("wooden_crate"), new[] { A("planks", 4), A("nails", 12) }, new[] { "hammer" }, false, 8f, "Crafting", 3, 30),
                R("planks", "Wooden Planks", "Survival", A("planks"), new[] { A("firewood", 2) }, new[] { "axe" }, false, 5f, "Crafting", 1, 12),
                R("stone_knife", "Stone Knife", "Tools", A("stone_knife"), new[] { A("flint", 1), A("stick", 1), A("rope", 1) }, null, false, 5f, "Crafting", 0, 15),
                R("wooden_spear", "Wooden Spear", "Tools", A("wooden_spear"), new[] { A("stick", 2), A("rope", 1) }, new[] { "knife" }, true, 6f, "Crafting", 1, 20),
                R("bow", "Improvised Bow", "Tools", A("bow"), new[] { A("stick", 3), A("rope", 2), A("tree_resin", 1) }, new[] { "knife" }, false, 10f, "Crafting", 4, 40),
                R("arrows", "Flint Arrows", "Tools", A("arrows", 5), new[] { A("stick", 2), A("flint", 1), A("tree_resin", 1) }, new[] { "knife" }, false, 6f, "Archery", 0, 15),
                R("improvised_backpack", "Improvised Backpack", "Clothing", A("improvised_backpack"), new[] { A("stick", 2), A("rope", 3), A("rag", 4) }, new[] { "knife" }, false, 12f, "Crafting", 2, 45),
                R("rags_shirt", "Tear T-Shirt into Rags", "Clothing", A("rag", 4), new[] { A("tshirt_red", 1) }, new[] { "knife" }, false, 3f, "Crafting", 0, 5),
                R("rags_hoodie", "Tear Hoodie into Rags", "Clothing", A("rag", 6), new[] { A("hoodie", 1) }, new[] { "knife" }, false, 4f, "Crafting", 0, 5),
                R("bandage", "Bandage", "Medical", A("bandage"), new[] { A("rag", 2) }, null, false, 3f, "Medical", 0, 10),
                R("herbal_poultice", "Herbal Poultice", "Medical", A("herbal_poultice"), new[] { A("herbs", 3), A("rag", 1) }, null, false, 4f, "Medical", 2, 18),
                R("boil_water", "Boil Water", "Cooking", A("water_bottle"), new ItemAmount[0], new[] { "cooking" }, true, 6f, "Cooking", 0, 6),
                R("cooked_fish", "Grilled Fish", "Cooking", A("cooked_fish"), new[] { A("raw_fish", 1) }, null, true, 6f, "Cooking", 0, 12),
                R("cooked_mushroom", "Roasted Mushrooms", "Cooking", A("cooked_mushroom"), new[] { A("brown_mushroom", 2) }, null, true, 4f, "Cooking", 0, 8),
                R("herbal_tea", "Herbal Tea", "Cooking", A("herbal_tea"), new[] { A("herbs", 2), A("raspberries", 1) }, new[] { "cooking" }, true, 5f, "Cooking", 1, 10),
                R("vegetable_soup", "Vegetable Soup", "Cooking", A("vegetable_soup"), new[] { A("carrot", 1), A("onion", 1), A("brown_mushroom", 1) }, new[] { "cooking" }, true, 8f, "Cooking", 2, 20),
                R("fire_starter", "Resin Fire Starter (Matches)", "Survival", A("matches"), new[] { A("tree_resin", 2), A("dry_grass", 3), A("flint", 1) }, new[] { "knife" }, false, 5f, "Survival", 3, 20),
                R("workbench_kit", "Workbench Kit", "Survival", A("workbench_kit"), new[] { A("planks", 4), A("nails", 10) }, new[] { "hammer" }, false, 10f, "Crafting", 1, 30),
                Station(R("lockpick", "Lockpick", "Tools", A("lockpick", 2), new[] { A("scrap_metal", 1) }, new[] { "hammer" }, false, 4f, "Crafting", 1, 10), "workbench", true),
                Station(R("reinforced_spear", "Reinforced Spear", "Tools", A("reinforced_spear"), new[] { A("wooden_spear", 1), A("scrap_metal", 2), A("rope", 1) }, new[] { "hammer" }, false, 8f, "Crafting", 2, 35), "workbench", true),
                Station(R("stim_pack", "Stim Pack", "Medical", A("stim_pack"), new[] { A("herbs", 3), A("bandage", 1), A("scrap_metal", 1) }, null, false, 6f, "Medical", 1, 25), "workbench", true),
            };
            db.items.Add(I("reinforced_spear", "Reinforced Spear", ItemCategory.Weapon, Dev("Items/Arrow"), 1, 4, 1, 1.4f, "Scrap-metal head bolted to a hardened shaft.", Rgb(0.5f, 0.95f, 1f)).Tool("spear", 160, 32, EquipSlot.Primary));
            SmileWildlife.EditorTools.WildlifeSetup.AddItems(db);   // hunting items (Assets/SmileWildlife)
            Economy(db);
            EditorUtility.SetDirty(db);
        }

        static ItemDef Book(string id, string name, string skill, Color tint)
        {
            var d = I(id, name, ItemCategory.Book, Dev("Items/Scroll"), 1, 2, 1, 0.3f, $"Read it to learn: {skill} +150 XP.", tint);
            d.teachesSkill = skill; d.teachesXp = 150; d.useAnimation = "Loot_Search"; d.useSeconds = 4f; return d;
        }
        static ItemDef Blueprint(string id, string name, string recipes, Color tint)
        {
            var d = I(id, name, ItemCategory.Book, Dev("Items/Scroll"), 1, 1, 1, 0.05f, "Read it to learn new workbench recipes.", tint);
            d.teachesRecipe = recipes; d.useAnimation = "Loot_Search"; d.useSeconds = 3f; d.value = 60; return d;
        }
        static Recipe Station(Recipe r, string station, bool blueprint) { r.station = station; r.needsBlueprint = blueprint; return r; }

        /// <summary>Prices for traders, quality rolls for gear, which items show on Alex.</summary>
        static void Economy(ItemDatabase db)
        {
            foreach (var d in db.items)
            {
                if (d.value <= 1)
                {
                    float baseV = d.category switch
                    {
                        ItemCategory.Food => 6, ItemCategory.Drink => 5, ItemCategory.Medical => 18, ItemCategory.Tool => 30, ItemCategory.Weapon => 40,
                        ItemCategory.Clothing => 22, ItemCategory.Backpack => 55, ItemCategory.Resource => 2, ItemCategory.Crafted => 10, ItemCategory.Book => 25,
                        ItemCategory.Placeable => 24, _ => 5
                    };
                    d.value = Mathf.Max(1, Mathf.RoundToInt(baseV * (1f + (d.width * d.height - 1) * 0.15f)));
                }
                d.rollsRarity = d.category == ItemCategory.Weapon || d.category == ItemCategory.Clothing || d.category == ItemCategory.Backpack || (d.category == ItemCategory.Tool && d.maxDurability > 0 && d.damage > 0);
                if (d.slot == EquipSlot.Back) d.visualChild = "AlexBackpack";
            }
            var coin = db.Get("gold_coin"); if (coin != null) coin.value = 15;
            var key = db.Get("farm_key"); if (key != null) key.value = 0;
        }

        static ItemDef Place(ItemDef d, string prefab) { d.placePrefab = prefab; d.useAnimation = "Loot_Gather"; d.useSeconds = 3f; return d; }

        // ------------------------------------------------------------------ scene
        static void WireScene()
        {
            var pc = Object.FindAnyObjectByType<SmileCharacter.PlayerController>();
            if (pc == null) { Debug.LogError("[Survival] No PlayerController in the open scene."); return; }
            var p = pc.gameObject;
            T Ensure<T>(GameObject go) where T : Component => go.TryGetComponent<T>(out var c) ? c : Undo.AddComponent<T>(go);
            Ensure<CharacterProgression>(p);
            Ensure<PlayerInventory>(p);
            Ensure<SurvivalStats>(p);
            Ensure<CraftingSystem>(p);
            Ensure<SurvivalBridge>(p);
            Ensure<Wallet>(p);
            Ensure<RecipeBook>(p);
            Ensure<EquipmentVisuals>(p);
            Ensure<SmileCharacter.EmoteWheel>(p);

            var sys = GameObject.Find("Survival System") ?? new GameObject("Survival System");
            Undo.RegisterCreatedObjectUndo(sys, "Survival System");
            var clock = Ensure<SurvivalClock>(sys);
            Ensure<SurvivalUI>(sys);
            Ensure<SaveSystem>(sys);
            // loading reloads the scene, so it has to be in the build
            var scenePath = p.scene.path;
            var buildScenes = EditorBuildSettings.scenes.ToList();
            if (!buildScenes.Any(x => x.path == scenePath)) { buildScenes.Insert(0, new EditorBuildSettingsScene(scenePath, true)); EditorBuildSettings.scenes = buildScenes.ToArray(); }
            var lake = GameObject.Find("Lake");
            if (lake && lake.GetComponent<Renderer>()) clock.waterLevel = lake.GetComponent<Renderer>().bounds.center.y;
            clock.referenceAltitude = clock.waterLevel;

            // a stash near Alex with gear to try everything out
            var start = p.transform.position;
            var stash = GameObject.Find("Abandoned Camp Stash");
            if (stash == null)
            {
                stash = GameObject.CreatePrimitive(PrimitiveType.Cube);
                stash.name = "Abandoned Camp Stash";
                Undo.RegisterCreatedObjectUndo(stash, "stash");
                var pos = start + p.transform.right * 2.2f + p.transform.forward * 1.2f;
                if (Physics.Raycast(pos + Vector3.up * 5f, Vector3.down, out var hit, 20f)) pos = hit.point;
                stash.transform.position = pos + Vector3.up * 0.3f;
                stash.transform.localScale = new Vector3(1.1f, 0.6f, 0.7f);
                stash.transform.rotation = p.transform.rotation;
                var m = new Material(Shader.Find("HDRP/Lit")); m.SetColor("_BaseColor", new Color(0.38f, 0.26f, 0.15f)); m.SetFloat("_Smoothness", 0.15f);
                AssetDatabase.CreateAsset(m, "Assets/SmileSurvival/StashWood.mat");
                stash.GetComponent<Renderer>().sharedMaterial = m;
            }
            var wc = Ensure<WorldContainer>(stash);
            wc.title = "Abandoned Camp Stash"; wc.width = 10; wc.height = 10; wc.destroyWhenEmpty = false;
            wc.initialItems = new List<ItemAmount>
            {
                new ItemAmount("winter_jacket", 1), new ItemAmount("hoodie", 1), new ItemAmount("cargo_pants", 1), new ItemAmount("hiking_boots", 1),
                new ItemAmount("tactical_vest", 1), new ItemAmount("beanie", 1), new ItemAmount("gloves", 1), new ItemAmount("scarf", 1),
                new ItemAmount("rain_poncho", 1), new ItemAmount("utility_belt", 1), new ItemAmount("hatchet", 1), new ItemAmount("cooking_pot", 1),
                new ItemAmount("campfire_kit", 1), new ItemAmount("canned_food", 2), new ItemAmount("bread", 1), new ItemAmount("raw_fish", 2),
                new ItemAmount("carrot", 2), new ItemAmount("onion", 1), new ItemAmount("medicine", 1), new ItemAmount("rag", 4),
                new ItemAmount("survival_guide", 1), new ItemAmount("cookbook", 1), new ItemAmount("medical_handbook", 1), new ItemAmount("craft_manual", 1),
                new ItemAmount("flint", 2), new ItemAmount("firewood", 3), new ItemAmount("nails", 20), new ItemAmount("hammer", 1), new ItemAmount("map", 1),
            };
            EditorUtility.SetDirty(wc);

            // forage spots around the start (Gather [G] / Pick up [E]) - they respawn
            AddForage(start, "Mushroom Patch", SmileCharacter.LootMove.Gather, new[] { ("brown_mushroom", 2), ("red_mushroom", 1) }, new Color(0.55f, 0.35f, 0.2f), new Vector3(-4, 0, 5));
            AddForage(start, "Fireweed", SmileCharacter.LootMove.Gather, new[] { ("herbs", 3) }, new Color(0.75f, 0.35f, 0.75f), new Vector3(5, 0, 6));
            AddForage(start, "Dry Grass Tuft", SmileCharacter.LootMove.Gather, new[] { ("dry_grass", 5) }, new Color(0.8f, 0.72f, 0.45f), new Vector3(-6, 0, -3));
            AddForage(start, "Raspberry Bush", SmileCharacter.LootMove.Gather, new[] { ("raspberries", 4) }, new Color(0.75f, 0.15f, 0.2f), new Vector3(3, 0, -6));
            AddForage(start, "Flint Stones", SmileCharacter.LootMove.PickUp, new[] { ("flint", 2) }, new Color(0.5f, 0.5f, 0.55f), new Vector3(-2, 0, -7));
            AddForage(start, "Pine Resin", SmileCharacter.LootMove.Gather, new[] { ("tree_resin", 2) }, new Color(0.9f, 0.65f, 0.2f), new Vector3(7, 0, 1));
            AddForage(start, "Fallen Branches", SmileCharacter.LootMove.PickUp, new[] { ("stick", 3) }, new Color(0.4f, 0.28f, 0.18f), new Vector3(-7, 0, 2));

            // the old chest/crate lootables gain a few more useful things
            foreach (var l in Object.FindObjectsByType<SmileCharacter.Lootable>())
            {
                if (l.name.StartsWith("Supply Crate") && l.contents.All(c => c.itemId != "energy_bar"))
                {
                    var list = l.contents.ToList(); list.Add(new SmileCharacter.Lootable.Entry { itemId = "energy_bar", amount = 2 }); list.Add(new SmileCharacter.Lootable.Entry { itemId = "running_magazine", amount = 1 });
                    Undo.RecordObject(l, "loot"); l.contents = list.ToArray(); EditorUtility.SetDirty(l);
                }
                if (l.name.StartsWith("Chest") && l.contents.All(c => c.itemId != "fishing_rod"))
                {
                    var list = l.contents.ToList(); list.Add(new SmileCharacter.Lootable.Entry { itemId = "fishing_rod", amount = 1 }); list.Add(new SmileCharacter.Lootable.Entry { itemId = "cap", amount = 1 });
                    Undo.RecordObject(l, "loot"); l.contents = list.ToArray(); EditorUtility.SetDirty(l);
                }
            }

            EditorSceneManager.MarkSceneDirty(p.scene);
            EditorSceneManager.SaveScene(p.scene);
        }

        static void AddForage(Vector3 start, string name, SmileCharacter.LootMove move, (string id, int n)[] items, Color c, Vector3 offset)
        {
            var existing = GameObject.Find(name);
            if (existing != null) return;
            var pos = start + offset;
            if (Physics.Raycast(pos + Vector3.up * 10f, Vector3.down, out var hit, 30f, ~0, QueryTriggerInteraction.Ignore)) pos = hit.point;
            var root = new GameObject(name);
            Undo.RegisterCreatedObjectUndo(root, name);
            root.transform.position = pos;
            var mat = new Material(Shader.Find("HDRP/Lit")); mat.SetColor("_BaseColor", c); mat.SetFloat("_Smoothness", 0.2f);
            AssetDatabase.CreateAsset(mat, $"Assets/SmileSurvival/Forage_{name.Replace(" ", "")}.mat");
            var rnd = new System.Random(name.GetHashCode());
            for (int i = 0; i < 5; i++)
            {
                var g = GameObject.CreatePrimitive(i % 2 == 0 ? PrimitiveType.Sphere : PrimitiveType.Capsule);
                Object.DestroyImmediate(g.GetComponent<Collider>());
                g.transform.SetParent(root.transform, false);
                g.transform.localPosition = new Vector3((float)rnd.NextDouble() * 0.6f - 0.3f, 0.06f, (float)rnd.NextDouble() * 0.6f - 0.3f);
                float s = 0.08f + (float)rnd.NextDouble() * 0.08f;
                g.transform.localScale = new Vector3(s, s * 1.2f, s);
                g.GetComponent<Renderer>().sharedMaterial = mat;
            }
            var l = root.AddComponent<SmileCharacter.Lootable>();
            l.move = move;
            l.contents = items.Select(x => new SmileCharacter.Lootable.Entry { itemId = x.id, amount = x.n }).ToArray();
            l.destroyWhenEmpty = false;
            l.respawnSeconds = 240f;
        }
    }
}
