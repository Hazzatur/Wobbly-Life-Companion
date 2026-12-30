// Wobbly Life Companion: bridge core.
//
// Runs inside Wobbly Life (BepInEx 5, Mono) and serves, on 127.0.0.1 only by default:
//   - the companion page (the files in WobblyBridge-web beside the plugin)
//   - live game state as JSON, and a few commands the in-game map already offers
//   - the game's own map, sprites and font, produced by the running game on request
// No game asset is stored in this project.
//
// This assembly is loaded, and reloaded while the game runs, by the loader in ../loader.
using System;
using System.Collections;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Net;
using System.Net.Sockets;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Text;
using System.Threading;
using BepInEx;
using BepInEx.Configuration;
using UnityEngine;
using UnityEngine.SceneManagement;

public class WobblyBridgeRunner : MonoBehaviour
{
    class Job
    {
        public Func<byte[]> Work;
        public byte[] Result;
        public string Error;
        public volatile bool Abandoned;   // the request gave up waiting: do not run it late
        public readonly ManualResetEventSlim Done = new ManualResetEventSlim(false);
    }

    ConfigEntry<int> port;
    ConfigEntry<bool> lan;
    ConfigEntry<bool> keepRunning;
    ConfigEntry<bool> devTools;
    BepInEx.Logging.ManualLogSource log;
    UIGameplayTimeAndWeather clockUi;
    static readonly FieldInfo WeatherImageField =
        typeof(UIGameplayTimeAndWeather).GetField("weatherImage", BindingFlags.NonPublic | BindingFlags.Instance);
    TcpListener listener;
    volatile bool running;
    // one ready-made /state answer per local (split-screen) player, keyed by the game's local player id
    readonly ConcurrentDictionary<int, string> stateJson = new ConcurrentDictionary<int, string>();
    volatile int firstLocalId = -1;
    volatile string mapMetaJson = "null";
    int tick;
    float nextSample;
    readonly ConcurrentQueue<Job> updateJobs = new ConcurrentQueue<Job>();
    readonly ConcurrentQueue<Job> endOfFrameJobs = new ConcurrentQueue<Job>();

    public void Init(ConfigFile config, BepInEx.Logging.ManualLogSource logger)
    {
        log = logger;
        try { config.Reload(); } catch { }   // pick up edits to the .cfg when the core is reloaded
        devTools = config.Bind("Bridge", "DevTools", false,
            "For people working on the companion: adds screenshot and UI-inspection endpoints and lets pages from other origins read the bridge. Leave off for normal play.");
        port = config.Bind("Bridge", "Port", 47910, "TCP port the bridge listens on.");
        lan = config.Bind("Bridge", "AllowLan", false,
            "false: only this device (127.0.0.1). true: any device on the network can read the page.");
        try
        {
            listener = new TcpListener(lan.Value ? IPAddress.Any : IPAddress.Loopback, port.Value);
            listener.Start();
            running = true;
            new Thread(Serve) { IsBackground = true, Name = "WobblyBridge" }.Start();
            log.LogInfo("WobblyBridge listening on " + (lan.Value ? "0.0.0.0" : "127.0.0.1") + ":" + port.Value);
        }
        catch (Exception e)
        {
            log.LogError("WobblyBridge could not listen: " + e);
        }
        keepRunning = config.Bind("Bridge", "RunInBackground", true,
            "Keep the game updating when its window is not focused, so the companion stays live while you touch the other screen.");
        if (keepRunning.Value) Application.runInBackground = true;
        dataPath = Application.dataPath;
        StartCoroutine(EndOfFrameLoop());
    }

    void OnDestroy()
    {
        log.LogInfo("WobblyBridge core stopped");
        try { ApplyHudHiding(true); } catch { }
        running = false;
        try { listener?.Stop(); } catch { }
    }

    void Update()
    {
        tick++;
        Drain(updateJobs);
        if (Time.unscaledTime < nextSample) return;
        nextSample = Time.unscaledTime + 0.25f;
        try { ApplyHudHiding(false); } catch { }
        var head = new StringBuilder(256);
        head.Append("{\"tick\":").Append(tick);
        head.Append(",\"scene\":").Append(Q(SceneManager.GetActiveScene().name));
        head.Append(",\"fps\":").Append(F(1f / Mathf.Max(Time.unscaledDeltaTime, 0.0001f)));
        head.Append(",\"screen\":[").Append(Screen.width).Append(',').Append(Screen.height).Append(']');
        // Lets an open page notice that a newer page has been installed, and load it.
        try { head.Append(",\"page\":\"").Append(File.GetLastWriteTimeUtc(Path.Combine(WebRoot, "index.html")).Ticks).Append('"'); } catch { }
        try { AppendClock(head); } catch { }
        try { BuildStates(head.ToString()); }
        catch (Exception e)
        {
            stateJson.Clear();
            firstLocalId = -1;
            stateJson[-1] = head + ",\"playerError\":" + Q(e.GetType().Name + ": " + e.Message) + "}";
        }
    }

    IEnumerator EndOfFrameLoop()
    {
        var wait = new WaitForEndOfFrame();
        while (true)
        {
            yield return wait;
            Drain(endOfFrameJobs);
        }
    }

    static void Drain(ConcurrentQueue<Job> queue)
    {
        while (queue.TryDequeue(out var job))
        {
            if (job.Abandoned) continue;
            try { job.Result = job.Work(); }
            catch (Exception e) { job.Error = e.ToString(); }
            job.Done.Set();
        }
    }

    // ---- game access (main thread only) --------------------------------------------------

    // The player a request is about: the local player with that id, or the first local player
    // (player 1 on a split screen) when none is asked for.
    static PlayerController LocalPlayer(int id = -1)
    {
        PlayerController best = null;
        foreach (var pc in UnityEngine.Object.FindObjectsOfType<PlayerController>())
        {
            if (!pc.IsLocal()) continue;
            if (pc.GetLocalPlayerid() == id) return pc;
            if (!best || pc.GetLocalPlayerid() < best.GetLocalPlayerid()) best = pc;
        }
        return best;
    }

