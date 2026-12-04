#if DEVELOPMENT_BUILD && !UNITY_EDITOR
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;
using Unity.Profiling;
using Unity.Profiling.LowLevel.Unsafe;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.SceneManagement;

// Development builds only. Writes to persistentDataPath/PerfLogs:
//   perf_<time>.csv  - one row per frame: frame/CPU/GPU ms, per-system CPU ms, GC, physics, render stats, drop flag and cause.
//   drops_<time>.txt - readable report: every drop event (grouped frames) with its likely cause, plus a per-scene summary on quit.
// Drop flags: DIP = frame over 20 ms (<50 FPS), SEVERE = over 33.3 ms (<30 FPS), HITCH = over 2x the running baseline.
// F9 drops a manual marker (write down what you were doing).
public class PerfLogger : MonoBehaviour
{
    const float FlushInterval = 2f;
    const float DipMs = 20f;
    const float SevereMs = 33.3f;
    const float HitchFactor = 2f;
    const float HitchMinExcessMs = 5f;
    const float LoadGraceSeconds = 2f;
    const float EventGapSeconds = 0.5f;
    const float BaselineAlpha = 0.02f;

    // System label -> profiler markers summed into it. Missing markers are skipped and listed in the CSV header.
    static readonly (string label, string[] markers)[] SystemDefs =
    {
        ("scripts",   new[] { "Update.ScriptRunBehaviourUpdate", "PreLateUpdate.ScriptRunBehaviourLateUpdate", "FixedUpdate.ScriptRunBehaviourFixedUpdate", "Update.ScriptRunDelayedDynamicFrameRate", "PreUpdate.SendMouseEvents" }),
        ("physics",   new[] { "FixedUpdate.PhysicsFixedUpdate", "PreLateUpdate.UpdateRigidbodyInterpolation" }),
        ("animation", new[] { "PreLateUpdate.DirectorUpdateAnimationBegin", "PreLateUpdate.DirectorUpdateAnimationEnd" }),
        ("ai",        new[] { "PreUpdate.AIUpdate" }),
        ("particles", new[] { "PreLateUpdate.ParticleSystemBeginUpdateAll", "PostLateUpdate.ParticleSystemEndUpdateAll" }),
        ("ui",        new[] { "PostLateUpdate.PlayerUpdateCanvases", "PostLateUpdate.PlayerEmitCanvasGeometry", "PreLateUpdate.UIElementsUpdatePanels" }),
        ("render",    new[] { "PostLateUpdate.FinishFrameRendering", "PostLateUpdate.UpdateAllRenderers", "PostLateUpdate.UpdateAllSkinnedMeshes" }),
        ("audio",     new[] { "PostLateUpdate.UpdateAudio" }),
        ("gpuWait",   new[] { "Gfx.WaitForPresentOnGfxThread", "Gfx.WaitForRenderThread", "DXGI.WaitOnSwapChain", "GfxDeviceD3D12.WaitForLastPresent" }),
        ("terrainDetails", new[] { "Terrain.Details.Render" }),
        ("gc",        new[] { "GC.Collect" }),
        ("shaderCompile", new[] { "Shader.CreateGPUProgram", "CreateGPUProgram" }),
        ("instantiate", new[] { "Instantiate", "Loading.AwakeFromLoad" }),
    };

    class SystemStat
    {
        public string label;
        public readonly List<ProfilerRecorder> recorders = new List<ProfilerRecorder>();
        public readonly List<string> missing = new List<string>();
        public double ms, baseline;
        public double eventExcess;
        public double sceneExcess;
    }

    class DropEvent
    {
        public float start, last;
        public int frames, severeFrames, fixedStepsMax, gcCollects;
        public double worstMs, sumMs, gpuExcess, gpuWorst;
        public string flags = "";
        public string markers = "";
        public long goCount, bodies;
    }

