// Adds a working carrier tail hook (arrestor hook) to Su-30 family aircraft.
// Reuses the game's own Assembly-CSharp TailHook + ArrestorGear physics, so the
// trap behaves exactly like a vanilla naval fighter's.
using System;
using System.Collections.Generic;
using System.Reflection;
using BepInEx;
using BepInEx.Configuration;
using HarmonyLib;
using NuclearOption.SavedMission;
using UnityEngine;

namespace Su30TailHook
{
    [BepInPlugin("com.dsh.su30tailhook", "Su-30 Tail Hook 0.6.24", "0.6.24")]
    public class Plugin : BaseUnityPlugin
    {
        internal static Plugin Instance;

        internal static ConfigEntry<bool> Enabled;
        internal static ConfigEntry<float> HookMass;
        internal static ConfigEntry<float> HookLength;
        internal static ConfigEntry<float> HookPitch;
        internal static ConfigEntry<float> HingeHeight;
        internal static ConfigEntry<float> HingeAft;
        internal static ConfigEntry<float> NudgeX;
        internal static ConfigEntry<float> NudgeY;
        internal static ConfigEntry<float> NudgeZ;
        internal static ConfigEntry<bool> ShowVisual;
        internal static ConfigEntry<bool> StockModel;
        internal static ConfigEntry<string> DonorFilter;
        internal static ConfigEntry<string> TemplateKey;
        internal static ConfigEntry<bool> Survey;
        internal static ConfigEntry<bool> Verbose;
        internal static ConfigEntry<bool> EquipViaLoadout;
        internal static ConfigEntry<string> StationName;
        internal static ConfigEntry<bool> ShareNetworkIndex;


        private float _scanTimer;
        private float _surveyTimer;
        private readonly HashSet<int> _loggedAircraft = new HashSet<int>();
        private readonly HashSet<int> _surveyedHooks = new HashSet<int>();
        private readonly Dictionary<int, int> _attempts = new Dictionary<int, int>();

        private class RigState
        {
            public GameObject rig;
            public float bestZ;
            public float bestMinY;
            public Vector3 arm;
            public float len;
            public float rear;
            public string sig;
            public bool stockOk;
            public bool placed;
            public float lastStockTry;
        }

        private readonly Dictionary<int, RigState> _rigs = new Dictionary<int, RigState>();

        private void Awake()
        {
            Instance = this;
            Enabled = Config.Bind("General", "Enable", true,
                "Attach a tail hook to Su-30 aircraft when they spawn.");
            HookMass = Config.Bind("Hook", "Hook Mass (kg)", 120f,
                new ConfigDescription("Mass credited to the hook. Only affects the arrestor gear spring impulse.",
                    new AcceptableValueRange<float>(10f, 2000f)));
            HookLength = Config.Bind("Hook", "Hook Length (m)", 2.949f,
                new ConfigDescription("Length of the hook arm from hinge to hook point.",
                    new AcceptableValueRange<float>(0.3f, 6f)));
            HookPitch = Config.Bind("Hook", "Hook Pitch (deg)", 30f,
                new ConfigDescription("Angle the hook arm swings down to when deployed (the stowed "
                    + "position is level with the fuselage). 0 = straight back, 90 = straight down.",
                    new AcceptableValueRange<float>(0f, 90f)));
            HingeHeight = Config.Bind("Hook", "Hinge Height (m)", 2.019f,
                new ConfigDescription("Height of the hinge above the lowest point of the whole aircraft "
                    + "(tyre contact when parked on its gear). Vanilla naval hooks hinge around 1.2-1.6 m there.",
                    new AcceptableValueRange<float>(-2f, 6f)));
            HingeAft = Config.Bind("Hook", "Hinge Aft (m)", 2f,
                new ConfigDescription("Distance the hinge sits behind the rearmost tip of the model. "
                    + "Positive values move the hook toward the tail (aft); negative values pull it forward.",
                    new AcceptableValueRange<float>(-8f, 8f)));
            NudgeX = Config.Bind("Hook", "Nudge X (m)", 0f,
                new ConfigDescription("Local X tweak of the hinge anchor.", new AcceptableValueRange<float>(-5f, 5f)));
            NudgeY = Config.Bind("Hook", "Nudge Y (m)", 0f,
                new ConfigDescription("Local Y tweak of the hinge anchor.", new AcceptableValueRange<float>(-5f, 5f)));
            NudgeZ = Config.Bind("Hook", "Nudge Z (m)", 0f,
                new ConfigDescription("Local Z tweak of the hinge anchor.", new AcceptableValueRange<float>(-5f, 5f)));
            ShowVisual = Config.Bind("Hook", "Show Visual", true,
                "Draw a simple hook arm (no collider).");
            StockModel = Config.Bind("Visual", "Stock Hook Model", true,
                "Clone the game's own tail hook model from a vanilla hook aircraft (e.g. the KR-67) "
                + "instead of drawing a cylinder. Falls back to the cylinder until such an aircraft "
                + "is loaded in the scene.");
            DonorFilter = Config.Bind("Visual", "Donor Key Contains", "",
                "Only clone the model from aircraft whose name/jsonKey contains this text "
                + "(case-insensitive, e.g. \"kr67\"). Empty = any aircraft that already has a hook.");
            TemplateKey = Config.Bind("Visual", "Template Key Contains", "kr67",
                "Prefer the loaded stand-alone tail hook template whose name/jsonKey contains this text "
                + "(case-insensitive). Empty = pick automatically from whatever hooks are loaded. "
                + "All players should use the same value so everyone sees the same hook model.");
            Survey = Config.Bind("Diagnostics", "Survey Stock Hooks", true,
                "Log the hinge geometry of every stock aircraft tail hook in the scene, so this "
                + "mod's placement can be compared against a vanilla hook.");
            Verbose = Config.Bind("General", "Verbose", true,
                "Log aircraft scanning and placement details.");
            EquipViaLoadout = Config.Bind("Loadout", "Strict Station Requirement", false,
                "Add a 'Tail Hook' station to the loadout screen. The hook only appears when the "
                + "loadout actually carries it, so heavy Su-30 loadouts can leave it off.");
            StationName = Config.Bind("Loadout", "Station Name", "Tail Hook",
                "Name of the extra loadout station.");
            ShareNetworkIndex = Config.Bind("Network", "Share Definition Index", true,
                "Register the custom Tail Hook mount in Encyclopedia.IndexLookup so a multiplayer spawn "
                + "request can serialize it. All players should run the same mod build; if the host does "
                + "not run this mod the spawn request can still be rejected.");
            BuildMountAssets();
            TryRegisterNetworkIndex();
            InstallHarmony();
            Logger.LogInfo("Su-30 tail hook ready; scanning for Su-30 aircraft every second.");
        }