    static PlayerController LocalPlayer(Dictionary<string, string> q) => LocalPlayer(Int(q, "p", -1));

    // The clock pill under the minimap: the game's own time text and its current sun/moon/weather icon.
    [MethodImpl(MethodImplOptions.NoInlining)]
    void AppendClock(StringBuilder sb)
    {
        var cycle = DayNightCycle.Instance;
        if (!cycle) return;
        sb.Append(",\"time\":").Append(Q(cycle.GetTimeString()));
        sb.Append(",\"timeOfDay\":").Append(F(cycle.GetTimeOfDay()));
        if (!clockUi) clockUi = UnityEngine.Object.FindObjectOfType<UIGameplayTimeAndWeather>();
        if (clockUi)
        {
            var image = WeatherImageField?.GetValue(clockUi) as UnityEngine.UI.Image;
            if (image && image.sprite) sb.Append(",\"weatherSprite\":").Append(Q(image.sprite.name));
        }
    }

    // Kept out of Update so a game-type load failure is caught there instead of killing the plugin.
    [MethodImpl(MethodImplOptions.NoInlining)]
    void BuildStates(string head)
    {
        var all = UnityEngine.Object.FindObjectsOfType<PlayerController>();
        int first = -1;
        var seen = new HashSet<int>();
        foreach (var pc in all)
        {
            if (!pc.IsLocal()) continue;
            int id = pc.GetLocalPlayerid();
            if (first < 0 || id < first) first = id;
            seen.Add(id);
            // Built apart, so a game call that throws half way cannot leave broken JSON behind.
            var body = new StringBuilder(1024);
            try { AppendPlayer(body, pc, all); }
            catch (Exception e)
            {
                body.Clear();
                body.Append(",\"others\":[],\"player\":null,\"playerError\":").Append(Q(e.GetType().Name + ": " + e.Message));
            }
            stateJson[id] = head + body + "}";
        }
        foreach (var key in stateJson.Keys) if (!seen.Contains(key)) stateJson.TryRemove(key, out _);
        if (first < 0) stateJson[-1] = head + ",\"others\":[],\"player\":null}";
        firstLocalId = first;
    }

    static void AppendPlayer(StringBuilder sb, PlayerController pc, PlayerController[] all)
    {
        var others = new StringBuilder();
        foreach (var c in all)
        {
            if (c == pc) continue;
            var ot = c.GetPlayerTransform();
            if (others.Length > 0) others.Append(',');
            others.Append("{\"name\":").Append(Q(c.GetPlayerName()));
            // local: another player on this same screen; its id can be passed as ?p= to follow it instead
            others.Append(",\"local\":").Append(c.IsLocal() ? "true" : "false");
            if (c.IsLocal()) others.Append(",\"id\":").Append(c.GetLocalPlayerid());
            if (ot)
            {
                var op = ot.position;
                others.Append(",\"x\":").Append(F(op.x)).Append(",\"y\":").Append(F(op.y)).Append(",\"z\":").Append(F(op.z));
                others.Append(",\"heading\":").Append(F(ot.eulerAngles.y));
            }
            others.Append('}');
        }
        sb.Append(",\"others\":[").Append(others).Append(']');
        if (!pc) { sb.Append(",\"player\":null"); return; }
        sb.Append(",\"player\":{\"name\":").Append(Q(pc.GetPlayerName())).Append(",\"id\":").Append(pc.GetLocalPlayerid());
        var t = pc.GetPlayerTransform();
        if (t)
        {
            var p = t.position;
            sb.Append(",\"x\":").Append(F(p.x)).Append(",\"y\":").Append(F(p.y)).Append(",\"z\":").Append(F(p.z));
            sb.Append(",\"heading\":").Append(F(t.eulerAngles.y));
        }
        var data = pc.GetPlayerPersistentData();
        if (data != null && data.MiscData != null) sb.Append(",\"money\":").Append(data.MiscData.money);
        var route = new StringBuilder();
        try { AppendRoute(route, pc); sb.Append(route); } catch { }
        // Map areas the player is inside (sewers, interiors...): the game swaps its map and icons by these.
        var inAreas = new StringBuilder();
        try
        {
            var map = UnitySingleton<WobblyMap>.Instance;
            var areas = map ? map.GetLoadedAreas(pc) : null;
            if (areas != null) for (int i = 0; i < areas.Count; i++) { if (i > 0) inAreas.Append(','); inAreas.Append(areas[i]); }
        }
        catch { inAreas.Clear(); }
        sb.Append(",\"areas\":[").Append(inAreas).Append(']');
        // Places like Dreamland switch the minimap off (the game shows its "?" picture instead).
        var hidden = MinimapDisabledField?.GetValue(pc) as ICollection;
        sb.Append(",\"mapHidden\":").Append(hidden != null && hidden.Count > 0 ? "true" : "false");
        var wp = pc.GetPlayerControllerWaypoint();
        sb.Append(",\"waypoint\":").Append(wp && wp.IsWaypointCreated() ? "true" : "false");
        sb.Append('}');
    }

    // The yellow route the game draws to the waypoint, as the points the game's own road
    // navigation produced. Those classes are internal to the game, hence the reflection.
    static void AppendRoute(StringBuilder sb, PlayerController pc)
    {
        var nav = UnitySingleton<MinimapNavigationRenderer>.Instance;
        if (!nav) return;
        var flags = BindingFlags.NonPublic | BindingFlags.Public | BindingFlags.Instance;
        var perPlayer = typeof(MinimapNavigationRenderer).GetField("playerMeshes", flags)?.GetValue(nav) as Array;
        int id = pc.GetLocalPlayerid();
        if (perPlayer == null || id < 0 || id >= perPlayer.Length) return;
        var meshes = perPlayer.GetValue(id);
        var active = meshes?.GetType().GetField("activeMeshes", flags)?.GetValue(meshes) as IEnumerable;
        if (active == null) return;
        sb.Append(",\"routes\":[");
        bool firstRoute = true;
        foreach (var mesh in active)
        {
            var path = mesh.GetType().GetField("pathCache", flags)?.GetValue(mesh) as List<Vector3>;
            if (path == null || path.Count < 2) continue;
            if (!firstRoute) sb.Append(',');
            firstRoute = false;
            sb.Append('[');
            int step = Mathf.Max(1, path.Count / 400);
            for (int i = 0; i < path.Count; i += step)
            {
                if (i > 0) sb.Append(',');
                sb.Append(path[i].x.ToString("0.#", CultureInfo.InvariantCulture)).Append(',').Append(path[i].z.ToString("0.#", CultureInfo.InvariantCulture));
            }
            if ((path.Count - 1) % step != 0)
                sb.Append(',').Append(path[path.Count - 1].x.ToString("0.#", CultureInfo.InvariantCulture)).Append(',').Append(path[path.Count - 1].z.ToString("0.#", CultureInfo.InvariantCulture));
            sb.Append(']');
        }
        sb.Append(']');
    }

