using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.SceneManagement;

namespace SmileSurvival
{
    // =====================================================================================
    //  Save file model (JsonUtility friendly: flat lists, no recursion)
    // =====================================================================================
    [Serializable]
    public class StackRec
    {
        public string id; public int count = 1, charges; public float durability, ageHours; public bool dirtyWater; public int rarity;
        public int parent = -1;          // index of the stack (in the same list) whose pockets hold this one; -1 = root
        public string slot;              // root of the player inventory: the equipment slot it is worn in
        public int x, y; public bool rotated;
    }

    [Serializable] public class SkillRec { public string name; public int level; public float xp; }
    [Serializable] public class ContainerRec { public string id; public string kind; public string title; public Vector3 pos; public Quaternion rot; public int w, h; public bool locked; public float refillAt = -1f; public List<StackRec> stacks = new List<StackRec>(); }
    [Serializable] public class HarvestRec { public string id; public float respawnAt; }
    [Serializable] public class StationRec { public string id; public Vector3 pos; public Quaternion rot; }
    [Serializable] public class FireRec { public Vector3 pos; public float burnHours, heat; }

    [Serializable]
    public class StatsRec
    {
        public float health, stamina, calories, hydration, stomachVolume, protein, carbs, fat, vitamins, bodyTemperature, wetness, fatigue, poisonHours;
        public int bleeding; public bool dead;
        public float sKcal, sWater, sProtein, sCarbs, sFat, sVit;
    }

    [Serializable]
    public class SaveData
    {
        public int version = 1;
        public string scene;
        public string savedAt;               // ISO local time
        public string label;                 // "Day 3 14:20 · Lv 4"
        public float playSeconds;
        // player
        public Vector3 position; public float rotationY; public float cameraYaw;
        public StatsRec stats = new StatsRec();
        // progression
        public int level; public float xp; public int attributePoints, skillPoints;
        public float strength, constitution, dexterity, intelligence;
        public List<SkillRec> skills = new List<SkillRec>();
        // inventory
        public List<StackRec> inventory = new List<StackRec>();
        public int[] hotbar = new int[9];
        // world
        public float hour; public int day;
        public List<ContainerRec> containers = new List<ContainerRec>();
        public List<FireRec> fires = new List<FireRec>();
        public List<string> lootEmptied = new List<string>();   // scene lootables that are looted / respawning
        public List<string> lootRemoved = new List<string>();   // scene lootables that were destroyed (picked up stones...)
        // foundation additions
        public int credits = -1;                                 // -1 = old save, keep the default
        public List<string> knownRecipes = new List<string>();
        public List<HarvestRec> harvested = new List<HarvestRec>();
        public List<StationRec> stations = new List<StationRec>();
        // world changes owned by other systems (filled through SaveSystem.CapturingWorld / AppliedWorld)
        public List<string> felledTrees = new List<string>();   // SmileTreeFelling: "terrain|index|kind"
        public string quests = "";                               // SmileQuest: quest progress + rumours (its own JSON)
    }

    /// <summary>Summary of a slot for the menu (read without loading the whole game).</summary>
    public class SaveSlotInfo { public string slot, label, savedAt, path; public float playSeconds; public Texture2D thumbnail; public bool exists; }

    // =====================================================================================
    //  Save system
    // =====================================================================================
    /// <summary>
    /// Persistent saves in Application.persistentDataPath/Saves:
    ///  - manual slots 1..5, a quicksave (F5 / F9) and a rotating autosave (timer + on quit)
    ///  - everything that matters: Alex's position, vitals and metabolism, attributes, skills, level, the full nested inventory
    ///    (every worn bag and its pockets), hotbar, time of day, world containers (stash, placed crates, dropped piles),
    ///    lit campfires, looted / picked-up world objects
    ///  - JPG thumbnail per save, "Continue" from the latest save on start
    /// Loading reloads the scene for a clean world and then applies the save.
    /// </summary>
    [DefaultExecutionOrder(100)]
    public class SaveSystem : MonoBehaviour
    {
        public static SaveSystem Instance { get; private set; }
        public const string AutoSlot = "autosave", QuickSlot = "quicksave";
        public static readonly string[] ManualSlots = { "slot1", "slot2", "slot3", "slot4", "slot5" };