        private void Update()
        {
            if (!Enabled.Value) return;
            _scanTimer += Time.unscaledDeltaTime;
            if (_scanTimer < 1f) return;
            _scanTimer = 0f;
            Scan();
            SurveyStockHooks();
        }

        private void Scan()
        {
            TryRegisterNetworkIndex();
            Aircraft[] all = UnityEngine.Object.FindObjectsOfType<Aircraft>();
            for (int i = 0; i < all.Length; i++)
            {
                Aircraft ac = all[i];
                if (ac == null) continue;
                bool match = LooksLikeSu30(ac);
                if (!match) continue;
                // The hangar/preview airframe is a stripped display instance whose renderers do not
                // describe the real aircraft, so its bounds put the hook in the wrong place. Only
                // build the hook on an actual player-controlled jet (also keeps AI Su-30s clean).
                bool playerJet = ac.Player != null;
                bool equipped = playerJet && (!EquipViaLoadout.Value || IsEquipped(ac));
                if (_rigs.ContainsKey(ac.GetInstanceID()))
                {
                    // Keep a hook that was already attached: the loadout UI can drop the
                    // station index when a preset is reloaded, and destroying the rig made
                    // the hook vanish right after spawning.
                    Reposition(ac);
                    TryUpgradeVisual(ac);
                    continue;
                }
                if (!equipped)
                {
                    if (_loggedAircraft.Add(ac.GetInstanceID()))
                        Logger.LogInfo("[Su30Hook] '" + ac.name + "' has no hook fitted; hook stays off.");
                    continue;
                }
                bool hasHook = ac.GetComponentInChildren<TailHook>(true) != null;
                if (hasHook) continue;
                TryAttach(ac);
            }
        }

        // ---------- loadout station ----------

        private static Harmony _harmony;
        private static WeaponMount _hookMount;
        private static GameObject _mountPrefab;
        private static HardpointSet _station;
        private static Hardpoint _stationPoint;

        private static void InstallHarmony()
        {
            try
            {
                MethodInfo target = AccessTools.Method(typeof(WeaponManager), "InitializeWeaponManager");
                if (target == null)
                {
                    Instance.Logger.LogWarning("[Su30Hook] WeaponManager.InitializeWeaponManager missing; loadout station disabled.");
                    return;
                }
                _harmony = new Harmony("com.dsh.su30tailhook.station");
                MethodInfo avail = AccessTools.Method(typeof(WeaponChecker), "GetAvailableWeaponsNonAlloc");
                if (avail != null)
                {
                    _harmony.Patch(avail, postfix: new HarmonyMethod(
                        typeof(Plugin).GetMethod("GetAvailablePostfix", BindingFlags.Static | BindingFlags.NonPublic)));
                    Instance.Logger.LogInfo("[Su30Hook] weapon filter hook installed.");
                }
                else
                {
                    Instance.Logger.LogWarning("[Su30Hook] WeaponChecker.GetAvailableWeaponsNonAlloc not found.");
                }

                MethodInfo show = AccessTools.Method(typeof(LoadoutSelector), "ShowHardpoints");
                if (show != null)
                {
                    _harmony.Patch(show, prefix: new HarmonyMethod(
                        typeof(Plugin).GetMethod("ShowHardpointsPrefix", BindingFlags.Static | BindingFlags.NonPublic)));
                    Instance.Logger.LogInfo("[Su30Hook] loadout screen hook installed.");
                }
                Instance.Logger.LogInfo("[Su30Hook] loadout station patch installed.");
            }
            catch (Exception e)
            {
                Instance.Logger.LogError("[Su30Hook] loadout station patch failed: " + e);
            }
        }

        private static void WeaponInitPrefix(WeaponManager __instance)
        {
            try
            {
                Aircraft a = AircraftOf(__instance);
                Instance.Logger.LogInfo("[Su30Hook] WM init on '" + (a == null ? "?" : a.name) + "'.");
                EnsureStation(__instance);
            }
            catch (Exception e)
            {
                Instance.Logger.LogError("[Su30Hook] WM init prefix failed: " + e);
            }
        }

        private static void GetAvailablePostfix(object[] __args)
        {
            try
            {
                if (__args == null || __args.Length < 6) return;
                HardpointSet set = __args[1] as HardpointSet;
                List<WeaponMount> list = __args[5] as List<WeaponMount>;
                if (set == null || list == null || _hookMount == null) return;
                if (set.name != StationName.Value) return;
                if (list.Contains(_hookMount)) return;
                list.Add(_hookMount);
                if (Verbose.Value) Instance.Logger.LogInfo("[Su30Hook] made 'Tail Hook' selectable in station '" + set.name + "'.");
            }
            catch (Exception e)
            {
                Instance.Logger.LogError("[Su30Hook] availability postfix failed: " + e);
            }
        }

        private static void ShowHardpointsPrefix(LoadoutSelector __instance)
        {
            try
            {
                FieldInfo f = typeof(LoadoutSelector).GetField("aircraft", BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public);
                Aircraft a = f == null ? null : f.GetValue(__instance) as Aircraft;
                if (a == null || a.weaponManager == null) return;
                Instance.Logger.LogInfo("[Su30Hook] loadout screen for '" + a.name + "' sets=" + (a.weaponManager.hardpointSets == null ? -1 : a.weaponManager.hardpointSets.Length) + ".");
                EnsureStation(a.weaponManager);
            }
            catch (Exception e)
            {
                Instance.Logger.LogError("[Su30Hook] loadout screen hook failed: " + e);
            }
        }

        private static Aircraft AircraftOf(WeaponManager wm)
        {
            FieldInfo f = typeof(WeaponManager).GetField("aircraft", BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public);
            return f == null ? null : f.GetValue(wm) as Aircraft;
        }

        private static Array EmptyArrayOf(Type owner, string fieldName)
        {
            FieldInfo f = owner.GetField(fieldName, BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public);
            if (f == null) return new object[0];
            return Array.CreateInstance(f.FieldType.GetElementType(), 0);
        }