    static readonly byte[] Ok = Encoding.UTF8.GetBytes("{\"ok\":true}");

    // Same calls the in-game map screen makes when the player places or removes a waypoint.
    byte[] SetWaypoint(Dictionary<string, string> q)
    {
        var pc = LocalPlayer(q);
        if (!pc) throw new Exception("no local player");
        var wp = pc.GetPlayerControllerWaypoint();
        if (!wp) throw new Exception("the player has no waypoint component");
        if (q.ContainsKey("clear")) { wp.ClientHideWaypoint(); return Ok; }
        if (!q.ContainsKey("x") || !q.ContainsKey("z")) throw new Exception("x and z are required");
        var t = pc.GetPlayerTransform();
        float x = Float(q, "x", float.NaN), z = Float(q, "z", float.NaN);
        if (float.IsNaN(x) || float.IsNaN(z)) throw new Exception("x and z must be numbers");
        var point = new Vector3(x, Float(q, "y", t ? t.position.y : 0), z);
        wp.ClientShowWaypoint(point);
        return Ok;
    }

    byte[] MissionsJson(Dictionary<string, string> q)
    {
        var manager = UnitySingleton<WorldMissionManager>.Instance;
        var pc = LocalPlayer(q);
        var sb = new StringBuilder(16 * 1024);
        sb.Append("{\"sections\":{");
        try { AppendSectionNames(sb); } catch { }
        sb.Append("},\"active\":[");
        var tasks = new List<WorldMissionTask>();
        bool first = true;
        if (manager)
        {
            foreach (var m in manager.GetActiveMissions())
            {
                if (!m || !m.IsToDoSupport() || !m.HasMissionStarted()) continue;
                if (!first) sb.Append(',');
                first = false;
                AppendMission(sb, m, pc, tasks, true);
            }
        }
        sb.Append("],\"completed\":[");
        first = true;
        if (manager)
        {
            foreach (var m in manager.GetCompletedMissions())
            {
                if (!m || !m.IsToDoSupport()) continue;
                if (!first) sb.Append(',');
                first = false;
                AppendMission(sb, m, pc, tasks, true);
            }
        }
        sb.Append("]}");
        return Encoding.UTF8.GetBytes(sb.ToString());
    }

    // The headings the game's own To Do list shows for each group, in the player's language.
    static void AppendSectionNames(StringBuilder sb)
    {
        var flags = BindingFlags.NonPublic | BindingFlags.Instance;
        bool first = true;
        foreach (var list in Resources.FindObjectsOfTypeAll<UIPlayerBasedToDoList>())
        {
            if (!list || !list.gameObject.scene.IsValid()) continue;
            var contents = typeof(UIPlayerBasedToDoList).GetField("categoryContents", flags)?.GetValue(list) as UIToDoMissionCategoryContent[];
            if (contents == null) continue;
            foreach (var c in contents)
            {
                var text = c.content ? c.content.GetComponentInChildren<TMPro.TMP_Text>(true) : null;
                if (!text) continue;
                if (!first) sb.Append(',');
                first = false;
                sb.Append(Q(c.category.ToString())).Append(':').Append(Q(text.text));
            }
            var done = typeof(UIPlayerBasedToDoList).GetField("completedMissionContentChild", flags)?.GetValue(list) as RectTransform;
            var doneText = done ? done.GetComponentInChildren<TMPro.TMP_Text>(true) : null;
            if (doneText) { if (!first) sb.Append(','); first = false; sb.Append("\"Completed\":").Append(Q(doneText.text)); }
            foreach (var desc in Resources.FindObjectsOfTypeAll<UIPlayerBasedToDoListDescription>())
            {
                if (!desc || !desc.gameObject.scene.IsValid()) continue;
                var button = typeof(UIPlayerBasedToDoListDescription).GetField("viewOnMapButton", flags)?.GetValue(desc) as UnityEngine.UI.Button;
                var label = button ? button.GetComponentInChildren<TMPro.TMP_Text>(true) : null;
                var image = button ? button.GetComponent<UnityEngine.UI.Image>() : null;
                if (label) { if (!first) sb.Append(','); first = false; sb.Append("\"ViewOnMap\":").Append(Q(label.text)); }
                if (image && image.sprite) sb.Append(",\"ViewOnMapSprite\":").Append(Q(image.sprite.name));
                break;
            }
            return;
        }
    }

