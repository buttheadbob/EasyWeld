using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Globalization;
using System.IO;
using System.Reflection;
using System.Runtime.CompilerServices;
using EasyWeld.Patches;
using HarmonyLib;
using PluginSdk.Config;
using PluginSdk.Logging;
using Sandbox.Game.World;
using VRage.FileSystem;
using VRage.Plugins;

// Magnetar compiles the source itself, without the project file
#if !LOCAL_BUILD
[assembly: AssemblyVersion("0.1.0.0")]
[assembly: AssemblyFileVersion("0.1.0.0")]
#endif

namespace EasyWeld;

// ReSharper disable once UnusedType.Global
public sealed class Plugin : IPlugin
{
    public const string Name = "EasyWeld";
    internal const string HarmonyId = "EasyWeld.ServerPlugin";

    // Six times a second: quick enough to place blocks one after another
    private const int StarterPartTicks = 10;

    // Ten seconds, for when another program has the settings file open
    private const int SaveRetryTicks = 600;

    private static readonly Logger Log = Logger.Create(Name);
    private static bool failed;

    private PatchClassProcessor patch;
    private EasyWeldConfig config;
    private string configPath;
    private MySession session;
    private float assemblerEfficiency;
    private volatile bool configChanged;
    private volatile bool configUnsaved;
    private bool configUnreadable;
    private bool saveFailed;
    private float? checkedCost;
    private int saveDelay;
    private int tick;
#if PLUGIN_SDK_1_3
    private volatile ComponentCatalog catalog;
#endif

    // Quasar finds the settings through this public property
    // ReSharper disable once UnusedMember.Global
    public EasyWeldConfig PluginConfig => config;

    [MethodImpl(MethodImplOptions.NoInlining)]
    public void Init(object gameInstance)
    {
        configPath = Path.Combine(MyFileSystem.UserDataPath, Name + ".cfg");
        try
        {
            config = ConfigStorage.LoadXml<EasyWeldConfig>(configPath);
            CheckOreCost();
            if (!File.Exists(configPath))
                SaveConfig();
        }
        catch (Exception e)
        {
            // The unreadable file is left as it is, so the admin can repair it. The defaults could allow more than the admin wants
            Log.Error($"Could not read {configPath}. {Name} is off. Repair the file and restart the server, or turn it on in the settings, which replaces the file", e);
            config = new EasyWeldConfig { Enabled = false };
            configUnreadable = true;
        }
        config.PropertyChanged += OnConfigChanged;
#if PLUGIN_SDK_1_3
        ConfigLookups.Register<EasyWeldConfig>(EasyWeldConfig.ComponentLookup, FindComponents);
#endif

        try
        {
            PatchClassProcessor processor = new Harmony(HarmonyId).CreateClassProcessor(typeof(StockpilePatch));
            processor.Patch();
            patch = processor;
            Log.Info("Loaded");
        }
        catch (Exception e)
        {
            Fail("Patching the game failed, probably after a game update", e);
        }
    }

    public void Update()
    {
        if (saveDelay > 0)
            saveDelay--;
        else
            SaveChangedConfig();
        if (failed)
        {
            ForgetWorld();
            return;
        }
        try
        {
            RefreshTable();
            if (++tick % StarterPartTicks == 0)
                SuitCrafter.MakeStarterParts();
        }
        catch (Exception e)
        {
            Fail("Update failed", e);
        }
    }

    public void Dispose()
    {
        if (config != null)
            config.PropertyChanged -= OnConfigChanged;
        SaveChangedConfig(lastTry: true);
#if PLUGIN_SDK_1_3
        ConfigLookups.Unregister(typeof(EasyWeldConfig), EasyWeldConfig.ComponentLookup);
#endif
        SuitCrafter.Table = null;
        patch?.Unpatch();
    }

    /// <summary>Turns the plugin off until the server restarts. Welding goes on as in the plain game.</summary>
    internal static void Fail(string message, Exception exception)
    {
        failed = true;
        SuitCrafter.Table = null;
        Log.Critical($"{message}. {Name} is off until the server restarts", exception);
    }

