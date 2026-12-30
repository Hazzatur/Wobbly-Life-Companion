// Wobbly Life Companion: bridge loader. The only part BepInEx loads.
// It starts the bridge core from WobblyBridge-core/core.bin beside this file and swaps in a
// newer core.bin whenever one appears, so the bridge can be rebuilt while the game keeps running.
using System;
using System.IO;
using System.Reflection;
using BepInEx;
using UnityEngine;

[BepInPlugin("hazzatur.wobblybridge", "WobblyBridge", "0.1.0")]
public class WobblyBridgePlugin : BaseUnityPlugin
{
    void Awake()
    {
        // The game destroys BepInEx's manager object shortly after startup, so the loader lives
        // on its own hidden object that scene changes and cleanup passes leave alone.
        var go = new GameObject("WobblyBridgeLoader") { hideFlags = HideFlags.HideAndDontSave };
        DontDestroyOnLoad(go);
        go.AddComponent<WobblyBridgeLoader>().Init(Config, Logger, Path.GetDirectoryName(Info.Location));
    }
}

public class WobblyBridgeLoader : MonoBehaviour
{
    BepInEx.Configuration.ConfigFile config;
    BepInEx.Logging.ManualLogSource log;
    string corePath;
    DateTime loadedStamp;
    GameObject core;
    float nextCheck;

    public void Init(BepInEx.Configuration.ConfigFile config, BepInEx.Logging.ManualLogSource log, string pluginDir)
    {
        this.config = config;
        this.log = log;
        corePath = Path.Combine(pluginDir, "WobblyBridge-core", "core.bin");
    }

    void Update()
    {
        if (Time.unscaledTime < nextCheck) return;
        nextCheck = Time.unscaledTime + 1f;
        try
        {
            if (!File.Exists(corePath)) return;
            var stamp = File.GetLastWriteTimeUtc(corePath);
            if (stamp == loadedStamp) return;
            loadedStamp = stamp;
            if (core) DestroyImmediate(core);   // stops the old core's listener before the new one binds
            var assembly = Assembly.Load(File.ReadAllBytes(corePath));
            var type = assembly.GetType("WobblyBridgeRunner", true);
            core = new GameObject("WobblyBridge") { hideFlags = HideFlags.HideAndDontSave };
            DontDestroyOnLoad(core);
            var runner = core.AddComponent(type);
            type.GetMethod("Init").Invoke(runner, new object[] { config, log });
            log.LogInfo("WobblyBridge core loaded: " + assembly.GetName().Name);
        }
        catch (Exception e)
        {
            log.LogError("WobblyBridge core failed to load: " + e);
        }
    }
}
