// Dorfromantik Hint — BepInEx 5 (Mono) plugin. v1.1
// In-game only: no web server, no HTTP, no files, no service.
//   * bottom-left: a digit = the maximum number of contact edges the current tile can give
//     (best valid placement over the whole frontier: our strict rule ∩ the game's TileFitter mask)
//   * mouse BACK button or G: toggle the top-9 cell markers on/off
//   * hold H: show the top-9 markers while held (old press-and-hold behavior)
//   * J: toggle all computation off/on (no CPU spent while off)
//   * markers: the top 9 cells (distinct coordinates, best rotation per cell) where the current
//     tile can be placed, drawn as digits 1..9 right over the map
// Scoring / matching rules (v1.4):
//   base per closed contact (from the edge on the map + the tile edge closing it):
//     river (water edge of a non-lake tile) = 6, rail = 8, lake (water edge of a LakeShore tile) = 1
//     (like meadow), meadow/water = 1, meadow = 1, forest/field/village = 1.5,
//     station edge [4,3]: closed by rail 6, by water 5, by meadow 1.5 (station-station 6);
//   exponential growth by the number of closed contacts: x1, x1.1, x1.2, x1.65, x4, x12 (n=1..6).
// Compiled with .NET Framework csc.exe (C# 5) — keep syntax C# 5 compatible.

using System;
using System.Collections.Generic;
using System.Reflection;
using System.Text;
using BepInEx;
using BepInEx.Configuration;
using BepInEx.Logging;
using Dorfromantik;
using UnityEngine;

namespace DorfromantikHint
{
    [BepInPlugin(GUID, "Dorfromantik Hint", "1.5.0")]
    public class HintPlugin : BaseUnityPlugin
    {
        public const string GUID = "hermes.dorfromantik.hint";
        private const int MAX_MARKERS = 9;

        private ConfigEntry<bool> showMaxCfg;
        private ConfigEntry<bool> showTop1Cfg;
        private ConfigEntry<int> maxFontCfg;
        private ConfigEntry<int> markerFontCfg;
        private ConfigEntry<float> zoomOutMultCfg;
        private ConfigEntry<bool> logTopCfg;
        private ConfigEntry<bool> verifySimCfg;
        private bool loggedSegTypes;

        // ---------------------------------------------------------------- constants
        private const int GROUP_MEADOW = 1 << 5;
        private static readonly double[] CloseMult = { 0.0, 1.0, 1.1, 1.2, 1.65, 4.0, 12.0 };
        private static readonly int[][] EvenDirs = { new[] { 0, 1 }, new[] { 1, 1 }, new[] { 1, 0 }, new[] { 0, -1 }, new[] { -1, 0 }, new[] { -1, 1 } };
        private static readonly int[][] OddDirs = { new[] { 0, 1 }, new[] { 1, 0 }, new[] { 1, -1 }, new[] { 0, -1 }, new[] { -1, -1 }, new[] { -1, 0 } };

        // ---------------------------------------------------------------- state
        private World cachedWorld;
        private TilePlacer cachedPlacer;
        private TileSlotPreviewer cachedPreviewer;

        private readonly Dictionary<int, int[]> boardEdgeCache = new Dictionary<int, int[]>();

        // slot/board cache: valid for one (cur tile instance, placed count) pair; rotation changes reuse it
        private Dictionary<long, int[]> cachedBoard;
        private Dictionary<long, bool> cachedBoardLake;
        private List<int[]> cachedFrontier;
        private Dictionary<long, int> cachedSlotMasks;
        private int cacheCurId = -1, cacheCount = -1;
        private readonly Dictionary<int, bool> lakeCache = new Dictionary<int, bool>();

        private float tickTimer;
        private int lastCurId = -1, lastCurRot = -1, lastCount = -1;
        private float lastComputeTime = -10f;

        // runtime toggles (not persisted): V = whole overlay (V numbers + top-9 markers) on/off
        private bool calcDisabled;
        private bool zPressed;
        private bool vTogglePressed;
        private bool cycleMarkers;
        private int markerNext;
        private bool forceCompute;

        // Z prediction: how many tiles until one fits the hovered cell; shown bottom-right.
        // Repeated Z cycles through the fitting tiles (hexagon with colored edges, bottom-left).
        private TileStack cachedStack;
        private TileGenerator cachedGen;
        private Transform simRoot;
        private bool zHasResult;
        private int zResult;
        private FastTile zShowTile;

        private sealed class ZMatch
        {
            public int pos;
            public FastTile ft;
        }
        private readonly List<ZMatch> zMatches = new List<ZMatch>();
        private int zMatchIdx = -1;
        private bool zScanValid;
        private long zScanKey;
        private int zScanCurId = -1, zScanCurRot = -1, zScanCount = -1;
        private FastSlot zSlot;
        private Tile zCurTile;
        private int zPreIndex;
        private int zNextSimPos = 3;
        private bool zSimDone;
        private FastDef zSimDef;
        private bool zSimDefReady;

        private readonly Dictionary<long, string> vExtra = new Dictionary<long, string>();
        private readonly Dictionary<long, string> zTempExtra = new Dictionary<long, string>();

        // V mode: prediction count on every open cell; the display is toggled by V only,
        // numbers are produced by Z/forward (current + neighbours) and Ctrl+Shift+Z (all open cells).
        private bool vMode;
        private bool vStale;
        private readonly Dictionary<long, int> vPredict = new Dictionary<long, int>();
        private HashSet<long> vPlaced = new HashSet<long>();
        private int lastVCurId = -1, lastVRot = -1, lastVCount = -1;
        // temporary Z result (hovered cell + neighbours); shown over V map and discarded on hover move
        private readonly Dictionary<long, int> zTempPredict = new Dictionary<long, int>();
        private bool zTempActive;
        private int zTempHoverX = int.MinValue, zTempHoverY = int.MinValue;

        private const int LIMIT_Z = 5000;
        private const int LIMIT_NEIGH = 2000;
        private const int LIMIT_ALL = 100;
        private const int LIMIT_PLACE = 100;
        // V mode: cells >= LIST_MIN_VALUE also list the next fitting tiles (comma-separated);
        // over-limit cells keep scanning past the limit and list the next fitting tiles too.
        // Z calculations (hovered cell / neighbours) use 0+ instead of 20+.
        private const int EXTRA_MAX = 4;
        private const int EXTRA_LIMIT = 2000;
        private const int LIST_MIN_VALUE = 0;

        private QuestManager cachedQuest;
        private TileGenConfiguration hybridCfg;
        private HashSet<SegmentType> hybridSet;
        private readonly Dictionary<int, FastTile> questFastCache = new Dictionary<int, FastTile>();

        // camera helpers
        private CameraMovement cachedCamMove;
        private float zoomTimer;

        private bool hasData;
        private int maxContacts;
        private readonly int[] topX = new int[MAX_MARKERS];
        private readonly int[] topY = new int[MAX_MARKERS];
        private readonly int[] topRot = new int[MAX_MARKERS];
        private readonly double[] topScore = new double[MAX_MARKERS];
        private int topCount;

        private sealed class Cand
        {
            public int x, y, rot, neigh, wr;
            public double score;
        }

        private void Awake()
        {
            showMaxCfg = Config.Bind<bool>("Hint", "ShowMaxContacts", true,
                "Show the digit (bottom-left) = max contact edges the current tile can give");
            showTop1Cfg = Config.Bind<bool>("Hint", "ShowTop1Always", false,
                "Also draw the best cell (#1) permanently, without holding the mouse back button");
            maxFontCfg = Config.Bind<int>("Hint", "FontSize", 34, "Font size of the bottom-left digit");
            markerFontCfg = Config.Bind<int>("Markers", "FontSize", 26, "Font size of the top-9 digits on the map");
            zoomOutMultCfg = Config.Bind<float>("Camera", "ZoomOutMultiplier", 4f,
                "How much farther the camera can zoom out vs. vanilla (4 = 4x; 1 = vanilla)");
            logTopCfg = Config.Bind<bool>("Debug", "LogTop", false,
                "Log the top-9 hint cells with contact breakdown after every recompute");
            verifySimCfg = Config.Bind<bool>("Debug", "VerifySim", false,
                "Compare fast prediction simulator with the real TileGenerator for the first 30 tiles (debug)");
            Logger.LogInfo("Dorfromantik Hint v1.5 loaded");
        }

        // ---------------------------------------------------------------- lookups
        private World GetWorld()
        {
            if (cachedWorld == null) cachedWorld = UnityEngine.Object.FindObjectOfType<World>();
            return cachedWorld;
        }
        private TilePlacer GetPlacer()
        {
            if (cachedPlacer == null) cachedPlacer = UnityEngine.Object.FindObjectOfType<TilePlacer>();
            return cachedPlacer;
        }
        private TileSlotPreviewer GetPreviewer()
        {
            if (cachedPreviewer == null) cachedPreviewer = UnityEngine.Object.FindObjectOfType<TileSlotPreviewer>();
            return cachedPreviewer;
        }

        private static bool InMainMenu()
        {
            try
            {
                MainMenuScreen[] screens = UnityEngine.Object.FindObjectsOfType<MainMenuScreen>();
                if (screens != null)
                {
                    for (int i = 0; i < screens.Length; i++)
                        if (screens[i] != null && screens[i].Visible) return true;
                }
            }
            catch (Exception) { }
            return false;
        }

        private void Clear()
        {
            hasData = false;
            topCount = 0;
            maxContacts = 0;
            zHasResult = false;
            vMode = false;
            vStale = false;
            vPredict.Clear();
            vExtra.Clear();
            vPlaced.Clear();
            lastVCurId = -1; lastVRot = -1; lastVCount = -1;
            zTempPredict.Clear();
            zTempExtra.Clear();
            zTempActive = false;
            zTempHoverX = int.MinValue; zTempHoverY = int.MinValue;
            ResetZScan();
            lastCurId = -1; lastCurRot = -1; lastCount = -1;
            cachedBoard = null; cachedBoardLake = null; cachedFrontier = null; cachedSlotMasks = null;
            cacheCurId = -1; cacheCount = -1;
        }

        // ---------------------------------------------------------------- Update: hotkeys + recompute when needed
        private void Update()
        {
            try { PollInput(); }
            catch (Exception) { }
            if (zPressed)
            {
                zPressed = false;
                if (!calcDisabled)
                {
                    try { PredictZ(); }
                    catch (Exception e) { Logger.LogError("Z predict failed: " + e); }
                }
            }
            // Z result is temporary: it disappears as soon as the tile preview moves to another cell
            if (zHasResult || zTempActive || zScanValid)
            {
                int hx, hy;
                if (!HoveredCell(out hx, out hy) || hx != zTempHoverX || hy != zTempHoverY)
                {
                    zTempPredict.Clear();
                    zTempExtra.Clear();
                    zTempActive = false;
                    zHasResult = false;
                    ResetZScan();
                }
            }
            if (vTogglePressed)
            {
                vTogglePressed = false;
                if (!calcDisabled)
                {
                    try { ToggleVMode(); }
                    catch (Exception e) { Logger.LogError("V mode failed: " + e); }
                }
            }

            zoomTimer += Time.unscaledDeltaTime;
            if (zoomTimer >= 0.5f)
            {
                zoomTimer = 0f;
                try { ApplyZoomLimit(); }
                catch (Exception) { }
            }
            if (calcDisabled) return;
            tickTimer += Time.unscaledDeltaTime;
            if (tickTimer < 0.1f) return;
            tickTimer = 0f;
            try { Tick(); }
            catch (Exception e)
            {
                Clear();
                Logger.LogError("Hint tick failed: " + e);
            }
        }