    static void AppendMission(StringBuilder sb, WorldMission m, PlayerController pc, List<WorldMissionTask> tasks, bool withTasks)
    {
        sb.Append("{\"guid\":").Append(Q(m.GetGuidStr()));
        sb.Append(",\"type\":").Append(Q(m.GetType().Name));
        sb.Append(",\"category\":").Append(Q(m.GetMissionCategory().ToString()));
        try
        {
            var info = m.GetWorldMissionInfo();
            string title = info.GetMissionTitle(), description = info.GetMissionDescription();
            sb.Append(",\"title\":").Append(Q(title)).Append(",\"description\":").Append(Q(description));
        }
        catch { }
        // Where "View on map" takes the player: the mission's first map icon that is switched on.
        foreach (var icon in m.GetComponentsInChildren<MinimapIcon>())
        {
            if (!icon || !icon.IsGlobalVisible()) continue;
            var p = icon.transform.position;
            sb.Append(",\"map\":{\"x\":").Append(F(p.x)).Append(",\"z\":").Append(F(p.z));
            sb.Append(",\"scale\":").Append(F(icon.GetIconScale()));
            sb.Append(",\"shown\":").Append(pc && icon.IsVisible(pc) ? "true" : "false").Append('}');
            break;
        }
        if (withTasks)
        {
            bool todo = false;
            try { todo = pc && m.GetSaveData() != null && m.IsMissionTodoActive(pc); } catch { }
            sb.Append(",\"todoActive\":").Append(todo ? "true" : "false");
            sb.Append(",\"tasks\":[");
            try
            {
                tasks.Clear();
                m.GetMissionTasks(tasks);
                bool first = true;
                foreach (var t in tasks)
                {
                    if (t == null || t.GetPrefab() != null) continue;
                    string text;
                    try { text = t.GetTaskText(); } catch { continue; }
                    if (!first) sb.Append(',');
                    first = false;
                    sb.Append("{\"text\":").Append(Q(text));
                    sb.Append(",\"heading\":").Append(t.IsTaskHeading() ? "true" : "false");
                    sb.Append(",\"done\":").Append(t.IsTaskCompleted() ? "true" : "false").Append('}');
                }
            }
            catch { }
            sb.Append(']');
        }
        sb.Append('}');
    }

    // The same switch as "Toggle Mission Active" on the in-game To Do list.
    byte[] SetMissionTodo(Dictionary<string, string> q)
    {
        var manager = UnitySingleton<WorldMissionManager>.Instance;
        var pc = LocalPlayer(q);
        if (!manager || !pc) throw new Exception("no mission manager or no local player");
        q.TryGetValue("guid", out var guid);
        foreach (var m in manager.GetActiveMissions())
        {
            if (!m || m.GetGuidStr() != guid) continue;
            if (m.GetSaveData() == null) throw new Exception("this mission has no To Do switch");
            m.SetMissionTodoActive(pc, Int(q, "active", 1) != 0);
            return Ok;
        }
        throw new Exception("no active mission with that guid");
    }

    byte[] Screenshot()
    {
        var tex = ScreenCapture.CaptureScreenshotAsTexture();
        try { return tex.EncodeToPNG(); }
        finally { Destroy(tex); }
    }

    // Renders the game's own map (the one behind the in-game map screen) with no icons on it.
    // zoom multiplies the map screen's default view size: 1 is the default, 2 is as far out as
    // the game lets the player zoom.
    byte[] RenderMap(Dictionary<string, string> q)
    {
        var map = UnitySingleton<WobblyMap>.Instance;
        if (!map) throw new Exception("no WobblyMap in this scene");
        int w = Mathf.Clamp(Int(q, "w", 2048), 64, 8192);
        int h = Mathf.Clamp(Int(q, "h", w), 64, 8192);
        var mapCamera = map.CreateMapCamera(null);
        if (!mapCamera) throw new Exception("the game could not create a map camera");
        RenderTexture rt = null;
        Texture2D tex = null;
        var previous = RenderTexture.active;
        try
        {
            var cam = mapCamera.GetCamera();
            cam.enabled = false;
            var own = cam.targetTexture;
            float defaultSize = cam.orthographicSize;
            var pos = cam.transform.position;
            if (q.ContainsKey("x")) pos.x = Float(q, "x", pos.x);
            if (q.ContainsKey("z")) pos.z = Float(q, "z", pos.z);
            cam.transform.position = pos;
            float zoom = Mathf.Clamp(Float(q, "zoom", 1f), 0.05f, 4f);
            cam.orthographicSize = Mathf.Clamp(Float(q, "size", defaultSize * zoom), 1f, defaultSize * 4f);
            rt = new RenderTexture(w, h, 24, RenderTextureFormat.ARGB32);
            cam.targetTexture = rt;
            cam.aspect = (float)w / h;
            // The route line is drawn live by the page, so it is kept out of the picture.
            var nav = UnitySingleton<MinimapNavigationRenderer>.Instance;
            var lines = nav ? nav.GetComponentsInChildren<MeshRenderer>(true) : new MeshRenderer[0];
            var was = new bool[lines.Length];
            for (int i = 0; i < lines.Length; i++) { was[i] = lines[i].forceRenderingOff; lines[i].forceRenderingOff = true; }
            try { cam.Render(); }
            finally { for (int i = 0; i < lines.Length; i++) lines[i].forceRenderingOff = was[i]; }
            RenderTexture.active = rt;
            tex = new Texture2D(w, h, TextureFormat.RGBA32, false);
            tex.ReadPixels(new Rect(0, 0, w, h), 0, 0);
            tex.Apply();
            var right = cam.transform.right;
            var up = cam.transform.up;
            // Only a whole-map render describes the page's base picture; detail renders must not replace it.
            if (!q.ContainsKey("x") && !q.ContainsKey("z") && !q.ContainsKey("size"))
                mapMetaJson = "{\"w\":" + w + ",\"h\":" + h +
                ",\"centerX\":" + F(pos.x) + ",\"centerZ\":" + F(pos.z) + ",\"cameraY\":" + F(pos.y) +
                ",\"orthoSize\":" + F(cam.orthographicSize) + ",\"defaultSize\":" + F(defaultSize) +
                ",\"right\":[" + F(right.x) + "," + F(right.z) + "],\"up\":[" + F(up.x) + "," + F(up.z) + "]" +
                ",\"cullingMask\":" + cam.cullingMask + "}";
            cam.targetTexture = own;
            return tex.EncodeToPNG();
        }
        finally
        {
            RenderTexture.active = previous;
            if (tex) Destroy(tex);
            if (rt) { rt.Release(); Destroy(rt); }
            Destroy(mapCamera.gameObject);
        }
    }

    // ---- hiding the game's own minimap and clock while a companion shows them ----------------
    // A page that wants this posts /hud?hide=1 about once a second; when the posts stop, the game's
    // HUD is back within a few seconds. The HUD is only made transparent, so the game keeps updating it.

