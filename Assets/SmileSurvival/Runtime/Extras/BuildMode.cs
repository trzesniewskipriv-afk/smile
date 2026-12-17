using UnityEngine;
using UnityEngine.InputSystem;

namespace SmileSurvival
{
    /// <summary>
    /// Placement preview for placeable items (ported from NorthKit's BuildModeState + BuildingCost):
    /// a holographic ghost follows where you look, green = OK / red = blocked or too steep.
    /// LMB place · R rotate (Shift+R back) · Esc / RMB-click cancel.
    /// </summary>
    public class BuildMode : MonoBehaviour
    {
        public static bool Active => inst != null && inst.stack != null;
        static BuildMode inst;
        public static int LastEndFrame = -10;

        ItemStack stack; GameObject ghost; Material ghostMat; Vector3 size; float yaw; bool ok; Vector3 pos;
        float rmbDownAt;
        Camera cachedCam;   // Camera.main is a tag search - look it up once, not every frame
        const float MaxDistance = 6f, MaxSlope = 32f;

        void TryFindCamera() => cachedCam = Camera.main;

        public static void Begin(ItemStack s)
        {
            if (s?.Def == null) return;
            if (inst == null) inst = new GameObject("BuildMode").AddComponent<BuildMode>();
            inst.Setup(s);
        }

        public static void Cancel() { if (inst) inst.End(); }

        static Vector3 SizeOf(string kind) => kind switch { "campfire" => new Vector3(1.2f, 0.5f, 1.2f), "crate" => new Vector3(0.9f, 0.7f, 0.7f), "workbench" => new Vector3(1.6f, 0.9f, 0.75f), _ => Vector3.one };

        void Setup(ItemStack s)
        {
            End();
            stack = s; size = SizeOf(s.Def.placePrefab);
            var pc = PlayerInventory.Instance; yaw = pc ? pc.transform.eulerAngles.y + 180f : 0f;
            ghost = GameObject.CreatePrimitive(s.Def.placePrefab == "campfire" ? PrimitiveType.Cylinder : PrimitiveType.Cube);
            ghost.name = "Build Ghost"; Destroy(ghost.GetComponent<Collider>());
            ghost.transform.localScale = s.Def.placePrefab == "campfire" ? new Vector3(size.x, size.y * 0.5f, size.z) : size;
            var sh = Shader.Find("HDRP/Unlit") ?? Shader.Find("Unlit/Color");
            ghostMat = new Material(sh);
            if (sh != null && sh.name == "HDRP/Unlit")
            {
                ghostMat.SetFloat("_SurfaceType", 1f); ghostMat.SetFloat("_BlendMode", 0f);
                ghostMat.EnableKeyword("_SURFACE_TYPE_TRANSPARENT"); ghostMat.renderQueue = 3000;
                ghostMat.SetInt("_SrcBlend", (int)UnityEngine.Rendering.BlendMode.SrcAlpha); ghostMat.SetInt("_DstBlend", (int)UnityEngine.Rendering.BlendMode.OneMinusSrcAlpha); ghostMat.SetInt("_ZWrite", 0);
            }
            ghost.GetComponent<Renderer>().sharedMaterial = ghostMat;
            ghost.GetComponent<Renderer>().shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            UI.SurvivalUI.Instance?.CloseWindow();
            UI.SurvivalUI.Instance?.SetBuildPrompt($"PLACING  {s.Def.displayName.ToUpper()}   <color=#5EF6FF>LMB</color> place   <color=#5EF6FF>R</color> rotate   <color=#FF2E9A>ESC</color> cancel");
            Hints.Show("build_mode", "Aim where you want it. The hologram turns <color=#FF2E9A>red</color> on steep or blocked ground.");
        }

        void End()
        {
            if (stack != null) LastEndFrame = Time.frameCount;
            if (ghost) Destroy(ghost);
            if (ghostMat) Destroy(ghostMat);
            stack = null;
            UI.SurvivalUI.Instance?.SetBuildPrompt(null);
        }