        private void PollInput()
        {
            bool zDown = false, vDown = false;
            int jumpIdx = -1;
            UnityEngine.InputSystem.Mouse m = null;
            UnityEngine.InputSystem.Keyboard kb = null;
            try { m = UnityEngine.InputSystem.Mouse.current; } catch (Exception) { }
            try { kb = UnityEngine.InputSystem.Keyboard.current; } catch (Exception) { }

            if (m != null)
            {
                // mouse back (X1) cycles through the ranked marker cells 1..9;
                // mouse forward (X2) = same as Z (hovered-cell prediction)
                if (m.backButton.wasPressedThisFrame) cycleMarkers = true;
                if (m.forwardButton.wasPressedThisFrame) zDown = true;
            }
            else
            {
                try
                {
                    if (Input.GetMouseButtonDown(3)) cycleMarkers = true;
                    if (Input.GetMouseButtonDown(4)) zDown = true;
                }
                catch (Exception) { }
            }

            if (kb != null)
            {
                if (kb.zKey.wasPressedThisFrame) zDown = true;
                if (kb.vKey.wasPressedThisFrame) vDown = true;
                if (kb.digit1Key.wasPressedThisFrame || kb.numpad1Key.wasPressedThisFrame) jumpIdx = 0;
                else if (kb.digit2Key.wasPressedThisFrame || kb.numpad2Key.wasPressedThisFrame) jumpIdx = 1;
                else if (kb.digit3Key.wasPressedThisFrame || kb.numpad3Key.wasPressedThisFrame) jumpIdx = 2;
                else if (kb.digit4Key.wasPressedThisFrame || kb.numpad4Key.wasPressedThisFrame) jumpIdx = 3;
                else if (kb.digit5Key.wasPressedThisFrame || kb.numpad5Key.wasPressedThisFrame) jumpIdx = 4;
                else if (kb.digit6Key.wasPressedThisFrame || kb.numpad6Key.wasPressedThisFrame) jumpIdx = 5;
                else if (kb.digit7Key.wasPressedThisFrame || kb.numpad7Key.wasPressedThisFrame) jumpIdx = 6;
                else if (kb.digit8Key.wasPressedThisFrame || kb.numpad8Key.wasPressedThisFrame) jumpIdx = 7;
                else if (kb.digit9Key.wasPressedThisFrame || kb.numpad9Key.wasPressedThisFrame) jumpIdx = 8;
            }
            else
            {
                try
                {
                    if (Input.GetKeyDown(KeyCode.Z)) zDown = true;
                    if (Input.GetKeyDown(KeyCode.V)) vDown = true;
                    for (int i = 0; i < 9 && jumpIdx < 0; i++)
                    {
                        if (Input.GetKeyDown(KeyCode.Alpha1 + i) || Input.GetKeyDown(KeyCode.Keypad1 + i)) jumpIdx = i;
                    }
                }
                catch (Exception) { }
            }

            if (jumpIdx >= 0) JumpToMarker(jumpIdx);
            if (zDown) zPressed = true;
            if (vDown) vTogglePressed = true;
            if (cycleMarkers) { cycleMarkers = false; CycleMarkers(); }
        }

        // ---------------------------------------------------------------- Z: hovered-cell prediction
        private TileStack GetTileStack()
        {
            if (cachedStack == null) cachedStack = UnityEngine.Object.FindObjectOfType<TileStack>();
            return cachedStack;
        }

        private TileGenerator GetTileGenerator()
        {
            if (cachedGen != null) return cachedGen;
            TilePlacer placer = GetPlacer();
            if (placer != null)
            {
                try
                {
                    FieldInfo f = typeof(TilePlacer).GetField("tileGenerator", BindingFlags.Instance | BindingFlags.NonPublic);
                    if (f != null) cachedGen = f.GetValue(placer) as TileGenerator;
                }
                catch (Exception) { }
            }
            if (cachedGen == null)
            {
                try
                {
                    TileGenerator[] all = Resources.FindObjectsOfTypeAll<TileGenerator>();
                    if (all != null && all.Length > 0) cachedGen = all[0];
                }
                catch (Exception) { }
            }
            return cachedGen;
        }

        // grid cell under the mouse cursor (any cell, not only valid placement slots)
        private bool HoveredCell(out int gx, out int gy)
        {
            gx = 0; gy = 0;
            Camera cam = GetCamera();
            if (cam == null) return false;
            Vector2 mp = new Vector2(Screen.width * 0.5f, Screen.height * 0.5f);
            try
            {
                UnityEngine.InputSystem.Mouse m = UnityEngine.InputSystem.Mouse.current;
                if (m != null) mp = m.position.ReadValue();
                else { Vector3 p = Input.mousePosition; mp = new Vector2(p.x, p.y); }
            }
            catch (Exception) { return false; }
            Ray ray = cam.ScreenPointToRay(new Vector3(mp.x, mp.y, 0f));
            if (ray.direction.y >= -1e-5f) return false;
            float t = -ray.origin.y / ray.direction.y;
            if (t <= 0f) return false;
            Vector3 hit = ray.origin + ray.direction * t;
            Vector2Int gp = GridCalculator.WorldToGridPos(hit);
            gx = gp.x; gy = gp.y;
            return true;
        }

        // A tile "fits" a cell if every contacting edge matches strictly (EdgeMatchMask, same as the
        // top-9 markers) AND the game's TileFitter constraining rules allow some rotation there.
        private sealed class FastTile
        {
            public int[] any = new int[6]; // group-id bitmask per edge (meadow fallback for empty edges)
            public int[] cnh = new int[6]; // constraining non-hybrid group ids per edge (TileFitter input)
        }

        private sealed class FastSlot
        {
            public TileSlot slot;
            public long key;
            public int x, y;
            public int[] nbAny = new int[6];
            public int[] nbCnh = new int[6];
            public int[] nbStrict = new int[6];
            public bool[] hasNb = new bool[6];
        }

        private sealed class SegEntry
        {
            public GroupType groupType;
            public SegmentType segType;
            public int rot;
            public List<int> occ;
        }

        private sealed class FastDef
        {
            public int g, q;
            public int seed, step;
            public TileGenConfiguration cfg;
            public QuestSystemConfiguration qcfg;
            public float questProb;
            public HashSet<SegmentType> hybridTypes;
        }

        private static void EdgeMasksOfTile(Tile t, int worldDir, out int any, out int cnh)
        {
            any = 0; cnh = 0;
            try
            {
                List<GroupType> all = t.GetEdgeTypes(worldDir, Space.World, TileEdgeType.Any);
                if (all != null)
                {
                    for (int i = 0; i < all.Count; i++)
                    {
                        GroupType g = all[i];
                        if (g != null) any |= 1 << (int)g.id;
                    }
                }
                List<GroupType> nh = t.GetEdgeTypes(worldDir, Space.World, TileEdgeType.NonHybrid);
                if (nh != null)
                {
                    for (int i = 0; i < nh.Count; i++)
                    {
                        GroupType g = nh[i];
                        if (g != null && g.constraining) cnh |= 1 << (int)g.id;
                    }
                }
            }
            catch (Exception) { }
        }

        private FastTile FastTileFromExisting(Tile t)
        {
            FastTile ft = new FastTile();
            try
            {
                int R = t.RotationIndex;
                int[] wa = new int[6], wc = new int[6];
                List<ElementGroupSegment> segs = t.AllElementGroupSegments;
                if (segs != null)
                {
                    for (int i = 0; i < segs.Count; i++)
                    {
                        ElementGroupSegment seg = segs[i];
                        if (seg == null || seg.GroupType == null || seg.SegmentType == null) continue;
                        List<int> edges = null;
                        try { edges = seg.GetEdges(Space.World); }
                        catch (Exception) { edges = null; }
                        if (edges == null) continue;
                        int bit = 1 << (int)seg.GroupType.id;
                        bool hyb = false;
                        try { hyb = seg.GetComponent<HybridSegment>() != null; }
                        catch (Exception) { hyb = false; }
                        bool cons = !hyb && seg.GroupType.constraining;
                        for (int j = 0; j < edges.Count; j++)
                        {
                            int e = edges[j];
                            if (e < 0 || e >= 6) continue;
                            wa[e] |= bit;
                            if (cons) wc[e] |= bit;
                        }
                    }
                }
                for (int l = 0; l < 6; l++)
                {
                    ft.any[l] = wa[(l + R) % 6];
                    ft.cnh[l] = wc[(l + R) % 6];
                }
                for (int l = 0; l < 6; l++) if (ft.any[l] == 0) ft.any[l] = GROUP_MEADOW;
            }
            catch (Exception)
            {
                for (int l = 0; l < 6; l++) ft.any[l] = GROUP_MEADOW;
            }
            return ft;
        }

        private FastSlot BuildFastSlot(TileSlot slot)
        {
            FastSlot fs = new FastSlot();
            fs.slot = slot;
            Vector2Int gp = slot.GridPos;
            fs.x = gp.x; fs.y = gp.y; fs.key = CellKey(gp.x, gp.y);
            for (int i = 0; i < 6; i++)
            {
                Tile nb = slot.NeighborTiles[i];
                if (nb == null) continue;
                fs.hasNb[i] = true;
                int[] nbm = BoardEdges(nb);
                fs.nbStrict[i] = nbm[(i + 3) % 6];
                int any, cnh;
                EdgeMasksOfTile(nb, (i + 3) % 6, out any, out cnh);
                fs.nbAny[i] = any;
                fs.nbCnh[i] = cnh;
            }
            return fs;
        }

        // Neighbour cell evaluated as if the tile in hand was already placed on the hovered cell
        // (dirHoverToCell = direction index from the hovered cell to this neighbour cell).
        private FastSlot WithHoverPlaced(FastSlot orig, Tile cur, int dirHoverToCell)
        {
            FastSlot fs = new FastSlot();
            fs.slot = orig.slot; fs.key = orig.key; fs.x = orig.x; fs.y = orig.y;
            Array.Copy(orig.nbAny, fs.nbAny, 6);
            Array.Copy(orig.nbCnh, fs.nbCnh, 6);
            Array.Copy(orig.nbStrict, fs.nbStrict, 6);
            Array.Copy(orig.hasNb, fs.hasNb, 6);
            int back = (dirHoverToCell + 3) % 6;
            fs.hasNb[back] = true;
            int[] ce = EdgeMasks(cur);
            fs.nbStrict[back] = ce[dirHoverToCell];
            int any, cnh;
            EdgeMasksOfTile(cur, dirHoverToCell, out any, out cnh);
            fs.nbAny[back] = any;
            fs.nbCnh[back] = cnh;
            return fs;
        }

        private static bool FastFit(FastTile ft, FastSlot fs)
        {
            for (int r = 0; r < 6; r++)
            {
                bool ok = true, fitOk = true;
                int neigh = 0;
                for (int i = 0; i < 6; i++)
                {
                    if (!fs.hasNb[i]) continue;
                    neigh++;
                    int myIdx = (i - r + 6) % 6;
                    int myAny = ft.any[myIdx];
                    bool mw; int inter;
                    if (!EdgeMatchMask(myAny, fs.nbStrict[i], out mw, out inter)) { ok = false; break; }
                    if ((fs.nbCnh[i] & ~myAny) != 0) { fitOk = false; break; }
                    if ((ft.cnh[myIdx] & ~fs.nbAny[i]) != 0) { fitOk = false; break; }
                }
                if (ok && fitOk && neigh > 0) return true;
            }
            return false;
        }

        private QuestManager GetQuestManager()
        {
            if (cachedQuest != null) return cachedQuest;
            TileGenerator gen = GetTileGenerator();
            if (gen != null)
            {
                try
                {
                    FieldInfo f = typeof(TileGenerator).GetField("questManager", BindingFlags.Instance | BindingFlags.NonPublic);
                    if (f != null) cachedQuest = f.GetValue(gen) as QuestManager;
                }
                catch (Exception) { }
            }
            if (cachedQuest == null) cachedQuest = UnityEngine.Object.FindObjectOfType<QuestManager>();
            return cachedQuest;
        }

        private void AddHybridTypes(List<GroupTypeConfiguration> list)
        {
            if (list == null) return;
            for (int i = 0; i < list.Count; i++)
            {
                GroupTypeConfiguration g = list[i];
                if (g == null || g.groupType == null) continue;
                List<Dorfromantik.HybridSegmentVariant> vs = g.groupType.hybridSegmentVariants;
                if (vs == null) continue;
                for (int j = 0; j < vs.Count; j++)
                    if (vs[j] != null && vs[j].hybridType != null) hybridSet.Add(vs[j].hybridType);
            }
        }

        private HashSet<SegmentType> GetHybridSet(TileGenConfiguration cfg)
        {
            if (hybridSet != null && hybridCfg == cfg) return hybridSet;
            hybridCfg = cfg;
            hybridSet = new HashSet<SegmentType>();
            if (cfg != null)
            {
                AddHybridTypes(cfg.globalGroupTypeProbabilities);
                if (cfg.allTilePresets != null)
                {
                    for (int i = 0; i < cfg.allTilePresets.Count; i++)
                    {
                        TilePresetConfiguration p = cfg.allTilePresets[i];
                        if (p == null || p.segmentProbabilities == null) continue;
                        for (int j = 0; j < p.segmentProbabilities.Count; j++)
                        {
                            SegmentPresetInfo sp = p.segmentProbabilities[j];
                            if (sp != null) AddHybridTypes(sp.possibleTypes);
                        }
                    }
                }
            }
            return hybridSet;
        }

        private static bool SegmentsAdjacentFast(List<int> a, List<int> b)
        {
            if (a == null || b == null) return false;
            for (int i = 0; i < a.Count; i++)
            {
                for (int j = 0; j < b.Count; j++)
                {
                    int d = Mathf.Abs(a[i] - b[j]);
                    if (d == 1 || d == 5) return true;
                }
            }
            return false;
        }

        private static FastTile MeadowFast()
        {
            FastTile ft = new FastTile();
            for (int i = 0; i < 6; i++) ft.any[i] = GROUP_MEADOW;
            return ft;
        }