    readonly ConcurrentDictionary<int, long> hideHudUntil = new ConcurrentDictionary<int, long>();
    // What this bridge made transparent, so exactly that is restored, even if the game has since
    // switched the object off.
    readonly Dictionary<CanvasGroup, UIGameplayMinimap> hiddenHud = new Dictionary<CanvasGroup, UIGameplayMinimap>();
    static readonly FieldInfo HudPlayerField =
        typeof(UIPlayerBasedElement).GetField("playerController", BindingFlags.NonPublic | BindingFlags.Instance);

    bool WantsHudHidden(UIGameplayMinimap minimap, long now)
    {
        var pc = HudPlayerField?.GetValue(minimap) as PlayerController;
        return pc && hideHudUntil.TryGetValue(pc.GetLocalPlayerid(), out var until) && until > now;
    }

    void ApplyHudHiding(bool restoreAll)
    {
        if (hideHudUntil.IsEmpty && hiddenHud.Count == 0) return;
        long now = DateTime.UtcNow.Ticks;
        foreach (var pair in new List<KeyValuePair<CanvasGroup, UIGameplayMinimap>>(hiddenHud))
        {
            if (pair.Key && pair.Value && !restoreAll && WantsHudHidden(pair.Value, now)) continue;
            if (pair.Key) pair.Key.alpha = 1f;
            hiddenHud.Remove(pair.Key);
        }
        foreach (var key in hideHudUntil.Keys)
            if (hideHudUntil.TryGetValue(key, out var t) && t <= now) hideHudUntil.TryRemove(key, out _);
        if (restoreAll || hideHudUntil.IsEmpty) return;
        foreach (var minimap in UnityEngine.Object.FindObjectsOfType<UIGameplayMinimap>())
        {
            if (!WantsHudHidden(minimap, now)) continue;
            var group = minimap.GetComponent<CanvasGroup>();
            if (!group) group = minimap.gameObject.AddComponent<CanvasGroup>();
            if (hiddenHud.ContainsKey(group)) continue;
            group.alpha = 0f;
            hiddenHud[group] = minimap;
        }
    }

    byte[] SetHudHidden(Dictionary<string, string> q)
    {
        // the same player /state answers for: the one asked for if it exists, else the first local one
        int id = Int(q, "p", firstLocalId);
        if (!stateJson.ContainsKey(id)) id = firstLocalId;
        q.TryGetValue("hide", out var hide);
        if (hide == "1") hideHudUntil[id] = DateTime.UtcNow.Ticks + 3 * TimeSpan.TicksPerSecond;
        else hideHudUntil.TryRemove(id, out _);
        return Ok;
    }

    // ---- the game's font -----------------------------------------------------------------
    // The UI font ("Lavi") ships inside the game's resources.assets as an ordinary TrueType file.
    // It is found there by its name table and served from memory; nothing is copied to disk.

    string dataPath;
    byte[] fontBytes;
    readonly object fontLock = new object();

    byte[] GameFont(string family)
    {
        lock (fontLock)
        {
            if (fontBytes != null) return fontBytes;
            byte[] data = File.ReadAllBytes(Path.Combine(dataPath, "resources.assets"));
            byte[] wanted = Encoding.ASCII.GetBytes(family);
            for (int o = 0; o + 12 < data.Length; o++)
            {
                if (data[o] != 0 || data[o + 1] != 1 || data[o + 2] != 0 || data[o + 3] != 0) continue;
                int tables = (data[o + 4] << 8) | data[o + 5];
                if (tables < 4 || tables > 40 || o + 12 + tables * 16 > data.Length) continue;
                long end = 0, nameOff = -1, nameLen = 0;
                bool ok = true, head = false;
                for (int i = 0; i < tables && ok; i++)
                {
                    int e = o + 12 + i * 16;
                    for (int k = 0; k < 4; k++) if (data[e + k] < 32 || data[e + k] > 126) ok = false;
                    long off = ((long)data[e + 8] << 24) | ((long)data[e + 9] << 16) | ((long)data[e + 10] << 8) | data[e + 11];
                    long len = ((long)data[e + 12] << 24) | ((long)data[e + 13] << 16) | ((long)data[e + 14] << 8) | data[e + 15];
                    end = Math.Max(end, off + len);
                    string tag = Encoding.ASCII.GetString(data, e, 4);
                    if (tag == "head") head = true;
                    if (tag == "name") { nameOff = off; nameLen = len; }
                }
                if (!ok || !head || nameOff < 0 || o + end > data.Length || end > 4 * 1024 * 1024) continue;
                // names are stored as ASCII or UTF-16; dropping the zero bytes makes both searchable
                var name = new List<byte>((int)nameLen);
                for (long i = 0; i < nameLen; i++) { byte b = data[o + nameOff + i]; if (b != 0) name.Add(b); }
                if (IndexOf(name, wanted) < 0) continue;
                fontBytes = new byte[end];
                Buffer.BlockCopy(data, o, fontBytes, 0, (int)end);
                return fontBytes;
            }
            throw new Exception("font " + family + " not found in the game's data");
        }
    }

    static int IndexOf(List<byte> hay, byte[] needle)
    {
        for (int i = 0; i + needle.Length <= hay.Count; i++)
        {
            int k = 0;
            while (k < needle.Length && hay[i + k] == needle[k]) k++;
            if (k == needle.Length) return i;
        }
        return -1;
    }

    // ---- companion page files ------------------------------------------------------------
    // The page lives beside the plugin so it can be edited without restarting the game.

    static readonly string WebRoot = Path.Combine(BepInEx.Paths.PluginPath, "WobblyBridge-web");

    static readonly Dictionary<string, string> Mime = new Dictionary<string, string>
    {
        { ".html", "text/html; charset=utf-8" }, { ".js", "text/javascript" }, { ".css", "text/css" },
        { ".json", "application/json" }, { ".webmanifest", "application/manifest+json" }, { ".svg", "image/svg+xml" }, { ".png", "image/png" },
    };

    static bool TryStaticFile(string path, out byte[] body, out string type)
    {
        body = null; type = null;
        if (path == "/") path = "/index.html";
        string root = Path.GetFullPath(WebRoot);
        string full = Path.GetFullPath(Path.Combine(root, path.TrimStart('/')));
        if (!full.StartsWith(root + Path.DirectorySeparatorChar, StringComparison.Ordinal)) return false;
        if (!Mime.TryGetValue(Path.GetExtension(full).ToLowerInvariant(), out type) || !File.Exists(full)) return false;
        body = File.ReadAllBytes(full);
        return true;
    }