        private static void EnsureStation(WeaponManager wm)
        {
            try
            {
                TryRegisterNetworkIndex();
                if (wm == null) return;
                Aircraft ac = AircraftOf(wm);
                if (ac == null) return;
                if (!LooksLikeSu30(ac))
                {
                    return;
                }
                if (Verbose.Value) Instance.Logger.LogInfo("[Su30Hook] inspecting '" + ac.name + "' sets=" + (wm.hardpointSets == null ? -1 : wm.hardpointSets.Length) + ".");
                HardpointSet[] sets = wm.hardpointSets;
                if (sets == null || sets.Length == 0) return;
                string want = StationName.Value;
                for (int i = 0; i < sets.Length; i++)
                {
                    if (sets[i] != null && sets[i].name == want) return;
                }

                // The game compares loadout.weapons.Count with hardpointSets.Length and resets the
                // loadout on mismatch, so keep both lists in step when growing the array.
                BuildMountAssets();
                Loadout loadout = ac.loadout;
                int n = sets.Length;
                int c = loadout != null && loadout.weapons != null ? loadout.weapons.Count : -1;
                if (c == n)
                {
                    loadout.weapons.Add(_hookMount);
                    if (Verbose.Value) Instance.Logger.LogInfo("[Su30Hook] padded loadout '" + ac.name + "' to " + (c + 1) + " slots (hook fitted).");
                }
                else if (c == -1)
                {
                    if (Verbose.Value) Instance.Logger.LogInfo("[Su30Hook] no loadout yet on '" + ac.name + "'; adding station without padding.");
                }
                else if (c != n + 1)
                {
                    if (Verbose.Value) Instance.Logger.LogInfo("[Su30Hook] station skipped on '" + ac.name
                        + "': sets=" + n + " loadout=" + c + ".");
                    return;
                }
                if (Verbose.Value) Instance.Logger.LogInfo("[Su30Hook] station on '" + ac.name + "' sets=" + n + " loadout=" + c);

                BuildMountAssets();

                GameObject point = new GameObject("DshTailHookPoint");
                point.transform.SetParent(ac.transform, false);
                point.layer = ac.gameObject.layer;

                Hardpoint hp = new Hardpoint();
                hp.transform = point.transform;
                hp.part = PickPart(ac);
                hp.BuiltInWeapons = new Weapon[0];
                hp.BuiltInTurrets = new Turret[0];
                hp.bayDoors = new BayDoor[0];
                SetField(hp, "pylonOptions", EmptyArrayOf(typeof(Hardpoint), "pylonOptions"));
                hp.HardpointIndex = sets.Length;

                HardpointSet set = new HardpointSet();
                set.name = want;
                set.weaponOptions = new List<WeaponMount>();
                set.weaponOptions.Add(_hookMount);
                set.hardpoints = new List<Hardpoint>();
                set.hardpoints.Add(hp);
                set.precludingHardpointSets = new List<byte>();

                HardpointSet[] grown = new HardpointSet[sets.Length + 1];
                Array.Copy(sets, grown, sets.Length);
                grown[sets.Length] = set;
                wm.hardpointSets = grown;
                _station = set;
                _stationPoint = hp;
                Instance.Logger.LogInfo("[Su30Hook] added loadout station '" + want + "' (sets "
                    + sets.Length + " -> " + grown.Length + ").");
            }
            catch (Exception e)
            {
                Instance.Logger.LogError("[Su30Hook] EnsureStation failed: " + e);
            }
        }

        private static void BuildMountAssets()
        {
            if (_mountPrefab == null)
            {
                _mountPrefab = new GameObject("DshTailHookMount");
                _mountPrefab.hideFlags = HideFlags.HideAndDontSave;
                _mountPrefab.transform.position = new Vector3(0f, -6000f, 0f);
            }
            if (_hookMount != null) return;

            WeaponInfo info = ScriptableObject.CreateInstance<WeaponInfo>();
            info.name = "DshTailHook";
            info.weaponName = "Tail Hook";
            info.shortName = "HOOK";
            info.description = "Arrestor hook for carrier landings.";

            WeaponMount m = ScriptableObject.CreateInstance<WeaponMount>();
            m.name = "DshTailHook";
            m.jsonKey = "dsh_tailhook";
            m.mountName = "Tail Hook";
            m.prefab = _mountPrefab;
            m.info = info;
            m.tailHook = true;
            m.ammo = 1;
            m.mass = HookMass.Value;
            m.emptyMass = 0f;
            m.emptyCost = 0f;
            _hookMount = m;
        }

        private static bool _netRegistered;
        private static int _netIndex = -1;

        // A WeaponMount crosses the network as an index into Encyclopedia.IndexLookup, not as a JSON
        // key, so a runtime-created mount has to be appended to that lookup or the spawn command
        // throws "it was not in Encyclopedia lookup". Both peers append at the same position as long
        // as they run the same mod list, which keeps the index in sync.
        private static void TryRegisterNetworkIndex()
        {
            if (_netRegistered || _hookMount == null) return;
            if (!ShareNetworkIndex.Value)
            {
                _netRegistered = true;
                Instance.Logger.LogInfo("[Su30Hook] network definition sharing disabled; multiplayer spawns with the hook station may be rejected.");
                return;
            }
            try
            {
                Encyclopedia enc = Encyclopedia.i;
                if (enc == null || enc.IndexLookup == null) return;
                INetworkDefinition def = _hookMount;
                if (def.LookupIndex.HasValue)
                {
                    _netIndex = def.LookupIndex.Value;
                    _netRegistered = true;
                    return;
                }
                int idx = enc.IndexLookup.IndexOf(def);
                if (idx < 0)
                {
                    idx = enc.IndexLookup.Count;
                    enc.IndexLookup.Add(def);
                }
                def.LookupIndex = idx;
                _netIndex = idx;
                _netRegistered = true;
                Instance.Logger.LogInfo("[Su30Hook] network definition '" + _hookMount.jsonKey + "' registered at index "
                    + idx + " (lookup size=" + enc.IndexLookup.Count + ").");
            }
            catch (Exception e)
            {
                _netRegistered = true;
                Instance.Logger.LogWarning("[Su30Hook] network definition registration failed: " + e.Message);
            }
        }