        [Tooltip("Master switch. OFF while making the game: every Play starts fresh - no continue, no autosave, no quicksave/quickload, the GAME tab can't save or load. Toggle with Tools > Smile Survival > Save Persistence.")]
        public bool persistenceEnabled = false;
        [Tooltip("Load the most recent save automatically when the game starts.")]
        public bool continueOnStart = true;
        [Tooltip("Real minutes between autosaves (0 = off).")]
        public float autosaveMinutes = 5f;

        public event Action<string> Message;
        public float PlaySeconds { get; private set; }
        public bool IsLoading { get; private set; }

        static SaveData pendingLoad;          // survives the scene reload
        static bool skipContinue;             // "New game" / already continued this session
        static float carriedPlaySeconds;
        static HashSet<string> sceneLootIds;  // ids of all lootables the scene starts with

        float autosaveTimer;

        // Enter Play Mode without domain reload keeps statics alive between play sessions - reset them at startup
        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        static void ResetStatics() { pendingLoad = null; skipContinue = false; carriedPlaySeconds = 0f; sceneLootIds = null; CapturingWorld = null; AppliedWorld = null; }

        public static string Dir => Path.Combine(Application.persistentDataPath, "Saves");
        static string PathOf(string slot) => Path.Combine(Dir, slot + ".json");
        static string ThumbOf(string slot) => Path.Combine(Dir, slot + ".jpg");

        void Awake()
        {
            Instance = this;
            autosaveMinutes = PlayerPrefs.GetFloat("smile.autosave", autosaveMinutes);
            continueOnStart = PlayerPrefs.GetInt("smile.continue", continueOnStart ? 1 : 0) == 1;
            // remember what the scene contains before anything is picked up
            sceneLootIds = new HashSet<string>(FindObjectsByType<SmileCharacter.Lootable>().Select(LootId));
            foreach (var w in FindObjectsByType<WorldContainer>()) w.sceneId = ContainerId(w);
        }

        IEnumerator Start()
        {
            PlaySeconds = carriedPlaySeconds; carriedPlaySeconds = 0f;
            yield return null;                      // let every Start() (starting items, UI) run first
            if (pendingLoad != null) { var d = pendingLoad; pendingLoad = null; Apply(d); }
            else if (persistenceEnabled && continueOnStart && !skipContinue)
            {
                var latest = Latest();
                if (latest != null) { var d = Read(latest.slot); if (d != null && d.scene == SceneManager.GetActiveScene().name) { Apply(d); Say($"Continued: {d.label}"); } }
            }
            skipContinue = true;                    // only once per session
            Ready = true;
        }

        /// <summary>True once the session is set up (continued / loaded). Saving before that would overwrite a good save with the default start.</summary>
        public bool Ready { get; private set; }

        void Update()
        {
            PlaySeconds += Time.unscaledDeltaTime;
            if (!persistenceEnabled) return;
            var kb = Keyboard.current;
            if (kb != null)
            {
                bool keys = SmileSurvival.Options.GameOptions.On("save_quickkeys");
                if (keys && SmileSurvival.Options.SmileInput.Down("quicksave")) Save(QuickSlot);
                if (keys && SmileSurvival.Options.SmileInput.Down("quickload")) Load(QuickSlot);
            }
            if (autosaveMinutes > 0f && !IsLoading && Ready)
            {
                autosaveTimer += Time.unscaledDeltaTime;
                bool canSave = SurvivalStats.Instance == null || !SurvivalStats.Instance.dead;
                if (autosaveTimer >= autosaveMinutes * 60f && canSave) { autosaveTimer = 0f; Save(AutoSlot, quiet: false, label: "Autosave"); }
            }
        }

        void OnApplicationQuit()
        {
            if (persistenceEnabled && Ready && !IsLoading && SurvivalStats.Instance != null && !SurvivalStats.Instance.dead) Save(AutoSlot, quiet: true, thumbnail: false);
        }