    static readonly FieldInfo MinimapDisabledField =
        typeof(PlayerController).GetField("minimapDisabledHandles", BindingFlags.NonPublic | BindingFlags.Instance);

    static readonly FieldInfo IconAreaField =
        typeof(MinimapIcon).GetField("areaHashCode", BindingFlags.NonPublic | BindingFlags.Instance);

    static readonly FieldInfo IconListField =
        typeof(MinimapIconRenderer).GetField("icons", BindingFlags.NonPublic | BindingFlags.Instance);

    static List<MinimapIcon> Icons()
    {
        var renderer = UnitySingleton<MinimapIconRenderer>.Instance;
        if (!renderer) return new List<MinimapIcon>();
        return (List<MinimapIcon>)IconListField.GetValue(renderer) ?? new List<MinimapIcon>();
    }

    byte[] IconsJson(Dictionary<string, string> q)
    {
        var pc = LocalPlayer(q);
        var sb = new StringBuilder(64 * 1024);
        sb.Append('[');
        bool first = true;
        foreach (var icon in Icons())
        {
            if (!icon) continue;
            if (!first) sb.Append(',');
            first = false;
            var p = icon.GetIconPosition();
            var sprite = icon.GetIconSprite();
            sb.Append("{\"object\":").Append(Q(icon.gameObject.name));
            sb.Append(",\"type\":").Append(Q(icon.GetType().Name));
            sb.Append(",\"x\":").Append(F(p.x)).Append(",\"y\":").Append(F(p.y)).Append(",\"z\":").Append(F(p.z));
            sb.Append(",\"category\":").Append(Q(icon.GetMinimapCategory().ToString()));
            sb.Append(",\"sprite\":").Append(sprite ? Q(sprite.name) : "null");
            sb.Append(",\"scale\":").Append(F(icon.GetIconScale()));
            sb.Append(",\"global\":").Append(icon.IsGlobalVisible() ? "true" : "false");
            sb.Append(",\"area\":").Append(IconAreaField != null ? (int)IconAreaField.GetValue(icon) : 0);
            var owner = icon.GetComponentInParent<PlayerController>();
            if (owner) sb.Append(",\"player\":").Append(Q(owner.GetPlayerName())).Append(",\"self\":").Append(owner == pc ? "true" : "false");
            if (pc)
            {
                bool visible = false;
                try { visible = icon.IsVisible(pc); } catch { }
                sb.Append(",\"visible\":").Append(visible ? "true" : "false");
            }
            try
            {
                var info = icon.GetInfoData();
                if (info != null)
                {
                    string title = info.GetTitle(), description = info.GetDescription();
                    sb.Append(",\"title\":").Append(Q(title)).Append(",\"description\":").Append(Q(description));
                }
            }
            catch { }
            sb.Append('}');
        }
        sb.Append(']');
        return Encoding.UTF8.GetBytes(sb.ToString());
    }

    byte[] SpritePng(Dictionary<string, string> q)
    {
        q.TryGetValue("name", out var name);
        Sprite sprite = null;
        foreach (var icon in Icons())
        {
            if (!icon) continue;
            var s = icon.GetIconSprite();
            if (s && s.name == name) { sprite = s; break; }
        }
        if (!sprite) throw new Exception("no map icon uses a sprite named " + name);
        return CropToPng(sprite.texture, sprite.textureRect);
    }

    // Any sprite the game currently has loaded (HUD, menus, map), for building the companion's
    // look out of the game's own art at run time.
    static Dictionary<string, Sprite> spriteCache;
    static float spriteCacheTime;

    static Dictionary<string, Sprite> LoadedSprites()
    {
        if (spriteCache != null && Time.unscaledTime - spriteCacheTime < 5f) return spriteCache;
        spriteCacheTime = Time.unscaledTime;
        var d = spriteCache = new Dictionary<string, Sprite>();
        foreach (var sp in Resources.FindObjectsOfTypeAll<Sprite>())
            if (sp && sp.texture && !d.ContainsKey(sp.name)) d[sp.name] = sp;
        return d;
    }

    byte[] SpritesJson()
    {
        var sb = new StringBuilder(64 * 1024);
        sb.Append('[');
        bool first = true;
        foreach (var kv in LoadedSprites())
        {
            if (!first) sb.Append(',');
            first = false;
            var r = kv.Value.textureRect;
            var b = kv.Value.border;
            sb.Append("{\"name\":").Append(Q(kv.Key)).Append(",\"texture\":").Append(Q(kv.Value.texture.name));
            sb.Append(",\"w\":").Append((int)r.width).Append(",\"h\":").Append((int)r.height);
            sb.Append(",\"border\":[").Append(F(b.x)).Append(',').Append(F(b.y)).Append(',').Append(F(b.z)).Append(',').Append(F(b.w)).Append("]}");
        }
        sb.Append(']');
        return Encoding.UTF8.GetBytes(sb.ToString());
    }

    byte[] UiSpritePng(Dictionary<string, string> q)
    {
        q.TryGetValue("name", out var name);
        if (name == null || !LoadedSprites().TryGetValue(name, out var sprite)) throw new Exception("no loaded sprite named " + name);
        return CropToPng(sprite.texture, sprite.textureRect);
    }

    // Development aid: the layout of one of the game's UI pieces (object names, sizes, sprites,
    // texts), so the companion can copy how the game builds it. /uitree?type=UIGameplayTimeAndWeather
    byte[] UiTree(Dictionary<string, string> q)
    {
        q.TryGetValue("type", out var typeName);
        var type = typeof(PlayerController).Assembly.GetType(typeName ?? "", false);
        if (type == null) throw new Exception("no game type named " + typeName);
        foreach (var o in Resources.FindObjectsOfTypeAll(type))
        {
            var c = o as Component;
            if (!c || !c.gameObject.scene.IsValid()) continue;
            var root = c.transform;
            for (int i = Int(q, "up", 0); i > 0 && root.parent; i--) root = root.parent;
            var sb = new StringBuilder(8192);
            DumpNode(sb, root, 0, Int(q, "depth", 8));
            return Encoding.UTF8.GetBytes(sb.ToString());
        }
        throw new Exception("no live object of type " + typeName);
    }