        private static bool IsEquipped(Aircraft ac)
        {
            try
            {
                WeaponManager wm = ac.weaponManager;
                if (wm == null || wm.hardpointSets == null) return false;
                string want = StationName.Value;
                for (int i = 0; i < wm.hardpointSets.Length; i++)
                {
                    HardpointSet s = wm.hardpointSets[i];
                    if (s == null || s.name != want) continue;
                    // A station that exists but has no mount yet is the default state right
                    // after spawning (the loadout often has fewer entries than the sets), so
                    // count it as fitted; only an explicitly swapped-out mount disables it.
                    return s.weaponMount == null || s.weaponMount.tailHook || s.weaponMount.prefab == null;
                }
            }
            catch { }
            return false;
        }

        internal static bool LooksLikeSu30(Aircraft ac)
        {
            string name = (ac.unitName ?? string.Empty) + " " + ac.name + " " + (ac.definition != null ? ac.definition.jsonKey : string.Empty);
            return Normalize(name).Contains("su30");
        }

        private static string Normalize(string s)
        {
            if (s == null) return string.Empty;
            return s.ToLowerInvariant().Replace("-", "").Replace("_", "").Replace(" ", "");
        }

        internal bool TryAttach(Aircraft ac)
        {
            if (ac == null) return true;
            if (ac.GetComponentInChildren<TailHook>(true) != null) return true;
            if (ac.rb == null) return false;

            UnitPart part = PickPart(ac);
            if (part == null || part.rb == null) return false;
            if (part.parentUnit == null) part.parentUnit = ac;

            GameObject rig = null;
            try
            {
                Transform t = part.transform;

                // Renderer bounds of a freshly spawned unit can cover only part of the model,
                // so attach early and keep re-anchoring while the rest of the airframe streams in.
                Bounds bounds;
                bool haveBounds = TryLocalMeshBounds(ac, t, out bounds);
                if (!haveBounds || bounds.size.z < 5f || bounds.size.z > 80f)
                {
                    haveBounds = TryLocalRendererBounds(ac, t, out bounds);
                }
                Bounds cb;
                if (TryLocalBounds(ac, t, out cb) && (!haveBounds || cb.size.z > bounds.size.z))
                {
                    bounds = cb;
                    haveBounds = true;
                }

                int attempts;
                _attempts.TryGetValue(ac.GetInstanceID(), out attempts);
                attempts++;
                _attempts[ac.GetInstanceID()] = attempts;

                // 5 m..80 m along the fuselage is the only plausible range for a Su-30: anything
                // outside means a stray renderer (map marker, trail) polluted the measurement.
                if (haveBounds && (bounds.size.z < 5f || bounds.size.z > 80f)) haveBounds = false;
                if (!haveBounds && attempts < 20) return false;
                // A freshly spawned prefab streams its meshes in over a few frames; early on only
                // part of the fuselage exists, so the AABB can be lopsided (e.g. min.x=-2.25 vs
                // max.x=+1.19) and the centreline lands half a metre off. Wait for symmetry.


                Vector3 fwd = t.InverseTransformDirection(ac.transform.forward);
                float rear = fwd.z >= 0f ? -1f : 1f;   // local -Z or +Z depending on model heading

                Vector3 anchor = ComputeAnchor(bounds, haveBounds, rear);
                anchor += new Vector3(NudgeX.Value, NudgeY.Value, NudgeZ.Value);

                float angle = HookPitch.Value * Mathf.Deg2Rad;
                Vector3 arm = ComputeArm(rear, angle);
                float len = Mathf.Max(0.3f, HookLength.Value);

                rig = new GameObject("Su30TailHookRig");
                rig.transform.SetParent(t, false);
                rig.transform.localPosition = anchor;
                rig.transform.localRotation = Quaternion.identity;
                rig.SetActive(false);

                Transform hinge = new GameObject("hinge").transform;
                hinge.SetParent(rig.transform, false);

                // The vanilla TailHook rotates the "hook" transform about its local X axis by
                // Lerp(stowedAngle, deployedAngle, deployedAmount), which is exactly the
                // stow-on-spawn / drop-on-approach animation. So the arm and its tip must live
                // *under* the hook transform, not next to it.
                Transform hook = new GameObject("hook").transform;
                hook.SetParent(rig.transform, false);
                hook.localPosition = Vector3.zero;

                Transform hookEnd = new GameObject("hookEnd").transform;
                hookEnd.SetParent(hook, false);
                hookEnd.localPosition = new Vector3(0f, 0f, rear * len);

                bool stock = false;
                if (ShowVisual.Value)
                {
                    stock = StockModel.Value && TryBuildStockVisual(hook, rear, len);
                    if (!stock) BuildVisual(hook, rear, len, ac);
                }

                TailHook th = rig.AddComponent<TailHook>();
                SetField(th, "hinge", hinge);
                SetField(th, "hook", hook);
                SetField(th, "hookEnd", hookEnd);
                SetField(th, "castPoint", hookEnd);
                SetField(th, "mass", HookMass.Value);
                SetField(th, "stowedAngle", 0f);
                SetField(th, "deployedAngle", rear * HookPitch.Value);

                rig.SetActive(true);

                _rigs[ac.GetInstanceID()] = new RigState
                {
                    rig = rig,
                    bestZ = haveBounds ? bounds.size.z : 0f,
                    bestMinY = haveBounds ? bounds.min.y : 0f,
                    len = len,
                    rear = rear,
                    stockOk = stock,
                    placed = false
                };

                if (Verbose.Value)
                {
                    string b = haveBounds
                        ? string.Format("size={0} bounds min={1} max={2}",
                            bounds.size.ToString("F2"), bounds.min.ToString("F2"), bounds.max.ToString("F2"))
                        : "bounds=none";
                    Instance.Logger.LogInfo(string.Format(
                        "[Su30Hook] attached to '{0}' part='{1}' anchor={2} armDir={3} len={4:F2} {5}",
                        ac.unitName, t.name, anchor.ToString("F2"), arm.ToString("F2"), len, b));
                }
                return true;
            }
            catch (Exception e)
            {
                if (rig != null) UnityEngine.Object.Destroy(rig);
                Plugin.Instance.Logger.LogError("[Su30Hook] attach failed: " + e);
                return false;
            }
        }

        private static Vector3 ComputeAnchor(Bounds b, bool have, float rear)
        {
            if (!have) return new Vector3(0f, -1.2f, rear * 8f);
            float zRear = rear < 0f ? b.min.z : b.max.z;
            // The arrestor hook lives on the aircraft centreline; taking the AABB centre made a
            // half-streamed spawn put it 0.5 m to the left. Nudge X is the deliberate offset.
            return new Vector3(0f,
                               b.min.y + HingeHeight.Value,
                               zRear + rear * HingeAft.Value);
        }