        private static FastTile BuildFastTile(List<SegEntry> segs, HashSet<SegmentType> hset)
        {
            FastTile ft = new FastTile();
            for (int i = 0; i < segs.Count; i++)
            {
                SegEntry se = segs[i];
                if (se.groupType == null || se.segType == null || se.segType.edges == null) continue;
                List<int> edges = GridCalculator.RotateDirections(se.segType.edges, se.rot);
                int bit = 1 << (int)se.groupType.id;
                bool hyb = hset != null && hset.Contains(se.segType);
                bool cons = !hyb && se.groupType.constraining;
                for (int j = 0; j < edges.Count; j++)
                {
                    int e = edges[j];
                    if (e < 0 || e >= 6) continue;
                    ft.any[e] |= bit;
                    if (cons) ft.cnh[e] |= bit;
                }
            }
            for (int i = 0; i < 6; i++) if (ft.any[i] == 0) ft.any[i] = GROUP_MEADOW;
            return ft;
        }

        // Mirrors TileGenerator.GenerateTile's placement branch (RNG call order included), without
        // instantiating tiles. Random state must be InitState(num) before calling.
        private FastTile GenerateNormalFast(TileGenConfiguration cfg, TileGenFilter filter, HashSet<SegmentType> hset)
        {
            if (cfg == null) return MeadowFast();
            List<TilePresetConfiguration> presets = null;
            try { presets = cfg.GetFilteredTilePresets(filter); }
            catch (Exception) { presets = null; }
            if (presets == null || presets.Count == 0) return MeadowFast();
            TilePresetConfiguration chosen = null;
            try { chosen = Randomizer.SelectWeightedRandom(presets); }
            catch (Exception) { chosen = null; }
            if (chosen == null) return MeadowFast();
            TilePreset comp = null;
            try { if (chosen.tilePreset != null) comp = chosen.tilePreset.GetComponent<TilePreset>(); }
            catch (Exception) { comp = null; }
            bool noSpaces = comp != null && comp.generateSegmentsWithoutSpaces;

            List<int> occupied = new List<int>();
            List<SegEntry> segs = new List<SegEntry>();
            if (chosen.segmentProbabilities != null)
            {
                for (int si = 0; si < chosen.segmentProbabilities.Count; si++)
                {
                    SegmentPresetInfo sp = chosen.segmentProbabilities[si];
                    if (sp == null || sp.segmentType == null || sp.segmentType.edges == null) continue;
                    SegmentType st = sp.segmentType;
                    List<int> rots = ElementGroupSegmentAdaptor.RotationsToFitOnTile(st.edges, occupied);
                    if (rots == null || rots.Count == 0) continue;
                    int rot = (noSpaces && occupied.Count > 0) ? rots[0] : rots[UnityEngine.Random.Range(0, rots.Count)];
                    List<int> occ = GridCalculator.RotateDirections(st.edges, rot);

                    List<GroupTypeConfiguration> options = new List<GroupTypeConfiguration>();
                    if (sp.possibleTypes != null)
                    {
                        for (int pi = 0; pi < sp.possibleTypes.Count; pi++)
                        {
                            GroupTypeConfiguration gc = sp.possibleTypes[pi];
                            if (gc != null && gc.probabilityInPercent != 0f) options.Add(gc);
                        }
                    }
                    for (int oi = 0; oi < segs.Count && options.Count > 0; oi++)
                    {
                        SegEntry other = segs[oi];
                        if (other.groupType == null) continue;
                        bool remove = other.groupType.constraining;
                        if (!remove) remove = SegmentsAdjacentFast(other.occ, occ);
                        if (!remove) continue;
                        for (int j = options.Count - 1; j >= 0; j--)
                            if (options[j].groupType == other.groupType) options.RemoveAt(j);
                    }
                    if (options.Count == 0) continue;
                    float total = 0f;
                    for (int oi = 0; oi < options.Count; oi++) total += options[oi].probabilityInPercent;
                    if (total <= 0.0001f) continue;
                    float roll = UnityEngine.Random.Range(0f, total);
                    GroupTypeConfiguration picked = null;
                    for (int oi = 0; oi < options.Count; oi++)
                    {
                        roll -= options[oi].probabilityInPercent;
                        if (roll <= 0.0001f) { picked = options[oi]; break; }
                    }
                    if (picked == null) picked = options[options.Count - 1];
                    GroupType gt = picked.groupType;
                    if (gt == null) continue;

                    Dorfromantik.HybridSegmentVariant hsv = null;
                    try { hsv = gt.HybridSegmentForSegmentType(st); }
                    catch (Exception) { hsv = null; }
                    float hybRoll = UnityEngine.Random.value;
                    SegmentType finalSt = st;
                    if (hsv != null && hsv.hybridType != null && hybRoll <= hsv.hybridProbability) finalSt = hsv.hybridType;

                    SegEntry se = new SegEntry();
                    se.groupType = gt;
                    se.segType = finalSt;
                    se.rot = rot;
                    se.occ = occ;
                    segs.Add(se);
                    occupied.AddRange(occ);
                }
            }
            try { Randomizer.RandomizeSeed(); }
            catch (Exception) { }
            return BuildFastTile(segs, hset);
        }

        private FastTile GetQuestFast(QuestTile prefab)
        {
            int id = prefab.GetInstanceID();
            FastTile ft;
            if (questFastCache.TryGetValue(id, out ft)) return ft;
            ft = new FastTile();
            try
            {
                ElementGroupSegment[] segs = prefab.GetComponentsInChildren<ElementGroupSegment>();
                if (segs != null)
                {
                    for (int i = 0; i < segs.Length; i++)
                    {
                        ElementGroupSegment seg = segs[i];
                        if (seg == null || seg.GroupType == null || seg.SegmentType == null || seg.SegmentType.edges == null) continue;
                        GroupType gt = seg.GroupType;
                        float ang = seg.transform.localRotation.eulerAngles.y;
                        int rot = Mathf.RoundToInt(((ang + 360f) % 360f) / 60f) % 6;
                        List<int> edges = GridCalculator.RotateDirections(seg.SegmentType.edges, rot);
                        bool hyb = seg.GetComponent<HybridSegment>() != null;
                        bool cons = !hyb && gt.constraining;
                        int bit = 1 << (int)gt.id;
                        for (int j = 0; j < edges.Count; j++)
                        {
                            int e = edges[j];
                            if (e < 0 || e >= 6) continue;
                            ft.any[e] |= bit;
                            if (cons) ft.cnh[e] |= bit;
                        }
                    }
                }
                for (int i = 0; i < 6; i++) if (ft.any[i] == 0) ft.any[i] = GROUP_MEADOW;
            }
            catch (Exception)
            {
                for (int i = 0; i < 6; i++) ft.any[i] = GROUP_MEADOW;
            }
            if (questFastCache.Count > 300) questFastCache.Clear();
            questFastCache[id] = ft;
            return ft;
        }

        private FastTile GenerateNextFast(ref int g, ref int q, FastDef def)
        {
            int num = def.seed + (g - q) * def.step;
            g++;
            TileGenFilter filter = (g <= 5) ? TileGenFilter.AtLeastTwoEmptyEdges : TileGenFilter.None;
            UnityEngine.Random.InitState(def.seed + g * def.step);
            float val = UnityEngine.Random.value;
            if (val <= def.questProb)
            {
                int qseed = def.seed + q * def.step;
                q++;
                if (def.qcfg != null)
                {
                    try
                    {
                        SessionQuestReward reward;
                        QuestTile prefab = def.qcfg.GetRandomQuestTile(out reward, filter, qseed);
                        if (prefab != null) return GetQuestFast(prefab);
                    }
                    catch (Exception) { }
                }
                return MeadowFast();
            }
            UnityEngine.Random.InitState(num);
            return GenerateNormalFast(def.cfg, filter, def.hybridTypes);
        }

        private static string FormatPrediction(int v)
        {
            if (v >= 0) return v.ToString();
            int lim = -v;
            if (lim >= 1000) return (lim / 1000) + "k+";
            return lim + "+";
        }

        // Counts for each slot: 0 = current tile fits, 1..2 = stack previews, 3+ = simulated queue,
        // -limit = not found within the limit. skipCurrent = current tile is assumed already placed.
        // extrasOut (optional): fitting positions to show as a list: for slots >= listMin the list
        // starts with the first fit and continues up to EXTRA_MAX; for over-limit slots it holds the
        // next fits past the limit; null when none / not requested.
        private int[] ComputeCounts(Tile cur, List<FastSlot> slots, int[] limits, bool skipCurrent, string tag,
            List<string> extrasOut = null, int listMin = LIST_MIN_VALUE)
        {
            int n = slots != null ? slots.Count : 0;
            int[] res = new int[n];
            for (int i = 0; i < n; i++) res[i] = -1;
            if (extrasOut != null)
            {
                extrasOut.Clear();
                for (int i = 0; i < n; i++) extrasOut.Add(null);
            }
            if (n == 0) return res;

            bool collectPre = extrasOut != null && listMin <= 2;
            List<int>[] pre = collectPre ? new List<int>[n] : null;

            if (!skipCurrent)
            {
                FastTile cft = FastTileFromExisting(cur);
                for (int i = 0; i < n; i++)
                {
                    if (limits[i] >= 0 && FastFit(cft, slots[i]))
                    {
                        res[i] = 0;
                        if (collectPre)
                        {
                            pre[i] = new List<int>();
                            pre[i].Add(0);
                        }
                    }
                }
            }
            TileStack stack = GetTileStack();
            if (stack != null)
            {
                for (int p = 1; p <= 2; p++)
                {
                    Tile t = null;
                    try { t = stack.GetStackedTile(p); }
                    catch (Exception) { t = null; }
                    if (t == null) continue;
                    FastTile pft = FastTileFromExisting(t);
                    for (int i = 0; i < n; i++)
                    {
                        if (!collectPre && res[i] >= 0) continue;
                        if (p <= limits[i] && FastFit(pft, slots[i]))
                        {
                            if (res[i] < 0) res[i] = p;
                            if (collectPre)
                            {
                                if (pre[i] == null) pre[i] = new List<int>();
                                if (!pre[i].Contains(p)) pre[i].Add(p);
                            }
                        }
                    }
                }
            }
            FastSimulate(slots, res, limits, tag, extrasOut, listMin, pre);
            return res;
        }

        private void FastSimulate(List<FastSlot> slots, int[] res, int[] limits, string tag,
            List<string> extrasOut, int listMin, List<int>[] preFits)
        {
            int n = slots.Count;
            int maxLimit = 0;
            for (int i = 0; i < n; i++)
            {
                if (limits[i] > maxLimit) maxLimit = limits[i];
            }
            bool collectExtra = extrasOut != null;
            List<int>[] ex = collectExtra ? new List<int>[n] : null;
            bool[] active = new bool[n];
            int pending = 0;

            if (collectExtra)
            {
                for (int i = 0; i < n; i++)
                {
                    if (preFits != null && preFits[i] != null) ex[i] = new List<int>(preFits[i]);
                    if (res[i] >= 0 && res[i] >= listMin)
                    {
                        if (ex[i] == null)
                        {
                            ex[i] = new List<int>();
                            ex[i].Add(res[i]);
                        }
                        if (ex[i].Count < EXTRA_MAX)
                        {
                            active[i] = true;
                            pending++;
                        }
                    }
                }
            }
            if (maxLimit >= 3)
            {
                for (int i = 0; i < n; i++)
                {
                    if (res[i] >= 0) continue;
                    if (limits[i] >= 3)
                    {
                        active[i] = true;
                        pending++;
                    }
                    else
                    {
                        res[i] = -limits[i];
                    }
                }
            }
            else
            {
                for (int i = 0; i < n; i++) if (res[i] < 0) res[i] = -limits[i];
            }

            float t0 = Time.realtimeSinceStartup;
            int steps = 0;
            if (pending > 0 && maxLimit >= 3)
            {
                TileGenerator gen = GetTileGenerator();
                if (gen != null)
                {
                    FastDef def = new FastDef();
                    bool defOk = true;
                    try
                    {
                        def.cfg = gen.Configuration;
                        def.seed = gen.TileGenerationSeed;
                        def.step = gen.TileGenerationStep;
                        def.g = gen.GeneratedTileCount;
                        def.q = gen.GeneratedQuestCount;
                    }
                    catch (Exception) { defOk = false; }
                    if (defOk)
                    {
                        QuestManager qm = GetQuestManager();
                        if (qm != null)
                        {
                            def.qcfg = qm.Configuration;
                            try { def.questProb = def.qcfg != null ? def.qcfg.QuestTileProbability(qm.ActiveQuestCount) : 0f; }
                            catch (Exception) { def.questProb = 0f; }
                        }
                        def.hybridTypes = GetHybridSet(def.cfg);

                        UnityEngine.Random.State rs = default(UnityEngine.Random.State);
                        bool rndOk = false;
                        try { rs = UnityEngine.Random.state; rndOk = true; }
                        catch (Exception) { }
                        int extraEnd = maxLimit + (collectExtra ? EXTRA_LIMIT : 0);
                        try
                        {
                            for (int pos = 3; pos <= extraEnd && pending > 0; pos++)
                            {
                                FastTile ft = GenerateNextFast(ref def.g, ref def.q, def);
                                steps++;
                                for (int k = 0; k < n; k++)
                                {
                                    if (!active[k]) continue;
                                    if (res[k] < 0 && pos <= limits[k])
                                    {
                                        if (FastFit(ft, slots[k]))
                                        {
                                            res[k] = pos;
                                            if (collectExtra && pos >= listMin)
                                            {
                                                if (ex[k] == null) ex[k] = new List<int>();
                                                if (!ex[k].Contains(pos)) ex[k].Add(pos);
                                                if (ex[k].Count >= EXTRA_MAX)
                                                {
                                                    active[k] = false;
                                                    pending--;
                                                }
                                            }
                                            else
                                            {
                                                active[k] = false;
                                                pending--;
                                            }
                                        }
                                    }
                                    else if (!collectExtra)
                                    {
                                        active[k] = false;
                                        pending--;
                                    }
                                    else
                                    {
                                        if (ex[k] == null) ex[k] = new List<int>();
                                        if (ex[k].Count < EXTRA_MAX && FastFit(ft, slots[k])) ex[k].Add(pos);
                                        if (ex[k].Count >= EXTRA_MAX || pos >= limits[k] + EXTRA_LIMIT)
                                        {
                                            active[k] = false;
                                            pending--;
                                        }
                                    }
                                }
                            }
                        }
                        catch (Exception e) { Logger.LogError(tag + " fast sim failed: " + e); }
                        finally
                        {
                            if (rndOk)
                            {
                                try { UnityEngine.Random.state = rs; }
                                catch (Exception) { }
                            }
                        }
                    }
                }
            }

            for (int k = 0; k < n; k++)
            {
                if (res[k] < 0) res[k] = -limits[k];
                if (collectExtra)
                {
                    bool want = res[k] < 0 || res[k] >= listMin;
                    if (want && ex[k] != null && ex[k].Count > 0)
                    {
                        StringBuilder sb = new StringBuilder();
                        for (int j = 0; j < ex[k].Count && j < EXTRA_MAX; j++)
                        {
                            if (j > 0) sb.Append(',');
                            sb.Append(ex[k][j]);
                        }
                        extrasOut[k] = sb.ToString();
                    }
                    else extrasOut[k] = null;
                }
            }
            int unresolved = 0;
            for (int k = 0; k < n; k++) if (res[k] < 0) unresolved++;
            Logger.LogInfo(tag + " fast: slots=" + n + " steps=" + steps + " unresolved=" + unresolved + " ms="
                + ((Time.realtimeSinceStartup - t0) * 1000f).ToString("0", System.Globalization.CultureInfo.InvariantCulture));
        }