    static void DumpNode(StringBuilder sb, Transform t, int depth, int maxDepth)
    {
        sb.Append("{\"name\":").Append(Q(t.name)).Append(",\"active\":").Append(t.gameObject.activeInHierarchy ? "true" : "false");
        if (t is RectTransform r)
        {
            var w = new Vector3[4];
            r.GetWorldCorners(w);
            sb.Append(",\"rect\":[").Append(F(w[0].x)).Append(',').Append(F(w[0].y)).Append(',').Append(F(w[2].x - w[0].x)).Append(',').Append(F(w[2].y - w[0].y)).Append(']');
        }
        var image = t.GetComponent<UnityEngine.UI.Image>();
        if (image)
        {
            sb.Append(",\"sprite\":").Append(image.sprite ? Q(image.sprite.name) : "null");
            sb.Append(",\"imageType\":").Append(Q(image.type.ToString()));
            sb.Append(",\"color\":").Append(Q("#" + ColorUtility.ToHtmlStringRGBA(image.color)));
        }
        var text = t.GetComponent<TMPro.TMP_Text>();
        if (text)
        {
            sb.Append(",\"text\":").Append(Q(text.text)).Append(",\"font\":").Append(Q(text.font ? text.font.name : null));
            sb.Append(",\"fontSize\":").Append(F(text.fontSize)).Append(",\"textColor\":").Append(Q("#" + ColorUtility.ToHtmlStringRGBA(text.color)));
        }
        if (depth < maxDepth && t.childCount > 0)
        {
            sb.Append(",\"children\":[");
            for (int i = 0; i < t.childCount; i++)
            {
                if (i > 0) sb.Append(',');
                DumpNode(sb, t.GetChild(i), depth + 1, maxDepth);
            }
            sb.Append(']');
        }
        sb.Append('}');
    }

    // Game textures are not CPU-readable, so they go through the GPU first.
    static byte[] CropToPng(Texture source, Rect rect)
    {
        var rt = RenderTexture.GetTemporary(source.width, source.height, 0, RenderTextureFormat.ARGB32, RenderTextureReadWrite.sRGB);
        var previous = RenderTexture.active;
        Texture2D tex = null;
        try
        {
            Graphics.Blit(source, rt);
            RenderTexture.active = rt;
            tex = new Texture2D((int)rect.width, (int)rect.height, TextureFormat.RGBA32, false);
            tex.ReadPixels(rect, 0, 0);
            tex.Apply();
            return tex.EncodeToPNG();
        }
        finally
        {
            RenderTexture.active = previous;
            RenderTexture.ReleaseTemporary(rt);
            if (tex) Destroy(tex);
        }
    }

    // ---- http ----------------------------------------------------------------------------

    void Serve()
    {
        while (running)
        {
            TcpClient client;
            try { client = listener.AcceptTcpClient(); }
            catch { if (!running) return; Thread.Sleep(100); continue; }
            ThreadPool.QueueUserWorkItem(_ => Handle(client));
        }
    }

    byte[] OnMainThread(ConcurrentQueue<Job> queue, Func<byte[]> work)
    {
        var job = new Job { Work = work };
        queue.Enqueue(job);
        if (!job.Done.Wait(15000))
        {
            job.Abandoned = true;
            throw new Exception("the game did not answer in 15 s (paused or loading?)");
        }
        if (job.Error != null) throw new Exception(job.Error);
        return job.Result;
    }