    // The file can hold any number, and Quasar passes on what it gets. The table keeps to the range, so a number outside it stays
    // as the admin entered it. Quasar can't even read settings that hold NaN or infinity, so those are replaced
    private void CheckOreCost()
    {
        float cost = config.OreCost;
        bool known = checkedCost is { } last && cost.CompareTo(last) == 0;
        checkedCost = cost;
        if (cost is >= EasyWeldConfig.MinOreCost and <= EasyWeldConfig.MaxOreCost)
            return;
        if (float.IsNaN(cost) || float.IsInfinity(cost))
            config.OreCost = EasyWeldConfig.DefaultOreCost;
        // A failed save is tried again and again, and gets here each time
        if (!known)
            Log.Warning($"OreCost {Text(cost)} is not between {Text(EasyWeldConfig.MinOreCost)} and {Text(EasyWeldConfig.MaxOreCost)}, using {Text(ConversionTable.OreCostOf(config))}");
    }

    private static string Text(float number) => number.ToString(CultureInfo.InvariantCulture);

    private void RefreshTable()
    {
        MySession current = MySession.Static;
        if (current is not { Ready: true })
        {
            ForgetWorld();
            SuitCrafter.Table = null;
            return;
        }
        if (ReferenceEquals(current, session) && !configChanged && current.AssemblerEfficiencyMultiplier.CompareTo(assemblerEfficiency) == 0)
            return;

        // Cleared first, so a change made during the rebuild causes another one
        configChanged = false;
        session = current;
        assemblerEfficiency = current.AssemblerEfficiencyMultiplier;
#if PLUGIN_SDK_1_3
        BuildCatalog();
#endif
        SuitCrafter.Table = config.Enabled
            ? ConversionTable.Create(config, assemblerEfficiency, message => Log.Warning(message))
            : null;
    }

    private void ForgetWorld()
    {
        session = null;
#if PLUGIN_SDK_1_3
        catalog = null;
#endif
    }

#if PLUGIN_SDK_1_3
    // Only the search box needs the catalog, so welding goes on without it
    private void BuildCatalog()
    {
        try
        {
            catalog = ComponentCatalog.FromGame(config, assemblerEfficiency);
        }
        catch (Exception e)
        {
            catalog = null;
            Log.Error("Could not list the components for the settings", e);
        }
    }

    // Quasar calls this from its own thread
    private IEnumerable<LookupItem> FindComponents(string text, int limit)
    {
        foreach ((string subtype, string name, string mod) in catalog?.Search(text, limit) ?? [])
            yield return new LookupItem(subtype, name, mod);
    }
#endif

    // Quasar applies an admin's edits by setting every option, so they are saved together on the next update
    private void OnConfigChanged(object sender, PropertyChangedEventArgs e)
    {
        configChanged = true;
        configUnsaved = true;
    }

    private void SaveChangedConfig(bool lastTry = false)
    {
        if (!configUnsaved)
            return;
        // Cleared first, so a change made during the check or the save causes another one
        configUnsaved = false;
        CheckOreCost();
        SaveConfig(lastTry);
    }

    private void SaveConfig(bool lastTry = false)
    {
        try
        {
            if (configUnreadable && File.Exists(configPath))
                File.Copy(configPath, configPath + ".bak", true);
            ConfigStorage.SaveXml(config, configPath);
            configUnreadable = false;
            if (saveFailed)
                Log.Info("The settings are saved now");
            saveFailed = false;
        }
        catch (Exception e)
        {
            // Not on every try, it can go on failing for days
            if (lastTry || !saveFailed)
                Log.Error($"Could not save {configPath}, {(lastTry ? "the last changes are lost" : "trying again every ten seconds")}", e);
            saveFailed = true;
            configUnsaved = true;
            saveDelay = SaveRetryTicks;
        }
    }
}