        // Debug: compare fast simulator masks with the real TileGenerator for the first N tiles.
        private void VerifyFastSim()
        {
            if (!verifySimCfg.Value) return;
            TileGenerator gen = GetTileGenerator();
            if (gen == null) return;
            FastDef def = new FastDef();
            int g0, q0;
            try
            {
                def.cfg = gen.Configuration;
                def.seed = gen.TileGenerationSeed;
                def.step = gen.TileGenerationStep;
                def.g = g0 = gen.GeneratedTileCount;
                def.q = q0 = gen.GeneratedQuestCount;
            }
            catch (Exception) { return; }
            QuestManager qm = GetQuestManager();
            if (qm != null)
            {
                def.qcfg = qm.Configuration;
                try { def.questProb = def.qcfg != null ? def.qcfg.QuestTileProbability(qm.ActiveQuestCount) : 0f; }
                catch (Exception) { def.questProb = 0f; }
            }
            def.hybridTypes = GetHybridSet(def.cfg);
            int N = 30;
            FastTile[] fast = new FastTile[N];
            UnityEngine.Random.State rs = default(UnityEngine.Random.State);
            bool rndOk = false;
            try { rs = UnityEngine.Random.state; rndOk = true; }
            catch (Exception) { }
            try
            {
                for (int i = 0; i < N; i++) fast[i] = GenerateNextFast(ref def.g, ref def.q, def);
            }
            catch (Exception) { }
            int mism = 0;
            try
            {
                try { gen.SetGeneratedTileCount(g0, q0); }
                catch (Exception) { }
                for (int i = 0; i < N; i++)
                {
                    Tile baseTile = null;
                    Tile t = null;
                    try
                    {
                        baseTile = gen.GenerateBaseTile();
                        if (baseTile == null) break;
                        if (simRoot == null)
                        {
                            GameObject go = new GameObject("DorfromantikHint_Verify");
                            UnityEngine.Object.DontDestroyOnLoad(go);
                            go.transform.position = new Vector3(0f, -5000f, 0f);
                            simRoot = go.transform;
                        }
                        baseTile.transform.SetParent(simRoot, false);
                        baseTile.transform.localPosition = Vector3.zero;
                        t = gen.GenerateTile(baseTile);
                        if (t == null) break;
                        if (t != baseTile) UnityEngine.Object.Destroy(baseTile.gameObject);
                        FastTile real = FastTileFromExisting(t);
                        string fa = "", ra = "", fc = "", rc = "";
                        for (int e = 0; e < 6; e++)
                        {
                            fa += fast[i].any[e] + ","; ra += real.any[e] + ",";
                            fc += fast[i].cnh[e] + ","; rc += real.cnh[e] + ",";
                        }
                        if (fa != ra || fc != rc)
                        {
                            mism++;
                            Logger.LogWarning("VERIFY step " + i + " ANY fast=" + fa + " real=" + ra + " CNH fast=" + fc + " real=" + rc);
                        }
                    }
                    catch (Exception e) { Logger.LogWarning("VERIFY gen error step " + i + ": " + e.Message); }
                    if (t != null) UnityEngine.Object.Destroy(t.gameObject);
                    if (baseTile != null && t == baseTile) { }
                }
            }
            finally
            {
                try { gen.SetGeneratedTileCount(g0, q0); }
                catch (Exception) { }
                if (rndOk)
                {
                    try { UnityEngine.Random.state = rs; }
                    catch (Exception) { }
                }
            }
            Logger.LogInfo("VERIFY fast sim: N=" + N + " mismatches=" + mism);
        }

        private void ResetZScan()
        {
            zMatches.Clear();
            zMatchIdx = -1;
            zScanValid = false;
            zScanKey = 0;
            zScanCurId = -1; zScanCurRot = -1; zScanCount = -1;
            zSlot = null;
            zCurTile = null;
            zPreIndex = 0;
            zNextSimPos = 3;
            zSimDone = false;
            zSimDef = null;
            zSimDefReady = false;
            zShowTile = null;
        }

        private void BeginZScan(World world, Tile cur, long key, FastSlot fs)
        {
            ResetZScan();
            zSlot = fs;
            zScanKey = key;
            zCurTile = cur;
            zScanCurId = cur.GetInstanceID();
            zScanCurRot = cur.RotationIndex;
            zScanCount = world.TotalTileCount;
            zScanValid = true;
        }

        private bool InitZSimDef()
        {
            if (zSimDefReady) return zSimDef != null;
            zSimDefReady = true;
            TileGenerator gen = GetTileGenerator();
            if (gen == null) return false;
            FastDef def = new FastDef();
            try
            {
                def.cfg = gen.Configuration;
                def.seed = gen.TileGenerationSeed;
                def.step = gen.TileGenerationStep;
                def.g = gen.GeneratedTileCount;
                def.q = gen.GeneratedQuestCount;
            }
            catch (Exception) { return false; }
            QuestManager qm = GetQuestManager();
            if (qm != null)
            {
                def.qcfg = qm.Configuration;
                try { def.questProb = def.qcfg != null ? def.qcfg.QuestTileProbability(qm.ActiveQuestCount) : 0f; }
                catch (Exception) { def.questProb = 0f; }
            }
            def.hybridTypes = GetHybridSet(def.cfg);
            zSimDef = def;
            return true;
        }

        // Lazily finds the next fitting tile for the hovered cell: current (0), stack (1..2),
        // then simulated queue positions 3..LIMIT_Z. Appends it to zMatches; false when exhausted.
        private bool ZAdvanceScan()
        {
            if (zSlot == null) return false;
            while (zPreIndex <= 2)
            {
                int p = zPreIndex++;
                Tile t = null;
                if (p == 0) t = zCurTile;
                else
                {
                    TileStack st = GetTileStack();
                    if (st != null)
                    {
                        try { t = st.GetStackedTile(p); }
                        catch (Exception) { t = null; }
                    }
                }
                if (t == null) continue;
                FastTile ft = FastTileFromExisting(t);
                if (FastFit(ft, zSlot))
                {
                    ZMatch m = new ZMatch();
                    m.pos = p; m.ft = ft;
                    zMatches.Add(m);
                    return true;
                }
            }
            if (zSimDone) return false;
            if (!InitZSimDef() || zSimDef == null) { zSimDone = true; return false; }
            UnityEngine.Random.State rs = default(UnityEngine.Random.State);
            bool rndOk = false;
            try { rs = UnityEngine.Random.state; rndOk = true; }
            catch (Exception) { }
            try
            {
                while (zNextSimPos <= LIMIT_Z)
                {
                    int pos = zNextSimPos++;
                    FastTile ft = GenerateNextFast(ref zSimDef.g, ref zSimDef.q, zSimDef);
                    if (FastFit(ft, zSlot))
                    {
                        ZMatch m = new ZMatch();
                        m.pos = pos; m.ft = ft;
                        zMatches.Add(m);
                        return true;
                    }
                }
            }
            catch (Exception e) { Logger.LogError("Z scan failed: " + e); }
            finally
            {
                if (rndOk)
                {
                    try { UnityEngine.Random.state = rs; }
                    catch (Exception) { }
                }
            }
            zSimDone = true;
            return false;
        }

        // V mode: over-limit Z hovered cell keeps scanning past LIMIT_Z for a few fitting tiles
        private string ZCollectExtras()
        {
            if (zSlot == null || !InitZSimDef() || zSimDef == null) return null;
            int pos = zNextSimPos > LIMIT_Z ? zNextSimPos : LIMIT_Z + 1;
            int end = LIMIT_Z + EXTRA_LIMIT;
            List<int> found = new List<int>();
            UnityEngine.Random.State rs = default(UnityEngine.Random.State);
            bool rndOk = false;
            try { rs = UnityEngine.Random.state; rndOk = true; }
            catch (Exception) { }
            try
            {
                while (pos <= end && found.Count < EXTRA_MAX)
                {
                    int p = pos++;
                    FastTile ft = GenerateNextFast(ref zSimDef.g, ref zSimDef.q, zSimDef);
                    if (FastFit(ft, zSlot)) found.Add(p);
                }
            }
            catch (Exception e) { Logger.LogError("Z extra scan failed: " + e); }
            finally
            {
                if (rndOk)
                {
                    try { UnityEngine.Random.state = rs; }
                    catch (Exception) { }
                }
            }
            zNextSimPos = pos;
            zSimDone = true;
            if (found.Count == 0) return null;
            StringBuilder sb = new StringBuilder();
            for (int i = 0; i < found.Count; i++)
            {
                if (i > 0) sb.Append(',');
                sb.Append(found[i]);
            }
            return sb.ToString();
        }