        private static Vector3 ComputeArm(float rear, float angle)
        {
            return (new Vector3(0f, 0f, rear) * Mathf.Cos(angle) + Vector3.down * Mathf.Sin(angle)).normalized;
        }

        private void Reposition(Aircraft ac)
        {
            RigState st;
            if (!_rigs.TryGetValue(ac.GetInstanceID(), out st) || st.rig == null) return;
            Transform t = st.rig.transform.parent;
            if (t == null) return;

            string sig = string.Format("{0:F2}|{1:F2}|{2:F2}|{3:F2}|{4:F2}|{5:F2}|{6:F2}|{7:F2}",
                HingeHeight.Value, HingeAft.Value, HookLength.Value, HookPitch.Value,
                NudgeX.Value, NudgeY.Value, NudgeZ.Value, HookMass.Value);
            bool cfgChanged = st.sig != sig;
            bool parked = ac.speed < 2f && Vector3.Dot(ac.transform.up, Vector3.up) > 0.97f;
            // Freeze the anchor once it has been placed: even a level-ish frame still jitters the
            // world AABB by a few centimetres. Before that, keep trying every scan so a spawn that
            // happened mid-stream still ends up centred as soon as the model is complete.
            if (!cfgChanged && st.placed) return;

            Bounds b;
            bool have = TryLocalMeshBounds(ac, t, out b);
            if (!have || b.size.z < 5f || b.size.z > 80f)
            {
                have = TryLocalRendererBounds(ac, t, out b);
            }
            Bounds cb;
            if (TryLocalBounds(ac, t, out cb) && (!have || cb.size.z > b.size.z))
            {
                b = cb;
                have = true;
            }
            if (!have) return;

            // World-space AABB grows as soon as the aircraft rolls or pitches, so re-anchoring
            // mid-manoeuvre made the hook slide around. Only re-fit while the aircraft is level;
            // once airborne and banked the anchor is frozen at its last good value.
            if (Vector3.Dot(ac.transform.up, Vector3.up) < 0.97f) return;
            if (b.size.z < 5f || b.size.z > 80f) return;
            if (Mathf.Abs(b.min.x + b.max.x) > Mathf.Max(0.05f, b.size.x * 0.03f)) return;

            Vector3 fwd = t.InverseTransformDirection(ac.transform.forward);
            float rear = fwd.z >= 0f ? -1f : 1f;
            Vector3 anchor = ComputeAnchor(b, true, rear)
                             + new Vector3(NudgeX.Value, NudgeY.Value, NudgeZ.Value);

            float angle = HookPitch.Value * Mathf.Deg2Rad;
            Vector3 arm = ComputeArm(rear, angle);
            float len = Mathf.Max(0.3f, HookLength.Value);

            float delta = Vector3.Distance(st.rig.transform.localPosition, anchor);
            bool lenChanged = Mathf.Abs(st.len - len) > 0.001f;
            st.sig = sig;
            if (delta < 0.02f && st.arm == arm && !lenChanged) return;

            st.rig.transform.localPosition = anchor;
            st.arm = arm;
            st.len = len;
            st.placed = true;
            st.bestZ = Mathf.Max(st.bestZ, b.size.z);
            st.bestMinY = b.min.y;

            Transform hook = st.rig.transform.Find("hook");
            Transform end = hook != null ? hook.Find("hookEnd") : null;
            if (end != null) end.localPosition = new Vector3(0f, 0f, rear * len);
            TailHook hookComp = st.rig.GetComponent<TailHook>();
            if (hookComp != null)
            {
                SetField(hookComp, "hookLength", len);
                SetField(hookComp, "mass", HookMass.Value);
                SetField(hookComp, "deployedAngle", rear * HookPitch.Value);
            }
            Transform vis = hook != null ? hook.Find("hookVisual") : null;
            if (vis != null)
            {
                vis.localPosition = new Vector3(0f, 0f, rear * len * 0.5f);
                vis.localRotation = Quaternion.Euler(rear > 0f ? 90f : -90f, 0f, 0f);
                vis.localScale = new Vector3(0.24f, len * 0.5f, 0.24f);
            }
            if (Verbose.Value && delta > 0.25f)
            {
                Instance.Logger.LogInfo(string.Format("[Su30Hook] re-anchored '{0}' anchor={1} size={2}",
                    ac.unitName, anchor.ToString("F2"), b.size.ToString("F2")));
            }
        }

        private void SurveyStockHooks()
        {
            if (!Survey.Value) return;
            _surveyTimer += Time.unscaledDeltaTime;
            if (_surveyTimer < 2f) return;
            _surveyTimer = 0f;

            TailHook[] hooks = UnityEngine.Object.FindObjectsOfType<TailHook>();
            for (int i = 0; i < hooks.Length; i++)
            {
                TailHook th = hooks[i];
                if (th == null) continue;
                if (th.transform.parent != null && th.transform.parent.name == "Su30TailHookRig") continue;
                Aircraft ac = GetField<Aircraft>(th, "aircraft") as Aircraft;
                if (ac == null || ac.definition == null) continue;
                if (LooksLikeSu30(ac)) continue;
                if (!_surveyedHooks.Add(ac.GetInstanceID())) continue;

                Transform hinge = GetField<Transform>(th, "hinge") as Transform;
                Transform end = GetField<Transform>(th, "hookEnd") as Transform;
                Bounds b;
                bool ok = TryFullAircraftBounds(ac, out b);
                string geo;
                if (ok && hinge != null && end != null)
                {
                    Vector3 h = ac.transform.InverseTransformPoint(hinge.position);
                    Vector3 e = ac.transform.InverseTransformPoint(end.position);
                    float rear = ac.transform.InverseTransformDirection(ac.transform.forward).z >= 0f ? -1f : 1f;
                    float zTip = rear < 0f ? b.min.z : b.max.z;
                    geo = string.Format(
                        "size={0} hinge={1} hingeAboveGround={2:F2} hingeInboard={3:F2} tipAboveGround={4:F2} len={5:F2}",
                        b.size.ToString("F2"), h.ToString("F2"), h.y - b.min.y,
                        Mathf.Abs(h.z - zTip), e.y - b.min.y, Vector3.Distance(h, e));
                }
                else
                {
                    geo = "bounds=none";
                }
                Logger.LogInfo(string.Format("[Su30Hook] stock hook '{0}' key='{1}' {2}",
                    ac.unitName, ac.definition.jsonKey, geo));
            }
        }