        void Update()
        {
            if (stack == null) return;
            var inv = PlayerInventory.Instance;
            if (cachedCam == null || !cachedCam.isActiveAndEnabled) TryFindCamera();
            var cam = cachedCam;
            if (inv == null || cam == null || inv.ContainerOf(stack) == null) { End(); return; }
            var kb = Keyboard.current; var m = Mouse.current;
            if (kb != null && kb.escapeKey.wasPressedThisFrame) { End(); return; }
            if (m != null)
            {
                if (m.rightButton.wasPressedThisFrame) rmbDownAt = Time.unscaledTime;
                if (m.rightButton.wasReleasedThisFrame && Time.unscaledTime - rmbDownAt < 0.2f) { End(); return; }   // a click, not a camera drag
            }
            if (kb != null && SmileSurvival.Options.SmileInput.Down("build_rotate")) yaw += kb.leftShiftKey.isPressed ? -45f : 45f;

            // aim: ray from the screen centre, clamped to a few metres in front of Alex
            var ray = cam.ViewportPointToRay(new Vector3(0.5f, 0.42f, 0));
            Vector3 origin = inv.transform.position;
            Vector3 target = origin + inv.transform.forward * 2f;
            if (Physics.Raycast(ray, out var aim, 30f, ~0, QueryTriggerInteraction.Ignore) && !aim.collider.transform.IsChildOf(inv.transform)) target = aim.point;
            Vector3 flat = target - origin; flat.y = 0;
            if (flat.magnitude > MaxDistance) target = origin + flat.normalized * MaxDistance;
            if (flat.magnitude < 1.2f) target = origin + (flat.sqrMagnitude > 0.01f ? flat.normalized : inv.transform.forward) * 1.2f;
            ok = Physics.Raycast(target + Vector3.up * 3f, Vector3.down, out var ground, 8f, ~0, QueryTriggerInteraction.Ignore);
            if (ok)
            {
                pos = ground.point;
                ok = Vector3.Angle(ground.normal, Vector3.up) <= MaxSlope;
                var rot = Quaternion.Euler(0, yaw, 0);
                var c = pos + Vector3.up * (size.y * 0.5f + 0.05f);
                foreach (var hit in Physics.OverlapBox(c, size * 0.45f, rot, ~0, QueryTriggerInteraction.Ignore))
                    if (hit != ground.collider && !hit.transform.IsChildOf(inv.transform) && !(hit is TerrainCollider)) { ok = false; break; }
                ghost.transform.SetPositionAndRotation(pos + Vector3.up * (ghost.transform.localScale.y * (stack.Def.placePrefab == "campfire" ? 1f : 0.5f)), rot);
            }
            var col = ok ? new Color(0f, 0.95f, 1f, 0.35f) : new Color(1f, 0.15f, 0.4f, 0.35f);
            ghostMat.SetColor("_UnlitColor", col); ghostMat.SetColor("_Color", col); ghostMat.SetColor("_BaseColor", col);

            if (m != null && m.leftButton.wasPressedThisFrame && !UI.SurvivalUI.PointerOverUI())
            {
                if (!ok) { UI.SurvivalUI.Instance?.Toast("Can't place it there"); return; }
                Place(inv);
            }
        }

        void Place(PlayerInventory inv)
        {
            var d = stack.Def; var rot = Quaternion.Euler(0, yaw, 0);
            switch (d.placePrefab)
            {
                case "campfire": HeatSource.SpawnCampfire(pos); break;
                case "crate": WorldContainer.SpawnCrate(pos, rot, snap: false); break;
                case "workbench": CraftingStation.SpawnWorkbench(pos, rot); break;
                default: UI.SurvivalUI.Instance?.Toast($"Nothing to build for '{d.placePrefab}'"); End(); return;
            }
            UI.SurvivalUI.Instance?.Toast($"Placed {d.displayName}");
            inv.RemoveOne(stack);
            CharacterProgression.Instance?.AddSkillXp("Survival", 6f);
            var pc = inv.GetComponent<SmileCharacter.PlayerController>();
            if (pc && pc.animator) pc.animator.CrossFadeInFixedTime("Loot_PickUp", 0.15f, 0);
            End();
        }
    }
}