        private void PredictZ()
        {
            World world = GetWorld();
            TilePlacer placer = GetPlacer();
            TileSlotPreviewer previewer = GetPreviewer();
            if (world == null || placer == null || previewer == null) return;
            Tile cur = placer.CurrentTile;
            if (cur == null) return;
            int gx, gy;
            if (!HoveredCell(out gx, out gy)) return;
            TileSlot slot = previewer.GetTileSlot(new Vector2Int(gx, gy));
            if (slot == null) { Logger.LogInfo("Z: hovered (" + gx + "," + gy + ") has no tile slot"); return; }

            long key = CellKey(gx, gy);
            int curId = cur.GetInstanceID();
            int curRot = cur.RotationIndex;
            int count = world.TotalTileCount;
            bool newHover = !zScanValid || zScanKey != key
                || zScanCurId != curId || zScanCurRot != curRot || zScanCount != count;

            if (newHover)
            {
                try { VerifyFastSim(); }
                catch (Exception) { }

                FastSlot fs = BuildFastSlot(slot);
                BeginZScan(world, cur, key, fs);
                bool found = ZAdvanceScan();
                if (found)
                {
                    zMatchIdx = 0;
                    zResult = zMatches[0].pos;
                    zShowTile = zMatches[0].ft;
                }
                else
                {
                    zMatchIdx = -1;
                    zResult = -LIMIT_Z;
                    zShowTile = null;
                }
                zHasResult = true;
                zTempHoverX = gx;
                zTempHoverY = gy;
                Logger.LogInfo("Z: cell (" + gx + "," + gy + ") -> " + FormatPrediction(zResult));

                if (vMode)
                {
                    // hovered cell value is permanent (stored in the V map); only the neighbour
                    // predictions below stay temporary and are discarded when hover moves
                    zTempPredict.Clear();
                    zTempExtra.Clear();
                    vPredict[key] = zResult;
                    string ex = null;
                    if (zResult < 0)
                    {
                        ex = ZCollectExtras();
                    }
                    else if (zResult >= 0)
                    {
                        while (zMatches.Count < EXTRA_MAX && !zSimDone)
                        {
                            if (!ZAdvanceScan()) break;
                        }
                        StringBuilder lsb = new StringBuilder();
                        for (int mi = 0; mi < zMatches.Count && mi < EXTRA_MAX; mi++)
                        {
                            if (mi > 0) lsb.Append(',');
                            lsb.Append(zMatches[mi].pos);
                        }
                        if (lsb.Length > 0) ex = lsb.ToString();
                    }
                    if (!string.IsNullOrEmpty(ex)) vExtra[key] = ex;
                    else vExtra.Remove(key);
                    zTempActive = true;

                    List<FastSlot> nslots = new List<FastSlot>();
                    int[][] ds = DirsFor(gx);
                    for (int k = 0; k < 6; k++)
                    {
                        int nx = gx + ds[k][0], ny = gy + ds[k][1];
                        TileSlot ns = null;
                        try { ns = previewer.GetTileSlot(new Vector2Int(nx, ny)); }
                        catch (Exception) { ns = null; }
                        if (ns == null) continue;
                        FastSlot baseSlot = BuildFastSlot(ns);
                        FastSlot hyp = WithHoverPlaced(baseSlot, cur, k);
                        nslots.Add(hyp);
                    }
                    if (nslots.Count > 0)
                    {
                        int[] nl = new int[nslots.Count];
                        for (int i = 0; i < nl.Length; i++) nl[i] = LIMIT_NEIGH;
                        List<string> nextras = new List<string>();
                        int[] nr = ComputeCounts(cur, nslots, nl, true, "Z-neigh", nextras, 0);
                        for (int i = 0; i < nslots.Count; i++)
                        {
                            zTempPredict[nslots[i].key] = nr[i];
                            if (nextras[i] != null) zTempExtra[nslots[i].key] = nextras[i];
                            else zTempExtra.Remove(nslots[i].key);
                        }
                    }
                    Logger.LogInfo("Z: temp neighbours=" + nslots.Count);
                }
                return;
            }

            // repeated Z on the same cell: show the next fitting tile (wraps to the first)
            if (zMatches.Count == 0) return;
            if (zMatchIdx + 1 < zMatches.Count) zMatchIdx++;
            else if (ZAdvanceScan()) zMatchIdx++;
            else zMatchIdx = 0;
            ZMatch curMatch = zMatches[zMatchIdx];
            zResult = curMatch.pos;
            zShowTile = curMatch.ft;
            zHasResult = true;
            zTempHoverX = gx;
            zTempHoverY = gy;
            Logger.LogInfo("Z: next (" + zMatchIdx + "/" + zMatches.Count + ") cell (" + gx + "," + gy + ") -> " + zResult);
        }

        private void ComputeAllCells()
        {
            World world = GetWorld();
            TilePlacer placer = GetPlacer();
            TileSlotPreviewer previewer = GetPreviewer();
            if (world == null || placer == null || previewer == null) return;
            Tile cur = placer.CurrentTile;
            if (cur == null) return;
            List<TileSlot> all = previewer.AllTileSlots;
            List<FastSlot> slots = new List<FastSlot>();
            if (all != null)
            {
                for (int i = 0; i < all.Count; i++)
                {
                    if (all[i] == null) continue;
                    FastSlot fs = BuildFastSlot(all[i]);
                    // global calc must not overwrite an already known big value (>100 or over-limit)
                    int old;
                    if (vPredict.TryGetValue(fs.key, out old) && (old > LIMIT_ALL || old < 0)) continue;
                    slots.Add(fs);
                }
            }
            int[] limits = new int[slots.Count];
            for (int i = 0; i < limits.Length; i++) limits[i] = LIMIT_ALL;
            List<string> extras = new List<string>();
            int[] res = ComputeCounts(cur, slots, limits, false, "All", extras);
            for (int i = 0; i < slots.Count; i++)
            {
                long k = slots[i].key;
                vPredict[k] = res[i];
                if (extras[i] != null) vExtra[k] = extras[i];
                else vExtra.Remove(k);
            }
            vMode = true;
            vStale = false;
            RebuildVPlaced(world);
            lastVCurId = cur.GetInstanceID();
            lastVRot = cur.RotationIndex;
            lastVCount = world.TotalTileCount;
            Logger.LogInfo("All cells: computed=" + slots.Count);
        }

        // ---------------------------------------------------------------- V mode: display + incremental updates
        private static int KeyX(long key) { return (int)(key >> 32); }
        private static int KeyY(long key) { return (int)(key & 0xffffffffL); }

        private void RebuildVPlaced(World world)
        {
            vPlaced = new HashSet<long>();
            try
            {
                List<Tile> placed = world.GetAllPlacedTiles();
                if (placed != null)
                {
                    for (int i = 0; i < placed.Count; i++)
                    {
                        Tile t = placed[i];
                        if (t == null) continue;
                        Vector2Int gp = t.GridPos;
                        vPlaced.Add(CellKey(gp.x, gp.y));
                    }
                }
            }
            catch (Exception) { }
        }

        // V switches the overlay display ON and performs a one-time calculation of all open cells
        // (numbers stay visible until the cell is occupied or the counter goes below zero;
        // pressing V again does not hide them).
        private void ToggleVMode()
        {
            if (vMode)
            {
                vMode = false;
                vPredict.Clear();
                vExtra.Clear();
                vPlaced.Clear();
                zTempPredict.Clear();
                zTempExtra.Clear();
                zTempActive = false;
                ResetZScan();
                topCount = 0;
                markerNext = 0;
                forceCompute = true;
                Logger.LogInfo("V: display off");
                return;
            }
            vMode = true;
            forceCompute = true;
            World world = GetWorld();
            TilePlacer placer = GetPlacer();
            if (world != null && placer != null && placer.CurrentTile != null)
            {
                Tile cur = placer.CurrentTile;
                RebuildVPlaced(world);
                lastVCurId = cur.GetInstanceID();
                lastVRot = cur.RotationIndex;
                lastVCount = world.TotalTileCount;
                if (GetPreviewer() != null) ComputeAllCells();
            }
            Logger.LogInfo("V: display on, entries=" + vPredict.Count);
        }

        private void RecomputeVSlots(List<FastSlot> slots, Tile cur, int limit, string tag)
        {
            if (slots == null || slots.Count == 0) return;
            int[] limits = new int[slots.Count];
            for (int i = 0; i < limits.Length; i++) limits[i] = limit;
            List<string> extras = new List<string>();
            int[] res = ComputeCounts(cur, slots, limits, false, tag, extras);
            for (int i = 0; i < slots.Count; i++)
            {
                long k = slots[i].key;
                if (vPlaced.Contains(k)) { vPredict.Remove(k); vExtra.Remove(k); continue; }
                vPredict[k] = res[i];
                if (extras[i] != null) vExtra[k] = extras[i];
                else vExtra.Remove(k);
            }
        }

        private void ShiftVExtra(long k, int newVal)
        {
            string ex;
            if (!vExtra.TryGetValue(k, out ex)) return;
            if (newVal < LIST_MIN_VALUE) { vExtra.Remove(k); return; }
            string[] parts = ex.Split(',');
            StringBuilder sb = new StringBuilder();
            for (int i = 0; i < parts.Length; i++)
            {
                int n;
                if (!int.TryParse(parts[i], out n)) continue;
                n--;
                if (n <= 0) continue;
                if (sb.Length > 0) sb.Append(',');
                sb.Append(n);
            }
            if (sb.Length > 0) vExtra[k] = sb.ToString();
            else vExtra.Remove(k);
        }

        private void RecomputeVKeys(List<long> keys, World world, Tile cur, TileSlotPreviewer previewer, int limit)
        {
            if (keys == null || keys.Count == 0) return;
            List<FastSlot> slots = new List<FastSlot>();
            HashSet<long> seen = new HashSet<long>();
            for (int i = 0; i < keys.Count; i++)
            {
                long k = keys[i];
                if (vPlaced.Contains(k)) { vPredict.Remove(k); vExtra.Remove(k); continue; }
                int x = KeyX(k), y = KeyY(k);
                TileSlot slot = null;
                try { slot = previewer.GetTileSlot(new Vector2Int(x, y)); }
                catch (Exception) { slot = null; }
                if (slot == null) { vPredict.Remove(k); vExtra.Remove(k); continue; }
                if (seen.Add(k)) slots.Add(BuildFastSlot(slot));
            }
            RecomputeVSlots(slots, cur, limit, "V-recalc");
        }

        // Incremental update after the queue/board changed while V display is on:
        //  - placed tile: remove that cell, recompute its open neighbours and all zero-counter
        //    cells (needed tile placed elsewhere) up to LIMIT_PLACE; decrement positive counters;
        //  - discard/refill: decrement positive counters, recompute zero-counter cells;
        //  - rotation only: recompute zero-counter cells;
        //  - anything else (undo etc): clear stale numbers.
        private void UpdateVMode(World world, Tile cur, int curId, int curRot, int count)
        {
            if (!vMode) return;
            if (curId == lastVCurId && curRot == lastVRot && count == lastVCount) return;
            TileSlotPreviewer previewer = GetPreviewer();
            if (previewer == null) { vMode = false; return; }

            if (curId == lastVCurId && count == lastVCount)
            {
                lastVRot = curRot;
                List<long> zeros = new List<long>();
                foreach (KeyValuePair<long, int> kv in vPredict)
                    if (kv.Value == 0) zeros.Add(kv.Key);
                RecomputeVKeys(zeros, world, cur, previewer, LIMIT_PLACE);
                return;
            }

            if (count == lastVCount + 1)
            {
                List<Tile> placed = null;
                try { placed = world.GetAllPlacedTiles(); }
                catch (Exception) { placed = null; }
                HashSet<long> now = new HashSet<long>();
                List<long> added = new List<long>();
                if (placed != null)
                {
                    for (int i = 0; i < placed.Count; i++)
                    {
                        Tile t = placed[i];
                        if (t == null) continue;
                        Vector2Int gp = t.GridPos;
                        long k = CellKey(gp.x, gp.y);
                        now.Add(k);
                        if (!vPlaced.Contains(k)) added.Add(k);
                    }
                }
                vPlaced = now;
                if (added.Count == 1)
                {
                    long pk = added[0];
                    int px = KeyX(pk), py = KeyY(pk);
                    vPredict.Remove(pk);
                    vExtra.Remove(pk);

                    List<long> need = new List<long>();
                    List<long> keys = new List<long>(vPredict.Keys);
                    for (int i = 0; i < keys.Count; i++)
                    {
                        long k = keys[i];
                        int val = vPredict[k];
                        if (val == 0) need.Add(k);
                        else if (val > 0) { int nv = val - 1; vPredict[k] = nv; ShiftVExtra(k, nv); }
                    }
                    int[][] ds = DirsFor(px);
                    for (int i = 0; i < 6; i++)
                    {
                        int nx = px + ds[i][0], ny = py + ds[i][1];
                        long k = CellKey(nx, ny);
                        if (vPlaced.Contains(k)) continue;
                        TileSlot slot = null;
                        try { slot = previewer.GetTileSlot(new Vector2Int(nx, ny)); }
                        catch (Exception) { slot = null; }
                        if (slot != null && !need.Contains(k)) need.Add(k);
                    }
                    lastVCurId = curId; lastVRot = curRot; lastVCount = count;
                    RecomputeVKeys(need, world, cur, previewer, LIMIT_PLACE);
                    return;
                }
                RebuildVPlaced(world);
                lastVCurId = curId; lastVRot = curRot; lastVCount = count;
                return;
            }

            if (count == lastVCount && curId != lastVCurId)
            {
                List<long> need = new List<long>();
                List<long> keys = new List<long>(vPredict.Keys);
                for (int i = 0; i < keys.Count; i++)
                {
                    long k = keys[i];
                    int val = vPredict[k];
                    if (val == 0) need.Add(k);
                    else if (val > 0) { int nv = val - 1; vPredict[k] = nv; ShiftVExtra(k, nv); }
                }
                lastVCurId = curId; lastVRot = curRot; lastVCount = count;
                RecomputeVKeys(need, world, cur, previewer, LIMIT_PLACE);
                return;
            }

            // undo (board count -1): recompute the open cells around the removed tile
            if (count == lastVCount - 1)
            {
                List<Tile> placed = null;
                try { placed = world.GetAllPlacedTiles(); }
                catch (Exception) { placed = null; }
                HashSet<long> now = new HashSet<long>();
                if (placed != null)
                {
                    for (int i = 0; i < placed.Count; i++)
                    {
                        Tile t = placed[i];
                        if (t == null) continue;
                        Vector2Int gp = t.GridPos;
                        now.Add(CellKey(gp.x, gp.y));
                    }
                }
                List<long> removed = new List<long>();
                foreach (long k in vPlaced) if (!now.Contains(k)) removed.Add(k);
                vPlaced = now;
                List<long> need = new List<long>();
                for (int r = 0; r < removed.Count; r++)
                {
                    long pk = removed[r];
                    int px = KeyX(pk), py = KeyY(pk);
                    int[][] ds = DirsFor(px);
                    for (int i = 0; i < 6; i++)
                    {
                        long k = CellKey(px + ds[i][0], py + ds[i][1]);
                        if (vPlaced.Contains(k)) continue;
                        if (!need.Contains(k)) need.Add(k);
                    }
                    if (!vPlaced.Contains(pk) && !need.Contains(pk)) need.Add(pk);
                }
                lastVCurId = curId; lastVRot = curRot; lastVCount = count;
                RecomputeVKeys(need, world, cur, previewer, LIMIT_PLACE);
                return;
            }

            RebuildVPlaced(world);
            lastVCurId = curId; lastVRot = curRot; lastVCount = count;
        }