    readonly StringBuilder buffer = new StringBuilder(1 << 16);
    readonly FrameTiming[] timings = new FrameTiming[1];
    readonly List<SystemStat> systems = new List<SystemStat>();
    readonly Dictionary<string, Dictionary<string, double>> sceneCauseMs = new Dictionary<string, Dictionary<string, double>>();
    readonly Dictionary<string, int[]> sceneFlagCounts = new Dictionary<string, int[]>(); // dip, severe, hitch, events, frames
    StreamWriter writer, dropWriter;
    float lastFlush, sceneLoadedAt;
    int markerCount, fixedStepsThisFrame, lastGcCount;
    int markerRetries;
    string pendingMarker = "";
    string sceneName = "";
    double baselineMs = 7, baselineGpu;
    DropEvent current;

    ProfilerRecorder gcAlloc, usedMemory, drawCalls, batches, setPass, triangles, goCount, dynBodies, kinBodies;

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.BeforeSceneLoad)]
    static void Create()
    {
        var go = new GameObject("[PerfLogger]");
        DontDestroyOnLoad(go);
        go.AddComponent<PerfLogger>();
    }

    void Awake()
    {
        UncapFrameRate();

        string dir = Path.Combine(Application.persistentDataPath, "PerfLogs");
        Directory.CreateDirectory(dir);
        string stamp = DateTime.Now.ToString("yyyyMMdd_HHmmss");
        string path = Path.Combine(dir, "perf_" + stamp + ".csv");
        writer = new StreamWriter(path, false, new UTF8Encoding(false));
        dropWriter = new StreamWriter(Path.Combine(dir, "drops_" + stamp + ".txt"), false, new UTF8Encoding(false));

        BuildSystemRecorders();

        string header = HardwareHeader();
        writer.Write(header);
        writer.WriteLine("# missing markers: " + MissingMarkers());
        writer.Write("time,frame,scene,frameMs,cpuMs,cpuMainMs,cpuRenderMs,gpuMs,gcAllocKB,usedMemMB,drawCalls,batches,setPass,trisK");
        foreach (var s in systems) writer.Write("," + s.label + "Ms");
        writer.WriteLine(",fixedSteps,gcCollect,gameObjects,dynBodies,kinBodies,flag,cause,marker");

        dropWriter.Write(header);
        dropWriter.WriteLine("# DIP >" + DipMs + "ms (<50fps), SEVERE >" + SevereMs + "ms (<30fps), HITCH >" + HitchFactor + "x baseline. Causes = systems that ran longest above their own baseline.");
        dropWriter.WriteLine();
        dropWriter.Flush();
        Debug.Log("[PerfLogger] writing " + path);

        gcAlloc = ProfilerRecorder.StartNew(ProfilerCategory.Memory, "GC Allocated In Frame");
        usedMemory = ProfilerRecorder.StartNew(ProfilerCategory.Memory, "Total Used Memory");
        goCount = ProfilerRecorder.StartNew(ProfilerCategory.Memory, "Game Object Count");
        drawCalls = ProfilerRecorder.StartNew(ProfilerCategory.Render, "Draw Calls Count");
        batches = ProfilerRecorder.StartNew(ProfilerCategory.Render, "Batches Count");
        setPass = ProfilerRecorder.StartNew(ProfilerCategory.Render, "SetPass Calls Count");
        triangles = ProfilerRecorder.StartNew(ProfilerCategory.Render, "Triangles Count");
        dynBodies = ProfilerRecorder.StartNew(ProfilerCategory.Physics, "Active Dynamic Bodies");
        kinBodies = ProfilerRecorder.StartNew(ProfilerCategory.Physics, "Active Kinematic Bodies");

        lastGcCount = GC.CollectionCount(0);
        SceneManager.activeSceneChanged += OnSceneChanged;
        sceneName = SceneManager.GetActiveScene().name;
        sceneLoadedAt = Time.realtimeSinceStartup;
    }

    void BuildSystemRecorders()
    {
        var handles = new List<ProfilerRecorderHandle>();
        ProfilerRecorderHandle.GetAvailable(handles);
        var byName = new Dictionary<string, ProfilerRecorderHandle>();
        foreach (var h in handles)
        {
            string n = ProfilerRecorderHandle.GetDescription(h).Name;
            if (!byName.ContainsKey(n)) byName[n] = h;
        }

        foreach (var def in SystemDefs)
        {
            var s = new SystemStat { label = def.label };
            foreach (string m in def.markers)
            {
                if (byName.TryGetValue(m, out var h)) s.recorders.Add(new ProfilerRecorder(h, 1, ProfilerRecorderOptions.Default));
                else s.missing.Add(m);
            }
            systems.Add(s);
        }
    }

    // Some markers only register after first use (shader compile, GC); try again on every scene change.
    void RetryMissingMarkers()
    {
        if (!systems.Exists(s => s.missing.Count > 0)) return;
        var handles = new List<ProfilerRecorderHandle>();
        ProfilerRecorderHandle.GetAvailable(handles);
        var byName = new Dictionary<string, ProfilerRecorderHandle>();
        foreach (var h in handles)
        {
            string n = ProfilerRecorderHandle.GetDescription(h).Name;
            if (!byName.ContainsKey(n)) byName[n] = h;
        }
        foreach (var s in systems)
            for (int i = s.missing.Count - 1; i >= 0; i--)
                if (byName.TryGetValue(s.missing[i], out var h))
                {
                    s.recorders.Add(new ProfilerRecorder(h, 1, ProfilerRecorderOptions.Default));
                    s.missing.RemoveAt(i);
                }
    }

    string MissingMarkers()
    {
        var sb = new StringBuilder();
        foreach (var s in systems) foreach (var m in s.missing) sb.Append(m).Append(' ');
        return sb.Length == 0 ? "none" : sb.ToString();
    }

    static string HardwareHeader()
    {
        var res = Screen.currentResolution;
        var sb = new StringBuilder();
        sb.AppendLine("# cpu=" + SystemInfo.processorType + " cores=" + SystemInfo.processorCount);
        sb.AppendLine("# gpu=" + SystemInfo.graphicsDeviceName + " vram=" + SystemInfo.graphicsMemorySize + "MB api=" + SystemInfo.graphicsDeviceType);
        sb.AppendLine("# ram=" + SystemInfo.systemMemorySize + "MB os=" + SystemInfo.operatingSystem);
        sb.AppendLine("# screen=" + Screen.width + "x" + Screen.height + " refresh=" + res.refreshRateRatio.value.ToString("0.##", CultureInfo.InvariantCulture) + " mode=" + Screen.fullScreenMode + " quality=" + QualitySettings.names[QualitySettings.GetQualityLevel()]);
        sb.AppendLine("# unity=" + Application.unityVersion + " version=" + Application.version + " frameTimingStats=" + FrameTimingManager.IsFeatureEnabled());
        return sb.ToString();
    }

    void OnSceneChanged(Scene from, Scene to)
    {
        CloseEvent();
        sceneName = to.name;
        sceneLoadedAt = Time.realtimeSinceStartup;
        pendingMarker += "SCENE:" + to.name + " ";
        UncapFrameRate();
        RetryMissingMarkers();
    }

    static void UncapFrameRate()
    {
        QualitySettings.vSyncCount = 0;
        Application.targetFrameRate = -1;
    }

    void FixedUpdate() => fixedStepsThisFrame++;

    void Update()
    {
        var kb = Keyboard.current;
        if (kb != null && kb.f9Key.wasPressedThisFrame)
        {
            markerCount++;
            pendingMarker += "MARK" + markerCount + " ";
            Debug.Log("[PerfLogger] marker " + markerCount + " at " + Time.realtimeSinceStartup.ToString("0.00", CultureInfo.InvariantCulture));
        }
    }

    // Recorder values and unscaledDeltaTime both describe the previous, completed frame here.
    void LateUpdate()
    {
        // Player-loop markers register only after the first frames run, so keep looking for a while.
        if (markerRetries < 30 && Time.frameCount % 60 == 0)
        {
            markerRetries++;
            RetryMissingMarkers();
        }

        FrameTimingManager.CaptureFrameTimings();
        double cpu = 0, cpuMain = 0, cpuRender = 0, gpu = 0;
        if (FrameTimingManager.GetLatestTimings(1, timings) > 0)
        {
            cpu = timings[0].cpuFrameTime;
            cpuMain = timings[0].cpuMainThreadFrameTime;
            cpuRender = timings[0].cpuRenderThreadFrameTime;
            gpu = timings[0].gpuFrameTime;
        }

        foreach (var s in systems)
        {
            long ns = 0;
            foreach (var r in s.recorders) ns += r.LastValue;
            s.ms = ns / 1e6;
        }

        float now = Time.realtimeSinceStartup;
        double frameMs = Time.unscaledDeltaTime * 1000.0;
        int gcNow = GC.CollectionCount(0);
        bool gcCollected = gcNow != lastGcCount;
        lastGcCount = gcNow;
        int fixedSteps = fixedStepsThisFrame;
        fixedStepsThisFrame = 0;

        string flag = Classify(frameMs, now);
        string cause = "";
        if (flag.Length > 0)
        {
            cause = TopCauses(gpu, gcCollected, fixedSteps, 3, true);
            TrackEvent(now, frameMs, gpu, flag, fixedSteps, gcCollected);
        }
        else
        {
            UpdateBaselines(frameMs, gpu);
            if (current != null && now - current.last > EventGapSeconds) CloseEvent();
        }
        CountFrame(flag);

        var ci = CultureInfo.InvariantCulture;
        buffer.Append(now.ToString("0.000", ci)).Append(',')
              .Append(Time.frameCount).Append(',')
              .Append(sceneName).Append(',')
              .Append(frameMs.ToString("0.00", ci)).Append(',')
              .Append(cpu.ToString("0.00", ci)).Append(',')
              .Append(cpuMain.ToString("0.00", ci)).Append(',')
              .Append(cpuRender.ToString("0.00", ci)).Append(',')
              .Append(gpu.ToString("0.00", ci)).Append(',')
              .Append((gcAlloc.LastValue / 1024.0).ToString("0.0", ci)).Append(',')
              .Append(usedMemory.LastValue / (1024 * 1024)).Append(',')
              .Append(drawCalls.LastValue).Append(',')
              .Append(batches.LastValue).Append(',')
              .Append(setPass.LastValue).Append(',')
              .Append(triangles.LastValue / 1000);
        foreach (var s in systems) buffer.Append(',').Append(s.ms.ToString("0.00", ci));
        buffer.Append(',').Append(fixedSteps)
              .Append(',').Append(gcCollected ? 1 : 0)
              .Append(',').Append(goCount.LastValue)
              .Append(',').Append(dynBodies.LastValue)
              .Append(',').Append(kinBodies.LastValue)
              .Append(',').Append(flag)
              .Append(',').Append(cause)
              .Append(',').Append(pendingMarker.Trim()).Append('\n');
        if (pendingMarker.Length > 0 && current != null) current.markers += pendingMarker;
        pendingMarker = "";

        if (now - lastFlush > FlushInterval) Flush();
    }

    string Classify(double frameMs, float now)
    {
        bool loading = now - sceneLoadedAt < LoadGraceSeconds;
        string f = "";
        if (frameMs > SevereMs) f = "SEVERE";
        else if (frameMs > DipMs) f = "DIP";
        else if (frameMs > baselineMs * HitchFactor && frameMs - baselineMs > HitchMinExcessMs) f = "HITCH";
        if (f.Length > 0 && loading) f = "LOAD_" + f;
        return f;
    }

    void UpdateBaselines(double frameMs, double gpu)
    {
        baselineMs += (frameMs - baselineMs) * BaselineAlpha;
        baselineGpu += (gpu - baselineGpu) * BaselineAlpha;
        foreach (var s in systems) s.baseline += (s.ms - s.baseline) * BaselineAlpha;
    }

    // Ranks systems by how far above their own baseline they ran this frame. GPU counts as a system too.
    string TopCauses(double gpu, bool gcCollected, int fixedSteps, int count, bool accumulate)
    {
        var list = new List<(string, double)>();
        foreach (var s in systems)
        {
            if (s.label == "gpuWait") continue; // reported through "gpu" instead
            double ex = s.ms - s.baseline;
            if (accumulate) { s.eventExcess += Math.Max(0, ex); s.sceneExcess += Math.Max(0, ex); }
            list.Add((s.label, ex));
        }
        list.Add(("gpu", gpu - baselineGpu));
        list.Sort((a, b) => b.Item2.CompareTo(a.Item2));

        var sb = new StringBuilder();
        for (int i = 0; i < Math.Min(count, list.Count); i++)
        {
            if (list[i].Item2 < 0.5) break;
            if (sb.Length > 0) sb.Append(' ');
            sb.Append(list[i].Item1).Append('+').Append(list[i].Item2.ToString("0.0", CultureInfo.InvariantCulture));
        }
        if (gcCollected) sb.Append(sb.Length > 0 ? " " : "").Append("GC");
        if (fixedSteps > 2) sb.Append(sb.Length > 0 ? " " : "").Append("fixedx").Append(fixedSteps);
        return sb.Length == 0 ? "unknown" : sb.ToString();
    }

    void TrackEvent(float now, double frameMs, double gpu, string flag, int fixedSteps, bool gcCollected)
    {
        if (current != null && now - current.last > EventGapSeconds) CloseEvent();
        if (current == null) current = new DropEvent { start = now };

        current.last = now;
        current.frames++;
        current.sumMs += frameMs;
        if (frameMs > current.worstMs) current.worstMs = frameMs;
        if (frameMs > SevereMs) current.severeFrames++;
        current.gpuExcess += Math.Max(0, gpu - baselineGpu);
        current.gpuWorst = Math.Max(current.gpuWorst, gpu);
        current.fixedStepsMax = Math.Max(current.fixedStepsMax, fixedSteps);
        if (gcCollected) current.gcCollects++;
        if (!current.flags.Contains(flag)) current.flags += flag + " ";
        current.goCount = goCount.LastValue;
        current.bodies = dynBodies.LastValue;

        var bucket = GetSceneCause(sceneName);
        bucket.TryGetValue("gpu", out double g);
        bucket["gpu"] = g + Math.Max(0, gpu - baselineGpu);
    }

    void CloseEvent()
    {
        if (current == null) return;
        var e = current;
        current = null;
        var ci = CultureInfo.InvariantCulture;

        var ranked = new List<(string, double)>();
        foreach (var s in systems)
        {
            if (s.label != "gpuWait") ranked.Add((s.label, s.eventExcess));
            s.eventExcess = 0;
        }
        ranked.Add(("gpu", e.gpuExcess));
        ranked.Sort((a, b) => b.Item2.CompareTo(a.Item2));

        var causes = new StringBuilder();
        for (int i = 0; i < 3 && i < ranked.Count; i++)
        {
            if (ranked[i].Item2 < 0.5) break;
            causes.Append(ranked[i].Item1).Append(" +").Append((ranked[i].Item2 / e.frames).ToString("0.0", ci)).Append("ms/frame  ");
        }
        if (e.gcCollects > 0) causes.Append("GC x").Append(e.gcCollects).Append("  ");
        if (e.fixedStepsMax > 2) causes.Append("fixed steps up to ").Append(e.fixedStepsMax).Append("  ");

        var sceneBucket = GetSceneCause(sceneName);
        foreach (var s in systems)
        {
            if (s.label == "gpuWait") continue;
            sceneBucket.TryGetValue(s.label, out double v);
            sceneBucket[s.label] = v + s.sceneExcess;
            s.sceneExcess = 0;
        }
        GetSceneCounts(sceneName)[3]++;

        dropWriter.WriteLine(
            "[" + e.start.ToString("0.00", ci) + "s] " + sceneName +
            "  " + e.flags.Trim() +
            "  frames=" + e.frames + " (" + e.severeFrames + " under 30fps)" +
            "  lasted=" + ((e.last - e.start) * 1000).ToString("0", ci) + "ms" +
            "  worst=" + e.worstMs.ToString("0.0", ci) + "ms (" + (1000 / e.worstMs).ToString("0", ci) + "fps)" +
            "  avg=" + (e.sumMs / e.frames).ToString("0.0", ci) + "ms" +
            "  baseline=" + baselineMs.ToString("0.0", ci) + "ms" +
            "  gpuWorst=" + e.gpuWorst.ToString("0.0", ci) + "ms" +
            "  objects=" + e.goCount + " bodies=" + e.bodies +
            "  cause: " + (causes.Length == 0 ? "unknown" : causes.ToString().Trim()) +
            (e.markers.Length > 0 ? "  markers: " + e.markers.Trim() : ""));
    }

    Dictionary<string, double> GetSceneCause(string scene)
    {
        if (!sceneCauseMs.TryGetValue(scene, out var d)) sceneCauseMs[scene] = d = new Dictionary<string, double>();
        return d;
    }

    int[] GetSceneCounts(string scene)
    {
        if (!sceneFlagCounts.TryGetValue(scene, out var c)) sceneFlagCounts[scene] = c = new int[5];
        return c;
    }

    void CountFrame(string flag)
    {
        var c = GetSceneCounts(sceneName);
        c[4]++;
        if (flag.EndsWith("SEVERE")) c[1]++;
        else if (flag.EndsWith("DIP")) c[0]++;
        else if (flag.EndsWith("HITCH")) c[2]++;
    }

    void WriteSummary()
    {
        if (dropWriter == null) return;
        var ci = CultureInfo.InvariantCulture;
        dropWriter.WriteLine();
        dropWriter.WriteLine("===== SUMMARY =====");
        dropWriter.WriteLine("markers never found (their system column stays 0): " + MissingMarkers());
        foreach (var kv in sceneFlagCounts)
        {
            var c = kv.Value;
            dropWriter.Write(kv.Key + ": frames=" + c[4] + " dips=" + c[0] + " severe=" + c[1] + " hitches=" + c[2] + " events=" + c[3] + "  total excess ms by cause: ");
            if (sceneCauseMs.TryGetValue(kv.Key, out var d))
            {
                var list = new List<KeyValuePair<string, double>>(d);
                list.Sort((a, b) => b.Value.CompareTo(a.Value));
                foreach (var p in list) if (p.Value >= 1) dropWriter.Write(p.Key + "=" + p.Value.ToString("0", ci) + " ");
            }
            dropWriter.WriteLine();
        }
    }

    void Flush()
    {
        lastFlush = Time.realtimeSinceStartup;
        if (writer != null && buffer.Length > 0)
        {
            writer.Write(buffer);
            writer.Flush();
            buffer.Clear();
        }
        dropWriter?.Flush();
    }

    void OnApplicationQuit() => Close();
    void OnDestroy() => Close();

    void Close()
    {
        if (writer == null) return;
        SceneManager.activeSceneChanged -= OnSceneChanged;
        CloseEvent();
        Flush();
        WriteSummary();
        writer.Dispose();
        writer = null;
        dropWriter.Dispose();
        dropWriter = null;
        gcAlloc.Dispose(); usedMemory.Dispose(); goCount.Dispose(); drawCalls.Dispose();
        batches.Dispose(); setPass.Dispose(); triangles.Dispose(); dynBodies.Dispose(); kinBodies.Dispose();
        foreach (var s in systems) foreach (var r in s.recorders) r.Dispose();
    }
}
#endif