        // The hook rig itself (and anything mounted on another unit, e.g. a drop tank or a
        // missile hanging off a hardpoint) must not feed into the airframe bounds, otherwise
        // every re-anchor grows the bounds and drags the hook further aft.
        private static bool BelongsToAirframe(Component c, Aircraft ac)
        {
            Transform tr = c.transform;
            while (tr != null)
            {
                if (tr.name == "Su30TailHookRig") return false;
                tr = tr.parent;
            }
            Unit owner = c.GetComponentInParent<Unit>();
            return owner == null || owner == ac;
        }

        private static bool TryFullAircraftBounds(Aircraft ac, out Bounds bounds)
        {
            bounds = new Bounds();
            bool any = false;
            Transform space = ac.transform;
            Renderer[] rs = space.GetComponentsInChildren<Renderer>(true);
            for (int i = 0; i < rs.Length; i++)
            {
                Renderer r = rs[i];
                if (r == null || !r.enabled) continue;
                if (!(r is MeshRenderer) && !(r is SkinnedMeshRenderer)) continue;
                if (!BelongsToAirframe(r, ac)) continue;
                Bounds wb = r.bounds;
                if (wb.size.sqrMagnitude < 0.04f) continue;
                if (wb.size.sqrMagnitude > 40000f) continue;
                if (!EncapsulateWorld(space, wb, ref bounds, ref any)) return false;
            }
            return any;
        }

        private static bool EncapsulateWorld(Transform space, Bounds wb, ref Bounds bounds, ref bool any)
        {
            Vector3 center = wb.center;
            Vector3 ext = wb.extents;
            for (int sx = -1; sx <= 1; sx += 2)
            for (int sy = -1; sy <= 1; sy += 2)
            for (int sz = -1; sz <= 1; sz += 2)
            {
                Vector3 l = space.InverseTransformPoint(center + new Vector3(ext.x * sx, ext.y * sy, ext.z * sz));
                if (!any)
                {
                    bounds = new Bounds(l, Vector3.zero);
                    any = true;
                }
                else
                {
                    bounds.Encapsulate(l);
                }
            }
            return true;
        }

        private static T GetField<T>(object o, string name) where T : class
        {
            if (o == null) return null;
            Type t = o.GetType();
            while (t != null)
            {
                FieldInfo f = t.GetField(name, BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public);
                if (f != null) return f.GetValue(o) as T;
                t = t.BaseType;
            }
            return null;
        }

        private static UnitPart PickPart(Aircraft ac)
        {
            UnitPart[] parts = ac.GetComponentsInChildren<UnitPart>(true);
            UnitPart fallback = null;
            UnitPart biggest = null;
            for (int i = 0; i < parts.Length; i++)
            {
                UnitPart p = parts[i];
                if (p == null) continue;
                if (p.parentUnit != null && p.parentUnit != ac) continue;
                if (p.rb == null) continue;
                if (p.transform == ac.transform) return p;
                if (p.rb == ac.rb)
                {
                    if (biggest == null || p.mass > biggest.mass) biggest = p;
                }
                if (fallback == null) fallback = p;
            }
            return biggest != null ? biggest : fallback;
        }

        // Local-space AABB of the aircraft's colliders, expressed in the part's space.
        private static bool TryLocalBounds(Aircraft ac, Transform space, out Bounds bounds)
        {
            bounds = new Bounds();
            bool any = false;
            Collider[] cols = ac.GetComponentsInChildren<Collider>(true);
            for (int i = 0; i < cols.Length; i++)
            {
                Collider c = cols[i];
                if (c == null || c.isTrigger) continue;
                if (!c.transform.IsChildOf(ac.transform)) continue;
                if (!BelongsToAirframe(c, ac)) continue;
                Bounds wb = c.bounds;
                Vector3 center = wb.center;
                Vector3 ext = wb.extents;
                for (int sx = -1; sx <= 1; sx += 2)
                for (int sy = -1; sy <= 1; sy += 2)
                for (int sz = -1; sz <= 1; sz += 2)
                {
                    Vector3 w = center + new Vector3(ext.x * sx, ext.y * sy, ext.z * sz);
                    Vector3 l = space.InverseTransformPoint(w);
                    if (!any)
                    {
                        bounds = new Bounds(l, Vector3.zero);
                        any = true;
                    }
                    else
                    {
                        bounds.Encapsulate(l);
                    }
                }
            }
            return any;
        }

        // Rotation-invariant bounds: the renderer's own (mesh) bounds are fixed in its local
        // space, so a yawed or banked aircraft measures the same as a level one. The earlier
        // blow-up came from a stray renderer with absurd local bounds, hence the sanity clamp
        // and the fallback to the world-AABB path in the callers.
        private static bool TryLocalMeshBounds(Aircraft ac, Transform space, out Bounds bounds)
        {
            bounds = new Bounds();
            bool any = false;
            Renderer[] rs = ac.GetComponentsInChildren<Renderer>(true);
            for (int i = 0; i < rs.Length; i++)
            {
                Renderer r = rs[i];
                if (r == null || !r.enabled) continue;
                if (!(r is MeshRenderer) && !(r is SkinnedMeshRenderer)) continue;
                if (!BelongsToAirframe(r, ac)) continue;
                Bounds lb = r.localBounds;
                if (lb.size.sqrMagnitude <= 0.0025f) continue;
                if (lb.size.magnitude > 200f) continue;
                Vector3 center = lb.center;
                Vector3 ext = lb.extents;
                for (int sx = -1; sx <= 1; sx += 2)
                for (int sy = -1; sy <= 1; sy += 2)
                for (int sz = -1; sz <= 1; sz += 2)
                {
                    Vector3 w = r.transform.TransformPoint(center + new Vector3(ext.x * sx, ext.y * sy, ext.z * sz));
                    Vector3 l = space.InverseTransformPoint(w);
                    if (!any)
                    {
                        bounds = new Bounds(l, Vector3.zero);
                        any = true;
                    }
                    else
                    {
                        bounds.Encapsulate(l);
                    }
                }
            }
            return any;
        }