        // last (largest) number at the end of a cell's fitting-tile list = marker ranking key
        private static int LastFit(string ex)
        {
            if (string.IsNullOrEmpty(ex)) return 0;
            string[] parts = ex.Split(',');
            if (parts.Length == 0) return 0;
            int v;
            return int.TryParse(parts[parts.Length - 1], out v) ? v : 0;
        }

        // V-mode ranking: only cells that perfectly fit the tile in hand — the strict filter of
        // Compute() (all contacting edges match AND real TileFitter allows the rotation, same as before);
        // ordered by the last number of the cell's fitting-tile list descending
        // (11,50,70,110 beats 4,5,30,60 because 110 > 60). Cells not present in `cands` are ignored.
        private void BuildTopFromV(List<Cand> cands)
        {
            topCount = 0;
            if (!vMode || vPredict.Count == 0 || cands == null || cands.Count == 0) return;
            Dictionary<long, Cand> byCell = new Dictionary<long, Cand>();
            for (int i = 0; i < cands.Count; i++)
            {
                Cand c = cands[i];
                long k = CellKey(c.x, c.y);
                if (vPlaced.Contains(k)) continue;
                Cand prev;
                if (byCell.TryGetValue(k, out prev))
                {
                    if (c.score > prev.score) byCell[k] = c;
                    continue;
                }
                byCell[k] = c;
            }
            List<Cand> list = new List<Cand>(byCell.Count);
            foreach (KeyValuePair<long, Cand> kv in byCell)
            {
                long k = kv.Key;
                string ex;
                int key = 0;
                if (vExtra.TryGetValue(k, out ex)) key = LastFit(ex);
                Cand cd = new Cand();
                cd.x = kv.Value.x; cd.y = kv.Value.y;
                cd.score = key; cd.neigh = kv.Value.neigh;
                list.Add(cd);
            }
            list.Sort(delegate(Cand a, Cand b)
            {
                int cmp = b.score.CompareTo(a.score); if (cmp != 0) return cmp;
                cmp = a.neigh.CompareTo(b.neigh); if (cmp != 0) return cmp;
                cmp = a.y.CompareTo(b.y); if (cmp != 0) return cmp;
                return a.x.CompareTo(b.x);
            });
            int n = Math.Min(MAX_MARKERS, list.Count);
            for (int i = 0; i < n; i++)
            {
                topX[i] = list[i].x; topY[i] = list[i].y;
                topRot[i] = 0; topScore[i] = list[i].score;
            }
            topCount = n;
        }

        // mouse back button: jump to the next ranked place (1,2,3..9, then wrap to 1)
        private void CycleMarkers()
        {
            if (!vMode || !hasData || topCount <= 0) return;
            if (markerNext < 0 || markerNext >= topCount) markerNext = 0;
            JumpToMarker(markerNext);
            markerNext++;
            if (markerNext >= topCount) markerNext = 0;
        }

        // move the camera smoothly to marker #idx (keyboard 1..9), same API the game uses for slot selection
        private void JumpToMarker(int idx)
        {
            if (!hasData || idx < 0 || idx >= topCount) return;
            CameraMovement cm = cachedCamMove;
            if (cm == null)
            {
                cm = UnityEngine.Object.FindObjectOfType<CameraMovement>();
                cachedCamMove = cm;
            }
            if (cm == null) return;
            Vector3 target = GridCalculator.GridToWorldPos(new Vector2Int(topX[idx], topY[idx]));
            cm.MoveCameraTowardsPrecisePosition(target, 0.6f);
        }

        // raise the camera's zoom-out limit (SettingsRouter.MaxZoomOutDistance, vanilla -18)
        private void ApplyZoomLimit()
        {
            float mult = zoomOutMultCfg.Value;
            if (mult <= 1.001f) return;
            IngameUi ui = OverwritingSingleton<IngameUi>.Instance;
            if (ui == null) return;
            SettingsRouter sr = ui.settingsRouter;
            if (sr == null) return;
            int baseZoom = sr.defaultSettings != null ? sr.defaultSettings.maxZoomOutDistance : sr.MaxZoomOutDistance;
            if (baseZoom >= 0) baseZoom = -18;
            int want = Mathf.RoundToInt(baseZoom * mult);
            if (sr.MaxZoomOutDistance != want)
            {
                sr.SetMaxZoomOutDistance(want);
                Logger.LogInfo("Camera zoom-out limit: " + want + " (x" + mult + " of " + baseZoom + ")");
            }
        }

        private void Tick()
        {
            World world = GetWorld();
            TilePlacer placer = GetPlacer();
            if (world == null || placer == null) { Clear(); return; }
            Tile cur = placer.CurrentTile;
            if (cur == null) { Clear(); return; }
            if (InMainMenu()) { Clear(); return; }

            int curId = cur.GetInstanceID();
            int curRot = cur.RotationIndex;
            int count = world.TotalTileCount;
            // recompute only when the tile in hand / its rotation / the board changes (new tile arrives);
            // no periodic refresh. Retry slowly only if prerequisites were missing (hasData stays false).
            bool changed = curId != lastCurId || curRot != lastCurRot || count != lastCount || forceCompute;
            if (!changed && !hasData && Time.unscaledTime - lastComputeTime >= 1f) changed = true;
            if (!changed) return;
            forceCompute = false;

            // a tile was placed (or the board changed): the mouse-back cycle starts again from #1
            if (count != lastCount) markerNext = 0;
            lastCurId = curId; lastCurRot = curRot; lastCount = count;
            lastComputeTime = Time.unscaledTime;
            zHasResult = false;
            zTempPredict.Clear();
            zTempExtra.Clear();
            zTempActive = false;
            ResetZScan();
            if (vMode) UpdateVMode(world, cur, curId, curRot, count);
            else if (vPredict.Count > 0) vStale = true;
            Compute(world, cur);
        }

        // ---------------------------------------------------------------- advice computation
        private static long CellKey(int x, int y) { return ((long)x << 32) ^ (uint)y; }
        private static int[][] DirsFor(int x) { return (x % 2 == 0) ? EvenDirs : OddDirs; }

        // edges of a tile as group bitmasks in world directions; index 6 holds the tile's rotation
        private static int[] EdgeMasks(Tile t)
        {
            int[] m = new int[7];
            try
            {
                List<ElementGroupSegment> segs = t.AllElementGroupSegments;
                if (segs != null)
                {
                    for (int i = 0; i < segs.Count; i++)
                    {
                        ElementGroupSegment seg = segs[i];
                        if (seg == null || seg.GroupType == null || seg.SegmentType == null) continue;
                        List<int> wedges;
                        try { wedges = seg.GetEdges(Space.World); }
                        catch (Exception) { continue; }
                        if (wedges == null) continue;
                        int bit = 1 << (int)seg.GroupType.id;
                        for (int j = 0; j < wedges.Count; j++)
                        {
                            int e = wedges[j];
                            if (e >= 0 && e < 6) m[e] |= bit;
                        }
                    }
                }
            }
            catch (Exception) { }
            for (int i = 0; i < 6; i++) if (m[i] == 0) m[i] = GROUP_MEADOW;
            m[6] = t.RotationIndex;
            return m;
        }

        private int[] BoardEdges(Tile t)
        {
            int id = t.GetInstanceID();
            int[] m;
            if (boardEdgeCache.TryGetValue(id, out m) && m[6] == t.RotationIndex) return m;
            m = EdgeMasks(t);
            boardEdgeCache[id] = m;
            return m;
        }

        // bitmask version of edgeMatch: plain = exact equality; hybrid/station [4,3] matches meadow [5]
        // and any edge sharing a group; water <-> meadow is the "meadow/water" contact (meadowWater = true)
        private static bool EdgeMatchMask(int a, int b, out bool meadowWater, out int inter)
        {
            meadowWater = false;
            inter = 0;
            bool ah = (a & (a - 1)) != 0;
            bool bh = (b & (b - 1)) != 0;
            if (!ah && !bh)
            {
                if (a == b) { inter = a; return true; }
                bool aw = a == (1 << 4), bw = b == (1 << 4);
                if ((aw && b == GROUP_MEADOW) || (bw && a == GROUP_MEADOW)) { meadowWater = true; return true; }
                return false;
            }
            inter = a & b;
            if (inter != 0) return true;
            if ((ah && b == GROUP_MEADOW) || (bh && a == GROUP_MEADOW)) { inter = GROUP_MEADOW; return true; }
            return false;
        }

        // base points for a closed contact: depends on the map edge and on the tile edge closing it;
        // mapIsLake = the map water edge belongs to a lake tile (has LakeShore ground) -> weight like meadow
        private static double ContactBase(int handEdge, int mapEdge, bool mapIsLake, out bool water, out bool rail)
        {
            water = false;
            rail = false;
            bool hHybrid = (handEdge & (handEdge - 1)) != 0;
            bool mHybrid = (mapEdge & (mapEdge - 1)) != 0;
            if (hHybrid || mHybrid)
            {
                int other = hHybrid ? mapEdge : handEdge;
                if (other == (1 << 3)) { rail = true; water = hHybrid && mHybrid; return 6.0; } // station closed by rail
                if (other == (1 << 4)) { water = true; rail = hHybrid && mHybrid; return 5.0; } // station closed by water
                if (other == GROUP_MEADOW) return 1.5;                                       // station closed by meadow
                water = true; rail = true; return 6.0;                                       // station-station
            }
            bool hw = handEdge == (1 << 4), mw = mapEdge == (1 << 4);
            if (hw || mw)
            {
                if (handEdge == GROUP_MEADOW || mapEdge == GROUP_MEADOW) return 1.0; // meadow/water = 1
                if (mapIsLake) return 1.0;                                           // lake (озеро) = 1, like meadow
                water = true;
                return 6.0;                                                          // river
            }
            if (handEdge == (1 << 3)) { rail = true; return 8.0; }                    // rail
            if (mapEdge == GROUP_MEADOW) return 1.0;                                 // meadow
            return 1.5;                                                              // forest/field/village
        }

        private bool IsLakeTile(Tile t)
        {
            int id = t.GetInstanceID();
            bool v;
            if (lakeCache.TryGetValue(id, out v)) return v;
            try { v = t.GetComponentsInChildren<Dorfromantik.LakeShore>(true).Length > 0; }
            catch (Exception) { v = false; }
            lakeCache[id] = v;
            return v;
        }