    void Handle(TcpClient client)
    {
        try
        {
            using (client)
            {
                client.ReceiveTimeout = 2000;
                client.SendTimeout = 20000;
                var stream = client.GetStream();
                var reader = new StreamReader(stream, Encoding.ASCII);
                string request = reader.ReadLine() ?? "";
                string line, host = "", origin = "";
                while (!string.IsNullOrEmpty(line = reader.ReadLine()))
                {
                    if (line.StartsWith("Host:", StringComparison.OrdinalIgnoreCase)) host = line.Substring(5).Trim();
                    else if (line.StartsWith("Origin:", StringComparison.OrdinalIgnoreCase)) origin = line.Substring(7).Trim();
                }
                string[] parts = request.Split(' ');
                bool post = parts[0] == "POST";
                string target = parts.Length > 1 ? parts[1] : "/";
                int qm = target.IndexOf('?');
                string path = qm < 0 ? target : target.Substring(0, qm);
                var q = ParseQuery(qm < 0 ? "" : target.Substring(qm + 1));
                string type = "application/json";
                string status = "200 OK";
                byte[] body;
                bool dev = devTools.Value;
                try
                {
                    // A web page elsewhere can make the browser call this port under another name
                    // (DNS rebinding); only requests addressed to this machine are answered.
                    if (!(lan.Value ? IsAddressHost(host) : IsLoopbackHost(host))) throw new Exception("this bridge only answers on 127.0.0.1");
                    // Another site's page must not drive the game: a browser names the calling site in Origin.
                    // DevTools also lets a page served from this machine (a dev server) call the bridge.
                    if (origin.Length > 0 && origin != "http://" + host && !(dev && origin.StartsWith("http://") && IsLoopbackHost(origin.Substring(7))))
                        throw new Exception("requests from other sites are refused");
                    if (!dev && (path == "/screenshot.png" || path == "/uitree" || path == "/sprites.json" || path == "/teleport"))
                        throw new Exception("DevTools is off in the bridge config");
                    switch (path)
                    {
                        case "/hello": type = "text/html; charset=utf-8"; body = Encoding.UTF8.GetBytes(Page); break;
                        case "/missions.json": body = OnMainThread(updateJobs, () => MissionsJson(q)); break;
                        case "/waypoint":
                            if (!post) throw new Exception("POST only");
                            body = OnMainThread(updateJobs, () => SetWaypoint(q)); break;
                        case "/hud":
                            if (!post) throw new Exception("POST only");
                            body = SetHudHidden(q); break;
                        case "/mission/todo":
                            if (!post) throw new Exception("POST only");
                            body = OnMainThread(updateJobs, () => SetMissionTodo(q)); break;
                        case "/state":
                        {
                            string json;
                            if (!stateJson.TryGetValue(Int(q, "p", firstLocalId), out json) && !stateJson.TryGetValue(firstLocalId, out json))
                                json = "{\"tick\":0,\"others\":[],\"player\":null}";
                            body = Encoding.UTF8.GetBytes(json); break;
                        }
                        case "/map.json": body = Encoding.UTF8.GetBytes(mapMetaJson); break;
                        case "/icons.json": body = OnMainThread(updateJobs, () => IconsJson(q)); break;
                        case "/map.png": type = "image/png"; body = OnMainThread(updateJobs, () => RenderMap(q)); break;
                        case "/font.ttf": type = "font/ttf"; body = GameFont("Lavi"); break;
                        case "/uitree": body = OnMainThread(updateJobs, () => UiTree(q)); break;
                        case "/sprites.json": body = OnMainThread(updateJobs, SpritesJson); break;
                        case "/teleport":
                            if (!post) throw new Exception("POST only");
                            body = OnMainThread(updateJobs, () =>
                            {
                                var pc = LocalPlayer(q);
                                if (!pc) throw new Exception("no local player");
                                float x = Float(q, "x", float.NaN), y = Float(q, "y", float.NaN), z = Float(q, "z", float.NaN);
                                if (float.IsNaN(x) || float.IsNaN(y) || float.IsNaN(z)) throw new Exception("x, y and z must be numbers");
                                pc.SetPosition(new Vector3(x, y, z));
                                return Ok;
                            }); break;
                        case "/uisprite.png": type = "image/png"; body = OnMainThread(updateJobs, () => UiSpritePng(q)); break;
                        case "/sprite.png": type = "image/png"; body = OnMainThread(updateJobs, () => SpritePng(q)); break;
                        case "/screenshot.png": type = "image/png"; body = OnMainThread(endOfFrameJobs, Screenshot); break;
                        default:
                            if (TryStaticFile(path, out body, out type)) break;
                            if (path == "/") { type = "text/html; charset=utf-8"; body = Encoding.UTF8.GetBytes(Page); break; }
                            type = "application/json"; status = "404 Not Found";
                            body = Encoding.UTF8.GetBytes("{\"error\":\"unknown path\"}"); break;
                    }
                }
                catch (Exception e)
                {
                    type = "application/json";
                    status = "500 Internal Server Error";
                    body = Encoding.UTF8.GetBytes("{\"error\":" + Q(e.Message) + "}");
                }
                string head = "HTTP/1.1 " + status + "\r\nContent-Type: " + type + "\r\nContent-Length: " + body.Length +
                    "\r\nCache-Control: " + (status.StartsWith("200") && (path.EndsWith("sprite.png") || path == "/font.ttf") ? "max-age=3600" : "no-store") + "\r\n" +
                    (dev ? "Access-Control-Allow-Origin: *\r\n" : "") + "Connection: close\r\n\r\n";
                byte[] h = Encoding.ASCII.GetBytes(head);
                stream.Write(h, 0, h.Length);
                stream.Write(body, 0, body.Length);
                stream.Flush();
            }
        }
        catch { }
    }

    static string HostName(string host)
    {
        int colon = host.LastIndexOf(':');
        return colon > 0 && host.IndexOf(']') < colon ? host.Substring(0, colon) : host;
    }

    static bool IsLoopbackHost(string host)
    {
        host = HostName(host);
        return host == "127.0.0.1" || host == "localhost" || host == "[::1]";
    }

    // With AllowLan the page is opened by address; a name could be another site pointed at this device.
    static bool IsAddressHost(string host) =>
        IsLoopbackHost(host) || System.Net.IPAddress.TryParse(HostName(host).Trim('[', ']'), out _);

    static Dictionary<string, string> ParseQuery(string query)
    {
        var d = new Dictionary<string, string>();
        foreach (var pair in query.Split('&'))
        {
            if (pair.Length == 0) continue;
            int eq = pair.IndexOf('=');
            string k = eq < 0 ? pair : pair.Substring(0, eq);
            string v = eq < 0 ? "" : pair.Substring(eq + 1);
            d[Uri.UnescapeDataString(k)] = Uri.UnescapeDataString(v.Replace('+', ' '));
        }
        return d;
    }

    static int Int(Dictionary<string, string> q, string k, int fallback) =>
        q.TryGetValue(k, out var v) && int.TryParse(v, NumberStyles.Integer, CultureInfo.InvariantCulture, out var n) ? n : fallback;

    static float Float(Dictionary<string, string> q, string k, float fallback) =>
        q.TryGetValue(k, out var v) && float.TryParse(v, NumberStyles.Float, CultureInfo.InvariantCulture, out var n)
            && !float.IsNaN(n) && !float.IsInfinity(n) ? n : fallback;

    static string F(float v) => float.IsNaN(v) || float.IsInfinity(v) ? "0" : v.ToString("0.###", CultureInfo.InvariantCulture);

    static string Q(string s)
    {
        if (s == null) return "null";
        var sb = new StringBuilder(s.Length + 2);
        sb.Append('"');
        foreach (char c in s)
        {
            if (c == '"' || c == '\\') sb.Append('\\').Append(c);
            else if (c == '\n') sb.Append("\\n");
            else if (c == '\r') sb.Append("\\r");
            else if (c == '\t') sb.Append("\\t");
            else if (c < 0x20) sb.Append("\\u").Append(((int)c).ToString("x4"));
            else sb.Append(c);
        }
        return sb.Append('"').ToString();
    }

    const string Page = @"<!doctype html><html><head><meta charset=utf-8><title>WobblyBridge</title></head>
<body style='font:18px system-ui;margin:24px'><h1>WobblyBridge is running</h1>
<p>The companion page is missing: the folder <code>BepInEx/plugins/WobblyBridge-web</code> should sit beside the plugin.</p>
<p><a href='/state'>/state</a></p></body></html>";
}