        void Say(string m) => Message?.Invoke(m);

        // ---------------------------------------------------------------- public API
        public bool Save(string slot, bool quiet = false, bool thumbnail = true, string label = null)
        {
            if (!persistenceEnabled) { if (!quiet) Say("Saving is disabled (Tools > Smile Survival > Save Persistence)"); return false; }
            if (!Ready || IsLoading) { if (!quiet) Say("Can't save while the game is loading"); return false; }
            try
            {
                var d = Capture();
                Directory.CreateDirectory(Dir);
                var tmp = PathOf(slot) + ".tmp";
                File.WriteAllText(tmp, JsonUtility.ToJson(d, true));
                if (File.Exists(PathOf(slot)))
                {
                    if (slot == AutoSlot) File.Copy(PathOf(slot), PathOf("autosave_previous"), true);   // one rolling backup
                    File.Delete(PathOf(slot));
                }
                File.Move(tmp, PathOf(slot));        // atomic-ish: never leave a half-written save
                if (thumbnail) StartCoroutine(Thumbnail(slot));
                if (!quiet) Say($"{label ?? "Game saved"}  ({SlotTitle(slot)})");
                return true;
            }
            catch (Exception e) { Debug.LogError($"[Save] {e}"); Say("Save failed: " + e.Message); return false; }
        }

        public bool Load(string slot)
        {
            if (!persistenceEnabled) { Say("Loading is disabled (Tools > Smile Survival > Save Persistence)"); return false; }
            var d = Read(slot);
            if (d == null) { Say($"No save in {SlotTitle(slot)}"); return false; }
            IsLoading = true;
            pendingLoad = d; skipContinue = true; carriedPlaySeconds = d.playSeconds;
            Time.timeScale = 1f;
            var scene = string.IsNullOrEmpty(d.scene) ? SceneManager.GetActiveScene().name : d.scene;
            SceneManager.LoadScene(scene);
            return true;
        }

        public void NewGame()
        {
            pendingLoad = null; skipContinue = true; carriedPlaySeconds = 0f;
            Time.timeScale = 1f;
            SceneManager.LoadScene(SceneManager.GetActiveScene().name);
        }

        public static void Delete(string slot)
        {
            if (File.Exists(PathOf(slot))) File.Delete(PathOf(slot));
            if (File.Exists(ThumbOf(slot))) File.Delete(ThumbOf(slot));
        }

        public static SaveData Read(string slot)
        {
            try { return File.Exists(PathOf(slot)) ? JsonUtility.FromJson<SaveData>(File.ReadAllText(PathOf(slot))) : null; }
            catch (Exception e) { Debug.LogWarning($"[Save] corrupt {slot}: {e.Message}"); return null; }
        }

        public static SaveSlotInfo Info(string slot, bool withThumb = true)
        {
            var i = new SaveSlotInfo { slot = slot, path = PathOf(slot) };
            var d = Read(slot);
            if (d == null) return i;
            i.exists = true; i.label = d.label; i.savedAt = d.savedAt; i.playSeconds = d.playSeconds;
            if (withThumb && File.Exists(ThumbOf(slot)))
            {
                var t = new Texture2D(2, 2); t.LoadImage(File.ReadAllBytes(ThumbOf(slot))); i.thumbnail = t;
            }
            return i;
        }

        public static SaveSlotInfo Latest() =>
            new[] { AutoSlot, QuickSlot }.Concat(ManualSlots).Where(s => File.Exists(PathOf(s)))
                .OrderByDescending(s => File.GetLastWriteTimeUtc(PathOf(s))).Select(s => Info(s, false)).FirstOrDefault();

        public static string SlotTitle(string slot) => slot == AutoSlot ? "Autosave" : slot == QuickSlot ? "Quicksave" : "Slot " + slot.Replace("slot", "");