        // Same idea, but from the visual model's renderers. Colliders of a freshly spawned
        // unit can be incomplete, while the mesh bounds always describe the whole airframe.
        private static bool TryLocalRendererBounds(Aircraft ac, Transform space, out Bounds bounds)
        {
            bounds = new Bounds();
            bool any = false;
            Renderer[] rs = ac.GetComponentsInChildren<Renderer>(true);
            for (int i = 0; i < rs.Length; i++)
            {
                Renderer r = rs[i];
                if (r == null || !r.enabled) continue;
                if (!(r is MeshRenderer) && !(r is SkinnedMeshRenderer)) continue;
                if (!BelongsToAirframe(r, ac)) continue;
                Bounds wb = r.bounds;
                if (wb.size.sqrMagnitude < 0.04f) continue;
                if (wb.size.sqrMagnitude > 40000f) continue;
                Vector3 center = wb.center;
                Vector3 ext = wb.extents;
                for (int sx = -1; sx <= 1; sx += 2)
                for (int sy = -1; sy <= 1; sy += 2)
                for (int sz = -1; sz <= 1; sz += 2)
                {
                    Vector3 w = center + new Vector3(ext.x * sx, ext.y * sy, ext.z * sz);
                    Vector3 l = space.InverseTransformPoint(w);
                    if (!any)
                    {
                        bounds = new Bounds(l, Vector3.zero);
                        any = true;
                    }
                    else
                    {
                        bounds.Encapsulate(l);
                    }
                }
            }
            return any;
        }

        private void TryUpgradeVisual(Aircraft ac)
        {
            RigState st;
            if (!_rigs.TryGetValue(ac.GetInstanceID(), out st) || st.rig == null) return;
            if (!ShowVisual.Value || !StockModel.Value || st.stockOk) return;
            if (Time.time - st.lastStockTry < 2f) return;
            st.lastStockTry = Time.time;
            Transform hook = st.rig.transform.Find("hook");
            if (hook == null) return;
            if (!TryBuildStockVisual(hook, st.rear, st.len)) return;
            Transform cyl = hook.Find("hookVisual");
            if (cyl != null) UnityEngine.Object.Destroy(cyl.gameObject);
            st.stockOk = true;
            Logger.LogInfo("[Su30Hook] stock tail hook model cloned onto the Su-30.");
        }

        // Clones the "hook" object of an aircraft that already has a vanilla TailHook. That object
        // carries the whole hook mesh (bar + tip) in the ship's own art style, so the Su-30 gets a
        // model that matches the rest of the game instead of a cylinder.
        private static GameObject _tmplPrefab;
        private static Transform _tmplHook;
        private static Transform _tmplHookEnd;
        private static bool _tmplSearched;
        private static bool _tmplWarned;

        // The game ships no "tail hook" asset on its own, but the encyclopedia does load a batch
        // of standalone tail hook UnitDefinitions contributed by the mods installed here
        // (NIMROD1_tailhook, GA25X_tailhook, FD32_tailhook, M2K_HOOK, ...). Those prefabs are just
        // the hook mesh, so they make an ideal donor for the Su-30.
        private static void TryFindHookTemplate()
        {
            if (_tmplSearched) return;
            _tmplSearched = true;
            string filter = Normalize(TemplateKey.Value);
            UnitDefinition[] defs = Resources.FindObjectsOfTypeAll<UnitDefinition>();
            int seen = 0;
            string bestKey;
            _tmplPrefab = PickDefinitionTemplate(defs, filter, ref seen, out bestKey);
            if (_tmplPrefab == null && filter.Length > 0)
            {
                Plugin.Instance.Logger.LogInfo("[Su30Hook] no hook template matched '" + filter + "'; falling back to any loaded hook.");
                _tmplPrefab = PickDefinitionTemplate(defs, "", ref seen, out bestKey);
            }
            if (_tmplPrefab == null)
            {
                _tmplPrefab = PickGameObjectTemplate(filter, out bestKey);
                if (_tmplPrefab == null && filter.Length > 0) _tmplPrefab = PickGameObjectTemplate("", out bestKey);
            }
            if (_tmplPrefab == null)
            {
                // Maybe the hook content has not finished loading yet: allow a later retry.
                _tmplSearched = false;
                if (!_tmplWarned)
                {
                    _tmplWarned = true;
                    Plugin.Instance.Logger.LogInfo("[Su30Hook] no tail hook definition found (defs=" + seen + "); using scene donor.");
                }
                return;
            }
            TailHook th = _tmplPrefab.GetComponentInChildren<TailHook>(true);
            if (th != null && th.hookEnd != null)
            {
                _tmplHook = GetField<Transform>(th, "hook");
                _tmplHookEnd = th.hookEnd;
            }
            Plugin.Instance.Logger.LogInfo("[Su30Hook] hook template '" + bestKey + "' prefab='" + _tmplPrefab.name
                + "' tailhookComponent=" + (th != null) + " filter='" + Normalize(TemplateKey.Value) + "' (defs=" + seen + ").");
        }

        private static GameObject PickDefinitionTemplate(UnitDefinition[] defs, string filter, ref int seen, out string bestKey)
        {
            GameObject best = null;
            bestKey = null;
            string bestName = null;
            int bestScore = -1;
            for (int i = 0; i < defs.Length; i++)
            {
                UnitDefinition d = defs[i];
                if (d == null || d.unitPrefab == null) continue;
                seen++;
                string key = Normalize(d.unitName + " " + d.jsonKey);
                if (!key.Contains("tailhook") && !key.Contains("hook")) continue;
                if (filter.Length > 0 && !key.Contains(filter)) continue;
                int score = 1;
                if (key.Contains("nimrod") || key.Contains("ga25x") || key.Contains("fd32")) score = 3;
                if (key.Contains("kr67") || key.Contains("ifrit") || key.Contains("m2k")) score = 4;
                bool better = score > bestScore
                    || (score == bestScore && (bestName == null || string.CompareOrdinal(d.unitName, bestName) < 0));
                if (!better) continue;
                bestScore = score;
                bestName = d.unitName;
                bestKey = d.unitName + " / " + d.jsonKey;
                best = d.unitPrefab;
            }
            return best;
        }