        private void Compute(World world, Tile cur)
        {
            hasData = false; topCount = 0; maxContacts = 0;
            if (boardEdgeCache.Count > 20000) boardEdgeCache.Clear();
            if (lakeCache.Count > 20000) lakeCache.Clear();

            int curId = cur.GetInstanceID();
            List<Tile> placed = world.GetAllPlacedTiles();
            if (placed == null || placed.Count == 0) return;

            int count = placed.Count;
            Dictionary<long, int[]> board;
            Dictionary<long, bool> boardLake;
            List<int[]> frontierCells;
            Dictionary<long, int> slotMasks;

            // Same tile in hand and same board (only rotation changed): reuse board/slots/frontier,
            // the expensive TileFitter mask is per (tile, slot) and independent of current rotation.
            if (cachedSlotMasks != null && cacheCurId == curId && cacheCount == count)
            {
                board = cachedBoard;
                boardLake = cachedBoardLake;
                frontierCells = cachedFrontier;
                slotMasks = cachedSlotMasks;
            }
            else
            {
                board = new Dictionary<long, int[]>(count);
                boardLake = new Dictionary<long, bool>(count);
                for (int i = 0; i < count; i++)
                {
                    Tile t = placed[i];
                    if (t == null) continue;
                    Vector2Int gp = t.GridPos;
                    long k = CellKey(gp.x, gp.y);
                    board[k] = BoardEdges(t);
                    boardLake[k] = IsLakeTile(t);
                }
                if (board.Count == 0) return;

                // frontier cells (empty cells touching the board)
                HashSet<long> frontier = new HashSet<long>();
                frontierCells = new List<int[]>();
                foreach (KeyValuePair<long, int[]> kv in board)
                {
                    int x = (int)(kv.Key >> 32);
                    int y = (int)(kv.Key & 0xffffffffL);
                    int[][] ds = DirsFor(x);
                    for (int i = 0; i < 6; i++)
                    {
                        int nx = x + ds[i][0], ny = y + ds[i][1];
                        long k = CellKey(nx, ny);
                        if (board.ContainsKey(k)) continue;
                        if (frontier.Add(k)) frontierCells.Add(new[] { nx, ny });
                    }
                }

                // game validity mask for each empty slot (TileFitter), same as the old plugin's "placements"
                TileSlotPreviewer previewer = GetPreviewer();
                slotMasks = null;
                if (previewer != null)
                {
                    List<TileSlot> slots = previewer.AllTileSlots;
                    if (slots != null)
                    {
                        slotMasks = new Dictionary<long, int>(slots.Count);
                        for (int i = 0; i < slots.Count; i++)
                        {
                            TileSlot sl = slots[i];
                            if (sl == null) continue;
                            int mask = 0;
                            for (int r = 0; r < 6; r++)
                            {
                                bool ok = false;
                                try { ok = TileFitter.TileFitsInSlotAtRotation(cur, sl, r); }
                                catch (Exception) { ok = false; }
                                if (ok) mask |= (1 << r);
                            }
                            Vector2Int sp = sl.GridPos;
                            slotMasks[CellKey(sp.x, sp.y)] = mask;
                        }
                    }
                }
                if (slotMasks == null) return;

                cachedBoard = board;
                cachedBoardLake = boardLake;
                cachedFrontier = frontierCells;
                cachedSlotMasks = slotMasks;
                cacheCurId = curId;
                cacheCount = count;
            }

            int[] curEdges = EdgeMasks(cur);
            int R = cur.RotationIndex;
            int[] local = new int[6];
            for (int l = 0; l < 6; l++) local[l] = curEdges[(l + R) % 6];

            List<Cand> cands = new List<Cand>(256);
            int maxNeigh = 0;
            int[] edges = new int[6];
            for (int c = 0; c < frontierCells.Count; c++)
            {
                int x = frontierCells[c][0], y = frontierCells[c][1];
                int mask;
                if (!slotMasks.TryGetValue(CellKey(x, y), out mask) || mask == 0) continue;
                int[][] ds = DirsFor(x);
                for (int r = 0; r < 6; r++)
                {
                    if ((mask & (1 << r)) == 0) continue;
                    for (int w = 0; w < 6; w++) edges[w] = local[(w - r + 6) % 6];

                    int neigh = 0, water = 0, rail = 0;
                    double basePts = 0.0;
                    bool ok = true;
                    for (int i = 0; i < 6; i++)
                    {
                        long nk = CellKey(x + ds[i][0], y + ds[i][1]);
                        int[] nb;
                        if (!board.TryGetValue(nk, out nb)) continue;
                        neigh++;
                        bool mwFlag; int inter;
                        int nbEdge = nb[(i + 3) % 6];
                        if (!EdgeMatchMask(edges[i], nbEdge, out mwFlag, out inter)) { ok = false; break; }
                        bool isLake = false;
                        boardLake.TryGetValue(nk, out isLake);
                        bool cw, cr;
                        basePts += ContactBase(edges[i], nbEdge, isLake, out cw, out cr);
                        if (cw) water++;
                        if (cr) rail++;
                    }
                    if (!ok || neigh == 0) continue;
                    if (neigh > maxNeigh) maxNeigh = neigh;
                    double mult = CloseMult[Math.Min(6, neigh)];
                    double score = Math.Round(basePts * mult * 10.0) / 10.0;
                    Cand cd = new Cand();
                    cd.x = x; cd.y = y; cd.rot = r; cd.neigh = neigh; cd.wr = water + rail; cd.score = score;
                    cands.Add(cd);
                }
            }
            maxContacts = maxNeigh;
            if (cands.Count == 0)
            {
                hasData = true;
                if (vMode) BuildTopFromV(cands);
                return;
            }

            cands.Sort(delegate(Cand a, Cand b)
            {
                int cmp = b.score.CompareTo(a.score); if (cmp != 0) return cmp;
                cmp = b.wr.CompareTo(a.wr); if (cmp != 0) return cmp;
                cmp = b.neigh.CompareTo(a.neigh); if (cmp != 0) return cmp;
                cmp = a.y.CompareTo(b.y); if (cmp != 0) return cmp;
                cmp = a.x.CompareTo(b.x); if (cmp != 0) return cmp;
                return a.rot.CompareTo(b.rot);
            });

            // one suggestion per coordinate: best rotation per cell only
            HashSet<long> used = new HashSet<long>();
            int n = 0;
            for (int i = 0; i < cands.Count && n < MAX_MARKERS; i++)
            {
                Cand cd = cands[i];
                if (!used.Add(CellKey(cd.x, cd.y))) continue;
                topX[n] = cd.x; topY[n] = cd.y; topRot[n] = cd.rot; topScore[n] = cd.score;
                n++;
            }
            topCount = n;
            hasData = true;
            if (vMode) BuildTopFromV(cands);
            if (logTopCfg.Value)
            {
                if (!loggedSegTypes)
                {
                    loggedSegTypes = true;
                    LogWaterSegTypes(placed);
                }
                LogTopInfo(board, local, placed, curId, count, cur);
            }
        }

        private void LogWaterSegTypes(List<Tile> placed)
        {
            Dictionary<int, string> seen = new Dictionary<int, string>();
            for (int i = 0; i < placed.Count; i++)
            {
                Tile t = placed[i];
                if (t == null) continue;
                List<ElementGroupSegment> segs = t.AllElementGroupSegments;
                if (segs == null) continue;
                for (int s = 0; s < segs.Count; s++)
                {
                    ElementGroupSegment seg = segs[s];
                    if (seg == null || seg.GroupType == null || seg.SegmentType == null) continue;
                    if ((int)seg.GroupType.id != 4) continue;
                    int tid = (int)seg.SegmentType.id;
                    if (seen.ContainsKey(tid)) continue;
                    StringBuilder eb = new StringBuilder();
                    List<int> se = seg.SegmentType.edges;
                    for (int q = 0; q < se.Count; q++) { if (q > 0) eb.Append(','); eb.Append(se[q]); }
                    seen[tid] = eb.ToString();
                }
            }
            StringBuilder sb = new StringBuilder("waterSegTypes:");
            foreach (KeyValuePair<int, string> kv in seen)
                sb.Append(" t").Append(kv.Key).Append("=[").Append(kv.Value).Append(']');
            Logger.LogInfo(sb.ToString());
        }

        private static string EdgeTag(int m)
        {
            if (m == 0) return "?";
            if ((m & (m - 1)) != 0) return "S" + m;
            if ((m & (1 << 4)) != 0) return "W";
            if ((m & (1 << 3)) != 0) return "R";
            if (m == GROUP_MEADOW) return "M";
            return "O" + m;
        }

        private void LogTopInfo(Dictionary<long, int[]> board, int[] local, List<Tile> placed, int curId, int count, Tile cur)
        {
            Dictionary<long, Tile> tileByCell = new Dictionary<long, Tile>(placed.Count);
            for (int i = 0; i < placed.Count; i++)
            {
                Tile t = placed[i];
                if (t == null) continue;
                Vector2Int gp = t.GridPos;
                tileByCell[CellKey(gp.x, gp.y)] = t;
            }
            StringBuilder sb = new StringBuilder();
            sb.Append("top9 cur=").Append(curId).Append(" cnt=").Append(count).Append(':');
            List<ElementGroupSegment> curSegs = cur.AllElementGroupSegments;
            if (curSegs != null)
            {
                for (int s = 0; s < curSegs.Count; s++)
                {
                    ElementGroupSegment seg = curSegs[s];
                    if (seg == null || seg.GroupType == null || seg.SegmentType == null) continue;
                    sb.Append(" curSeg(g=").Append((int)seg.GroupType.id).Append(",t=").Append((int)seg.SegmentType.id).Append(",r=").Append(seg.RotationIndex).Append(",e=[");
                    List<int> se = seg.SegmentType.edges;
                    for (int q = 0; q < se.Count; q++) { if (q > 0) sb.Append(','); sb.Append(se[q]); }
                    sb.Append("])");
                }
            }
            int[] edges = new int[6];
            for (int k = 0; k < topCount; k++)
            {
                int x = topX[k], y = topY[k], r = topRot[k];
                for (int w = 0; w < 6; w++) edges[w] = local[(w - r + 6) % 6];
                sb.Append(" | #").Append(k + 1).Append(" (").Append(x).Append(',').Append(y)
                  .Append(") rot").Append(r).Append(" score ").Append(topScore[k].ToString("0.0", System.Globalization.CultureInfo.InvariantCulture)).Append(" [");
                int[][] ds = DirsFor(x);
                bool first = true;
                int neigh = 0;
                for (int i = 0; i < 6; i++)
                {
                    int nx = x + ds[i][0], ny = y + ds[i][1];
                    int[] nb;
                    if (!board.TryGetValue(CellKey(nx, ny), out nb)) continue;
                    neigh++;
                    int nbEdge = nb[(i + 3) % 6];
                    bool isLake = false;
                    Tile ntForLake;
                    if (tileByCell.TryGetValue(CellKey(nx, ny), out ntForLake) && ntForLake != null) isLake = IsLakeTile(ntForLake);
                    bool cw, cr;
                    double pts = ContactBase(edges[i], nbEdge, isLake, out cw, out cr);
                    if (!first) sb.Append(", ");
                    first = false;
                    sb.Append(EdgeTag(edges[i])).Append('>').Append(EdgeTag(nbEdge)).Append('=').Append(pts.ToString("0.0", System.Globalization.CultureInfo.InvariantCulture));
                    if (nbEdge == (1 << 4))
                    {
                        Tile nt;
                        if (tileByCell.TryGetValue(CellKey(nx, ny), out nt) && nt != null)
                        {
                            int lakeShoreCount = 0;
                            try { lakeShoreCount = nt.GetComponentsInChildren<Dorfromantik.LakeShore>(true).Length; } catch (Exception) { }
                            sb.Append("{LS=").Append(lakeShoreCount);
                            List<ElementGroupSegment> segs = nt.AllElementGroupSegments;
                            if (segs != null)
                            {
                                for (int s = 0; s < segs.Count; s++)
                                {
                                    ElementGroupSegment seg = segs[s];
                                    if (seg == null || seg.GroupType == null || seg.SegmentType == null) continue;
                                    if ((int)seg.GroupType.id != 4) continue;
                                    sb.Append("{nbt=").Append((int)seg.SegmentType.id).Append(" rot=").Append(nt.RotationIndex).Append(" e=[");
                                    List<int> se = seg.SegmentType.edges;
                                    for (int q = 0; q < se.Count; q++) { if (q > 0) sb.Append(','); sb.Append(se[q]); }
                                    sb.Append("]}");
                                }
                            }
                            sb.Append('}');
                        }
                    }
                }
                sb.Append("] contacts=").Append(neigh);
            }
            Logger.LogInfo(sb.ToString());
        }

        // ---------------------------------------------------------------- rendering
        private static Color Hex(string h)
        {
            int r = Convert.ToInt32(h.Substring(0, 2), 16);
            int g = Convert.ToInt32(h.Substring(2, 2), 16);
            int b = Convert.ToInt32(h.Substring(4, 2), 16);
            return new Color(r / 255f, g / 255f, b / 255f, 1f);
        }

        private static readonly Color[] RankColors =
        {
            Hex("ffd34d"), Hex("5fe0ff"), Hex("b7e36d"), Hex("ff9d5c"), Hex("c58bff"),
            Hex("ff6f91"), Hex("7ef0d0"), Hex("f2f2f2"), Hex("ff5c5c")
        };

        // edge colors by GroupTypeId: 0 village, 1 forest, 2 agriculture, 3 tracks, 4 water, 5 meadow
        private static readonly Color[] EdgeColors =
        {
            Hex("e0704f"), Hex("4caf6a"), Hex("e6c34a"), Hex("9aa3b2"), Hex("4d9fe0"), Hex("7f9e6a")
        };
        // world edge directions (CCW, y up), index 0..5 = top, upper-right, lower-right, ...
        private static readonly float[] EdgeCos = { 0f, 0.8660254f, 0.8660254f, 0f, -0.8660254f, -0.8660254f };
        private static readonly float[] EdgeSin = { 1f, 0.5f, -0.5f, -1f, -0.5f, 0.5f };
        private static readonly float[] EdgeAngles = { 90f, 30f, -30f, -90f, -150f, 150f };