        IEnumerator Thumbnail(string slot)
        {
            // hide the UI for this one frame so the picture shows the world
            var hidden = FindObjectsByType<Canvas>().Where(c => c.enabled && c.isRootCanvas && c.renderMode == RenderMode.ScreenSpaceOverlay).ToList();
            foreach (var c in hidden) c.enabled = false;
            yield return new WaitForEndOfFrame();
            foreach (var c in hidden) if (c) c.enabled = true;
            Texture2D shot = null;
            try
            {
                shot = ScreenCapture.CaptureScreenshotAsTexture();
                var rt = RenderTexture.GetTemporary(320, 180);
                Graphics.Blit(shot, rt);
                var prev = RenderTexture.active; RenderTexture.active = rt;
                var small = new Texture2D(320, 180, TextureFormat.RGB24, false);
                small.ReadPixels(new Rect(0, 0, 320, 180), 0, 0); small.Apply();
                RenderTexture.active = prev; RenderTexture.ReleaseTemporary(rt);
                File.WriteAllBytes(ThumbOf(slot), small.EncodeToJPG(80));
                Destroy(small);
            }
            catch (Exception e) { Debug.LogWarning($"[Save] thumbnail: {e.Message}"); }
            if (shot) Destroy(shot);
        }

        // ---------------------------------------------------------------- ids
        static string Round(Vector3 p) => $"{Mathf.RoundToInt(p.x * 10)}_{Mathf.RoundToInt(p.y * 10)}_{Mathf.RoundToInt(p.z * 10)}";
        public static string LootId(SmileCharacter.Lootable l) => l.name + "@" + Round(l.transform.position);
        static string ContainerId(WorldContainer w) => w.name + "@" + Round(w.transform.position);

        // ---------------------------------------------------------------- capture
        SaveData Capture()
        {
            var d = new SaveData();
            var inv = PlayerInventory.Instance; var st = SurvivalStats.Instance; var pr = CharacterProgression.Instance; var clk = SurvivalClock.Instance;
            d.scene = SceneManager.GetActiveScene().name;
            d.savedAt = DateTime.Now.ToString("yyyy-MM-dd HH:mm");
            d.playSeconds = PlaySeconds;
            if (inv)
            {
                d.position = inv.transform.position; d.rotationY = inv.transform.eulerAngles.y;
                var cam = inv.GetComponent<SmileCharacter.ThirdPersonCamera>(); if (cam) d.cameraYaw = cam.yaw;
                var index = new Dictionary<ItemStack, int>();
                foreach (var kv in inv.equipped.Where(kv => kv.Value != null).OrderBy(kv => kv.Key))
                    WriteStack(d.inventory, kv.Value, -1, kv.Key.ToString(), 0, 0, false, index);
                for (int i = 0; i < 9; i++) d.hotbar[i] = inv.hotbar[i] != null && index.TryGetValue(inv.hotbar[i], out var hi) ? hi : -1;
            }
            if (st) d.stats = st.Capture();
            if (pr)
            {
                d.level = pr.level; d.xp = pr.xp; d.attributePoints = pr.attributePoints; d.skillPoints = pr.skillPoints;
                d.strength = pr.strength; d.constitution = pr.constitution; d.dexterity = pr.dexterity; d.intelligence = pr.intelligence;
                d.skills = pr.skills.Select(s => new SkillRec { name = s.name, level = s.level, xp = s.xp }).ToList();
            }
            if (clk) { d.hour = clk.hour; d.day = clk.day; }
            d.label = $"Day {d.day}  {(int)d.hour:00}:{(int)(d.hour % 1f * 60f):00}  ·  Level {d.level}";

            foreach (var w in WorldContainer.All)
            {
                var c = new ContainerRec { id = w.sceneId, kind = w.spawnKind, title = w.title, pos = w.transform.position, rot = w.transform.rotation, w = w.Grid.width, h = w.Grid.height, locked = w.locked, refillAt = w.refillAt };
                var idx = new Dictionary<ItemStack, int>();
                foreach (var p in w.Grid.items) WriteStack(c.stacks, p.stack, -1, null, p.x, p.y, p.rotated, idx);
                d.containers.Add(c);
            }
            foreach (var h in HeatSource.All.Where(h => h.spawned && h.heat > 0)) d.fires.Add(new FireRec { pos = h.transform.position, burnHours = h.burnHours, heat = h.heat });

            var present = new HashSet<string>();
            foreach (var l in FindObjectsByType<SmileCharacter.Lootable>(FindObjectsInactive.Include))
            {
                var id = LootId(l); present.Add(id);
                if (l.IsEmpty) d.lootEmptied.Add(id);
            }
            if (sceneLootIds != null) d.lootRemoved = sceneLootIds.Where(id => !present.Contains(id)).ToList();
            if (Wallet.Instance) d.credits = Wallet.Instance.credits;
            if (RecipeBook.Instance) d.knownRecipes = RecipeBook.Instance.known.ToList();
            foreach (var h in Harvestable.All) if (h.Depleted) d.harvested.Add(new HarvestRec { id = h.name + "@" + Round(h.transform.position), respawnAt = h.respawnAt });
            foreach (var cs in CraftingStation.All) if (cs.name == "Workbench") d.stations.Add(new StationRec { id = cs.stationId, pos = cs.transform.position, rot = cs.transform.rotation });
            CapturingWorld?.Invoke(d);
            return d;
        }