        private static GameObject PickGameObjectTemplate(string filter, out string bestKey)
        {
            GameObject best = null;
            bestKey = null;
            string bestName = null;
            int bestScore = -1;
            GameObject[] gos = Resources.FindObjectsOfTypeAll<GameObject>();
            for (int i = 0; i < gos.Length; i++)
            {
                GameObject g = gos[i];
                if (g == null) continue;
                string n = Normalize(g.name);
                if (!n.Contains("tailhook") && !n.Contains("tail_hook")) continue;
                if (filter.Length > 0 && !n.Contains(filter)) continue;
                if (g.GetComponentsInChildren<Renderer>(true).Length == 0) continue;
                int sc = n.Contains("nimrod") || n.Contains("ga25x") || n.Contains("fd32") ? 3 : 1;
                bool better = sc > bestScore
                    || (sc == bestScore && (bestName == null || string.CompareOrdinal(g.name, bestName) < 0));
                if (!better) continue;
                bestScore = sc;
                bestName = g.name;
                bestKey = g.name;
                best = g;
            }
            return best;
        }

        private static bool TryBuildStockVisual(Transform hook, float rear, float len)
        {
            TryFindHookTemplate();
            if (_tmplPrefab != null && CloneTemplate(hook, len)) return true;

            string filter = Normalize(DonorFilter.Value);
            TailHook[] all = UnityEngine.Object.FindObjectsOfType<TailHook>();
            for (int i = 0; i < all.Length; i++)
            {
                TailHook donor = all[i];
                if (donor == null || donor.hookEnd == null) continue;
                Transform donorHook = GetField<Transform>(donor, "hook");
                if (donorHook == null) continue;
                if (donor.transform.IsChildOf(hook.root)) continue;
                Aircraft dac = donor.GetComponentInParent<Aircraft>();
                if (dac == null) continue;
                if (filter.Length > 0)
                {
                    string key = Normalize(dac.unitName + " " + (dac.definition != null ? dac.definition.jsonKey : ""));
                    if (!key.Contains(filter)) continue;
                }
                if (CloneHook(donorHook, donor.hookEnd, hook, len)) return true;
            }
            return false;
        }

        private static bool CloneTemplate(Transform parent, float len)
        {
            GameObject src = _tmplHook != null ? _tmplHook.gameObject : _tmplPrefab;
            if (src == null) return false;
            float dlen = 0f;
            if (_tmplHook != null && _tmplHookEnd != null)
                dlen = Vector3.Distance(_tmplHook.position, _tmplHookEnd.position);
            if (dlen < 0.2f)
            {
                Renderer[] rs = src.GetComponentsInChildren<Renderer>(true);
                if (rs.Length == 0) return false;
                Bounds b = rs[0].bounds;
                for (int i = 1; i < rs.Length; i++) b.Encapsulate(rs[i].bounds);
                dlen = Mathf.Max(b.size.x, Mathf.Max(b.size.y, b.size.z));
            }
            GameObject clone = UnityEngine.Object.Instantiate(src);
            clone.name = "hookStockVisual";
            StripClone(clone);
            clone.transform.SetParent(parent, false);
            clone.transform.localPosition = Vector3.zero;
            clone.transform.localRotation = Quaternion.identity;
            clone.transform.localScale = Vector3.one * (len / Mathf.Max(0.2f, dlen));
            Plugin.Instance.Logger.LogInfo("[Su30Hook] stock hook model cloned ('" + _tmplPrefab.name + "', sourceLen=" + dlen.ToString("F2") + ").");
            return true;
        }

        private static bool CloneHook(Transform srcHook, Transform srcEnd, Transform parent, float len)
        {
            if (srcHook == null || srcEnd == null) return false;
            if (srcHook.GetComponentsInChildren<Renderer>(true).Length == 0) return false;
            float dlen = Vector3.Distance(srcHook.position, srcEnd.position);
            if (dlen < 0.2f) dlen = len;

            GameObject clone = UnityEngine.Object.Instantiate(srcHook.gameObject);
            clone.name = "hookStockVisual";
            StripClone(clone);
            clone.transform.SetParent(parent, false);
            clone.transform.localPosition = Vector3.zero;
            clone.transform.localRotation = Quaternion.identity;
            clone.transform.localScale = Vector3.one * (len / dlen);
            Plugin.Instance.Logger.LogInfo("[Su30Hook] stock hook model cloned (scene donor, sourceLen=" + dlen.ToString("F2") + ").");
            return true;
        }

        private static void StripClone(GameObject clone)
        {
            Component[] comps = clone.GetComponentsInChildren<Component>(true);
            for (int i = 0; i < comps.Length; i++)
            {
                Component c = comps[i];
                if (c == null) continue;
                if (c is Transform || c is Renderer || c is MeshFilter) continue;
                UnityEngine.Object.Destroy(c);
            }
        }

        private static void BuildVisual(Transform hook, float rear, float len, Aircraft ac)
        {
            GameObject vis = GameObject.CreatePrimitive(PrimitiveType.Cylinder);
            Collider col = vis.GetComponent<Collider>();
            if (col != null) UnityEngine.Object.Destroy(col);
            vis.name = "hookVisual";
            vis.transform.SetParent(hook, false);
            vis.transform.localPosition = new Vector3(0f, 0f, rear * len * 0.5f);
            vis.transform.localRotation = Quaternion.Euler(rear > 0f ? 90f : -90f, 0f, 0f);
            vis.transform.localScale = new Vector3(0.24f, len * 0.5f, 0.24f);
            Renderer r = vis.GetComponent<Renderer>();
            // Use a material that already exists in the scene: the default cylinder shader can be
            // stripped from the build, which renders the hook in magenta.
            Material src = FindAnyMaterial(ac != null ? ac.transform : null);
            if (r != null && src != null) r.sharedMaterial = new Material(src);
            if (r != null && src == null) r.enabled = false;
        }

        private static Material FindAnyMaterial(Transform root)
        {
            if (root == null) return null;
            Renderer[] rs = root.GetComponentsInChildren<Renderer>(true);
            for (int i = 0; i < rs.Length; i++)
            {
                Renderer r = rs[i];
                if (r == null || r.sharedMaterial == null) continue;
                return r.sharedMaterial;
            }
            return null;
        }

        internal static void SetField(object o, string name, object value)
        {
            if (o == null) return;
            Type t = o.GetType();
            while (t != null)
            {
                FieldInfo f = t.GetField(name, BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public);
                if (f != null)
                {
                    f.SetValue(o, value);
                    return;
                }
                t = t.BaseType;
            }
        }
    }
}