        private readonly Dictionary<string, Texture2D> hexTexCache = new Dictionary<string, Texture2D>();
        private Texture2D GetHexTexture(FastTile ft)
        {
            string key = ft.any[0] + "," + ft.any[1] + "," + ft.any[2] + "," + ft.any[3] + "," + ft.any[4] + "," + ft.any[5];
            Texture2D tex;
            if (hexTexCache.TryGetValue(key, out tex) && tex != null) return tex;
            if (hexTexCache.Count > 96)
            {
                foreach (KeyValuePair<string, Texture2D> kv in hexTexCache)
                    if (kv.Value != null) UnityEngine.Object.Destroy(kv.Value);
                hexTexCache.Clear();
            }
            const int S = 96;
            const float C = 48f;
            const float R = 44f;
            const float AP = 0.8660254f;
            Color lineCol = Hex("3c4655");
            Color[] px = new Color[S * S];
            for (int sy = 0; sy < S; sy++)
            {
                for (int sx = 0; sx < S; sx++)
                {
                    float fx = (sx + 0.5f - C) / R;
                    float fy = -((sy + 0.5f - C) / R);
                    float best = -999f;
                    int ei = 0;
                    for (int i = 0; i < 6; i++)
                    {
                        float d = fx * EdgeCos[i] + fy * EdgeSin[i];
                        if (d > best) { best = d; ei = i; }
                    }
                    int idx = (S - 1 - sy) * S + sx;
                    if (best > AP + 0.008f) { px[idx] = new Color(0f, 0f, 0f, 0f); continue; }
                    float alpha = 1f;
                    if (best > AP - 0.012f) alpha = Mathf.Clamp01((AP + 0.008f - best) / 0.020f);
                    int mask = ft.any[ei];
                    int n = 0;
                    for (int g = 0; g < 6; g++) if ((mask & (1 << g)) != 0) n++;
                    Color col;
                    if (n == 0)
                    {
                        col = EdgeColors[5];
                    }
                    else
                    {
                        float ang = Mathf.Atan2(fy, fx) * 57.29578f;
                        float diff = ang - EdgeAngles[ei];
                        while (diff > 180f) diff -= 360f;
                        while (diff < -180f) diff += 360f;
                        float u = (diff + 30f) / 60f;
                        if (u < 0f) u = 0f;
                        if (u >= 1f) u = 0.9999f;
                        int sub = (int)(u * n);
                        int cur = 0;
                        int chosen = 5;
                        for (int g = 0; g < 6; g++)
                        {
                            if ((mask & (1 << g)) == 0) continue;
                            if (cur == sub) { chosen = g; break; }
                            cur++;
                        }
                        col = EdgeColors[chosen >= 0 && chosen < EdgeColors.Length ? chosen : 5];
                    }
                    float borderPx = (AP - best) * R;
                    if (borderPx < 2.5f) col = Color.Lerp(lineCol, col, Mathf.Clamp01(borderPx / 2.5f));
                    col.a = alpha;
                    px[idx] = col;
                }
            }
            tex = new Texture2D(S, S, TextureFormat.ARGB32, false);
            tex.filterMode = FilterMode.Bilinear;
            tex.wrapMode = TextureWrapMode.Clamp;
            tex.SetPixels(px);
            tex.Apply(false, false);
            hexTexCache[key] = tex;
            return tex;
        }

        // V-mode digit color by tile distance: <=20 green, <=50 yellow, <=100 orange,
        // 101..499 red, 500+ burgundy (бордовый); over-limit codes use the same rule on |v|.
        private static Color VColorFor(int v)
        {
            float r, g, b;
            int a = v < 0 ? -v : v;
            if (a >= 500) return new Color(0.58f, 0.08f, 0.22f, 0.40f);
            if (v < 0) return new Color(1.00f, 0.32f, 0.28f, 0.40f);
            if (v <= 20) { r = 0.45f; g = 0.95f; b = 0.45f; }
            else if (v <= 50) { r = 1.00f; g = 0.92f; b = 0.35f; }
            else if (v <= 100) { r = 1.00f; g = 0.62f; b = 0.15f; }
            else { r = 1.00f; g = 0.32f; b = 0.28f; }
            return new Color(r, g, b, 0.40f);
        }

        private GUIStyle bigStyle;
        private GUIStyle markStyle;
        private GUIStyle vStyle;
        private GUIStyle extraStyle;
        private GUIStyle hexImgStyle;
        private int styleMaxFs = -1, styleMarkFs = -1, styleVFs = -1, styleExtraFs = -1;

        private Camera GetCamera()
        {
            Camera cam = Camera.main;
            if (cam != null) return cam;
            Camera[] cams = UnityEngine.Object.FindObjectsOfType<Camera>();
            if (cams == null || cams.Length == 0) return null;
            cam = cams[0];
            for (int i = 1; i < cams.Length; i++)
                if (cams[i] != null && (cam == null || cams[i].depth > cam.depth)) cam = cams[i];
            return cam;
        }

        // project a cell center to GUI coordinates (origin top-left); false when behind/off screen
        private static bool Project(Camera cam, int gx, int gy, out float sx, out float sy)
        {
            sx = 0f; sy = 0f;
            Vector3 wp = GridCalculator.GridToWorldPos(new Vector2Int(gx, gy));
            Vector3 sp = cam.WorldToScreenPoint(wp);
            if (sp.z <= 0f) return false;
            sx = sp.x; sy = Screen.height - sp.y;
            if (sx < -80f || sx > Screen.width + 80f || sy < -80f || sy > Screen.height + 80f) return false;
            return true;
        }

        private void DrawDigit(GUIStyle style, float cx, float cy, float sizePx, string text, Color color)
        {
            DrawDigit(style, cx, cy, sizePx, text, color, 0.85f);
        }

        private void DrawDigit(GUIStyle style, float cx, float cy, float sizePx, string text, Color color, float shadowAlpha)
        {
            float w = sizePx * 1.4f * Math.Max(1, text.Length), h = sizePx * 1.5f;
            style.normal.textColor = new Color(0f, 0f, 0f, shadowAlpha);
            GUI.Label(new Rect(cx - w / 2f + 2f, cy - h / 2f + 2f, w, h), new GUIContent(text), style);
            style.normal.textColor = color;
            GUI.Label(new Rect(cx - w / 2f, cy - h / 2f, w, h), new GUIContent(text), style);
        }

        private void DrawColoredList(GUIStyle style, float cx, float cy, float sizePx, string list, float shadowAlpha)
        {
            string[] parts = list.Split(',');
            int m = parts.Length;
            if (m <= 0) return;
            string[] toks = new string[m * 2 - 1];
            Color[] cols = new Color[m * 2 - 1];
            Color prev = Color.white;
            int ti = 0;
            for (int i = 0; i < m; i++)
            {
                if (i > 0)
                {
                    toks[ti] = ",";
                    cols[ti] = prev;
                    ti++;
                }
                int n;
                if (!int.TryParse(parts[i], out n)) n = 0;
                Color c = VColorFor(n);
                toks[ti] = parts[i];
                cols[ti] = c;
                prev = c;
                ti++;
            }
            float total = 0f;
            float[] ws = new float[ti];
            for (int i = 0; i < ti; i++)
            {
                ws[i] = style.CalcSize(new GUIContent(toks[i])).x;
                if (ws[i] <= 0f) ws[i] = sizePx * (toks[i] == "," ? 0.35f : 0.6f * toks[i].Length);
                total += ws[i];
            }
            float x = cx - total * 0.5f;
            for (int i = 0; i < ti; i++)
            {
                DrawDigit(style, x + ws[i] * 0.5f, cy, sizePx, toks[i], cols[i], shadowAlpha);
                x += ws[i];
            }
        }

        private void OnGUI()
        {
            if (calcDisabled || !hasData) return;
            bool showMarkers = vMode && topCount > 0;
            bool showV = vMode && (vPredict.Count > 0 || (zTempActive && zTempPredict.Count > 0));
            bool both = showMarkers && showV;
            if (!showMarkers && !showTop1Cfg.Value && !showMaxCfg.Value && !zHasResult && !showV) return;
            if (GUI.skin == null || GUI.skin.label == null) return;
            Camera cam = GetCamera();
            if (cam == null) return;

            int mfs = Mathf.Max(10, markerFontCfg.Value);
            if (markStyle == null || styleMarkFs != mfs)
            {
                markStyle = new GUIStyle(GUI.skin.label);
                markStyle.fontSize = mfs;
                markStyle.fontStyle = FontStyle.Bold;
                markStyle.alignment = TextAnchor.MiddleCenter;
                markStyle.wordWrap = false;
                styleMarkFs = mfs;
            }
            int bfs = Mathf.Max(10, maxFontCfg.Value);
            if (bigStyle == null || styleMaxFs != bfs)
            {
                bigStyle = new GUIStyle(GUI.skin.label);
                bigStyle.fontSize = bfs;
                bigStyle.fontStyle = FontStyle.Bold;
                bigStyle.alignment = TextAnchor.MiddleCenter;
                bigStyle.wordWrap = false;
                styleMaxFs = bfs;
            }
            int vfs = Mathf.Max(8, Mathf.RoundToInt(mfs * 0.70f));
            if (vStyle == null || styleVFs != vfs)
            {
                vStyle = new GUIStyle(GUI.skin.label);
                vStyle.fontSize = vfs;
                vStyle.fontStyle = FontStyle.Bold;
                vStyle.alignment = TextAnchor.MiddleCenter;
                vStyle.wordWrap = false;
                styleVFs = vfs;
            }
            int efs = Mathf.Max(8, Mathf.RoundToInt(vfs * 0.80f));
            if (extraStyle == null || styleExtraFs != efs)
            {
                extraStyle = new GUIStyle(GUI.skin.label);
                extraStyle.fontSize = efs;
                extraStyle.fontStyle = FontStyle.Bold;
                extraStyle.alignment = TextAnchor.MiddleCenter;
                extraStyle.wordWrap = false;
                styleExtraFs = efs;
            }
            float splitOffset = both ? mfs * 0.55f : 0f;

            // V mode: permanent numbers + temporary Z result on top (Z values discarded on hover move)
            if (showV)
            {
                foreach (KeyValuePair<long, int> kv in vPredict)
                {
                    if (zTempActive && zTempPredict.ContainsKey(kv.Key)) continue;
                    int vx = KeyX(kv.Key), vy = KeyY(kv.Key);
                    float sx, sy;
                    if (!Project(cam, vx, vy, out sx, out sy)) continue;
                    if (both) sy += splitOffset;
                    string ex;
                    if (vExtra.TryGetValue(kv.Key, out ex) && !string.IsNullOrEmpty(ex))
                        DrawColoredList(extraStyle, sx, sy, efs, ex, 0.30f);
                    else
                        DrawDigit(vStyle, sx, sy, vfs, FormatPrediction(kv.Value), VColorFor(kv.Value), 0.28f);
                }
                if (zTempActive)
                {
                    foreach (KeyValuePair<long, int> kv in zTempPredict)
                    {
                        int vx = KeyX(kv.Key), vy = KeyY(kv.Key);
                        float sx, sy;
                        if (!Project(cam, vx, vy, out sx, out sy)) continue;
                        if (both) sy += splitOffset;
                        string ex;
                        if (zTempExtra.TryGetValue(kv.Key, out ex) && !string.IsNullOrEmpty(ex))
                            DrawColoredList(extraStyle, sx, sy, efs, ex, 0.30f);
                        else
                            DrawDigit(vStyle, sx, sy, vfs, FormatPrediction(kv.Value), VColorFor(kv.Value), 0.28f);
                    }
                }
            }

            // top 9 cells: persistent toggle (G / mouse back) or held H key (above centre when V also shown)
            if (showMarkers)
            {
                for (int i = 0; i < topCount; i++)
                {
                    float sx, sy;
                    if (!Project(cam, topX[i], topY[i], out sx, out sy)) continue;
                    if (both) sy -= splitOffset;
                    DrawDigit(markStyle, sx, sy, mfs, (i + 1).ToString(), RankColors[i % RankColors.Length]);
                }
            }
            else if (showTop1Cfg.Value && topCount > 0)
            {
                float sx, sy;
                if (Project(cam, topX[0], topY[0], out sx, out sy))
                    DrawDigit(markStyle, sx, sy, mfs, "1", RankColors[0]);
            }

            // bottom-left: max contact edges the current tile can give
            if (showMaxCfg.Value)
            {
                float cx = 36f + bfs * 0.55f;
                float cy = Screen.height - 34f - bfs * 0.85f;
                DrawDigit(bigStyle, cx, cy, bfs, maxContacts.ToString(), new Color(1f, 0.83f, 0.30f, 1f));
            }

            // bottom-left: shown Z tile as a hexagon with painted edges and its queue number
            if (zHasResult && zShowTile != null)
            {
                float hs = 96f;
                float hexLeft = 24f;
                float hexBottom = Screen.height - (34f + bfs * 1.7f) - 2f;
                float hexTop = hexBottom - hs;
                Texture2D htex = GetHexTexture(zShowTile);
                if (htex != null)
                {
                    if (hexImgStyle == null)
                    {
                        hexImgStyle = new GUIStyle(GUI.skin.label);
                        hexImgStyle.alignment = TextAnchor.MiddleCenter;
                        hexImgStyle.wordWrap = false;
                    }
                    GUI.Label(new Rect(hexLeft, hexTop, hs, hs), new GUIContent("", htex, ""), hexImgStyle);
                    DrawDigit(markStyle, hexLeft + hs * 0.5f, hexTop + hs * 0.5f, mfs,
                        FormatPrediction(zResult), new Color(0.37f, 0.88f, 1f, 1f), 0.95f);
                }
            }

            // bottom-right: Z prediction (tiles until a fitting tile reaches the hovered cell)
            if (zHasResult)
            {
                float cx = Screen.width - 36f - bfs * 0.55f;
                float cy = Screen.height - 34f - bfs * 0.85f;
                Color zc = zResult < 0 ? new Color(1f, 0.45f, 0.35f, 1f) : new Color(0.37f, 0.88f, 1f, 1f);
                DrawDigit(bigStyle, cx, cy, bfs, FormatPrediction(zResult), zc);
            }
        }
    }
}