        /// <summary>Other systems (map, farm...) write their world changes into the save here.</summary>
        public static event Action<SaveData> CapturingWorld;
        /// <summary>Other systems read their world changes back from a loaded save here.</summary>
        public static event Action<SaveData> AppliedWorld;

        static void WriteStack(List<StackRec> list, ItemStack s, int parent, string slot, int x, int y, bool rot, Dictionary<ItemStack, int> index)
        {
            int me = list.Count;
            list.Add(new StackRec { id = s.id, count = s.count, charges = s.charges, durability = s.durability, ageHours = s.ageHours, dirtyWater = s.dirtyWater, rarity = (int)s.rarity, parent = parent, slot = slot, x = x, y = y, rotated = rot });
            index[s] = me;
            if (s.contents != null) foreach (var p in s.contents.items) WriteStack(list, p.stack, me, null, p.x, p.y, p.rotated, index);
        }

        // ---------------------------------------------------------------- apply
        void Apply(SaveData d)
        {
            IsLoading = true;
            try
            {
                var inv = PlayerInventory.Instance; var st = SurvivalStats.Instance; var pr = CharacterProgression.Instance; var clk = SurvivalClock.Instance;
                if (inv)
                {
                    var cc = inv.GetComponent<CharacterController>();
                    if (cc) cc.enabled = false;
                    inv.transform.SetPositionAndRotation(d.position, Quaternion.Euler(0, d.rotationY, 0));
                    if (cc) cc.enabled = true;
                    var cam = inv.GetComponent<SmileCharacter.ThirdPersonCamera>(); if (cam) cam.yaw = d.cameraYaw;

                    inv.ClearAll();
                    var built = BuildStacks(d.inventory);
                    for (int i = 0; i < d.inventory.Count; i++)
                        if (d.inventory[i].parent < 0 && Enum.TryParse(d.inventory[i].slot, out EquipSlot es) && built[i] != null) inv.equipped[es] = built[i];
                    for (int i = 0; i < 9; i++) inv.hotbar[i] = d.hotbar != null && i < d.hotbar.Length && d.hotbar[i] >= 0 && d.hotbar[i] < built.Count ? built[d.hotbar[i]] : null;
                    inv.NotifyChanged();
                }
                if (st) st.Restore(d.stats);
                if (pr)
                {
                    pr.level = Mathf.Max(1, d.level); pr.xp = d.xp; pr.attributePoints = d.attributePoints; pr.skillPoints = d.skillPoints;
                    pr.strength = d.strength; pr.constitution = d.constitution; pr.dexterity = d.dexterity; pr.intelligence = d.intelligence;
                    foreach (var s in d.skills) { var k = pr.Skill(s.name); if (k != null) { k.level = s.level; k.xp = s.xp; } }
                    pr.NotifyChanged();
                }
                if (clk) { clk.hour = d.hour; clk.day = Mathf.Max(1, d.day); }

                // world containers: scene ones get their contents back, runtime ones are re-created
                foreach (var w in WorldContainer.All.ToList()) if (!string.IsNullOrEmpty(w.spawnKind)) Destroy(w.gameObject);
                foreach (var c in d.containers)
                {
                    WorldContainer w = null;
                    if (string.IsNullOrEmpty(c.kind)) w = WorldContainer.All.FirstOrDefault(x => x.sceneId == c.id);
                    else if (c.kind == "crate") w = WorldContainer.SpawnCrate(c.pos - Vector3.up * 0.35f, c.rot, snap: false);
                    else if (c.kind == "pile") w = WorldContainer.SpawnPile(c.pos - Vector3.up * 0.12f);
                    if (w == null) continue;
                    w.Grid.items.Clear();
                    var built = BuildStacks(c.stacks);
                    for (int i = 0; i < c.stacks.Count; i++)
                        if (c.stacks[i].parent < 0 && built[i] != null && !w.Grid.TryPlace(built[i], c.stacks[i].x, c.stacks[i].y, c.stacks[i].rotated)) w.Grid.AutoAdd(built[i]);
                    w.locked = c.locked; w.refillAt = c.refillAt;
                    w.Grid.NotifyChanged();
                    if (w.destroyWhenEmpty && w.Grid.items.Count == 0) Destroy(w.gameObject);
                }
                foreach (var f in d.fires) { var h = HeatSource.SpawnCampfire(f.pos, snap: false); h.burnHours = f.burnHours; h.heat = f.heat; }

                foreach (var l in FindObjectsByType<SmileCharacter.Lootable>(FindObjectsInactive.Include))
                {
                    var id = LootId(l);
                    if (d.lootRemoved.Contains(id)) Destroy(l.gameObject);
                    else if (d.lootEmptied.Contains(id)) l.MarkEmpty();
                }

                if (Wallet.Instance && d.credits >= 0) Wallet.Instance.Set(d.credits);
                if (RecipeBook.Instance) { RecipeBook.Instance.known.Clear(); foreach (var r in d.knownRecipes) RecipeBook.Instance.known.Add(r); }
                foreach (var h in Harvestable.All.ToList())
                {
                    var rec = d.harvested.FirstOrDefault(x => x.id == h.name + "@" + Round(h.transform.position));
                    if (rec != null) h.SetDepleted(rec.respawnAt); else if (h.Depleted) h.Regrow();
                }
                foreach (var cs in CraftingStation.All.ToList()) if (cs.name == "Workbench") Destroy(cs.gameObject);
                foreach (var sr in d.stations) CraftingStation.SpawnWorkbench(sr.pos, sr.rot);
                AppliedWorld?.Invoke(d);
            }
            catch (Exception e) { Debug.LogError($"[Save] load failed: {e}"); Say("Load failed: " + e.Message); }
            IsLoading = false;
            autosaveTimer = 0f;
        }

        /// <summary>Re-creates the stacks of a flat list and puts children into their parents' pockets.</summary>
        static List<ItemStack> BuildStacks(List<StackRec> recs)
        {
            var built = new List<ItemStack>(recs.Count);
            foreach (var r in recs)
            {
                if (ItemDatabase.Instance?.Get(r.id) == null) { built.Add(null); Debug.LogWarning($"[Save] unknown item '{r.id}' skipped"); continue; }
                built.Add(new ItemStack(r.id, r.count) { charges = r.charges, durability = r.durability, ageHours = r.ageHours, dirtyWater = r.dirtyWater, rarity = (Rarity)r.rarity });
            }
            for (int i = 0; i < recs.Count; i++)
            {
                var r = recs[i]; if (r.parent < 0 || built[i] == null) continue;
                var parent = r.parent < built.Count ? built[r.parent] : null;
                var g = parent?.contents; if (g == null) continue;
                if (!g.TryPlace(built[i], r.x, r.y, r.rotated)) g.AutoAdd(built[i]);
            }
            return built;
        }
    }
}
