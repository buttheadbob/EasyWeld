using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Globalization;
using System.IO;
using System.Linq;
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

    // Ten seconds, for a settings file that is broken or open in another program, and for a world whose recipes can't be read
    private const int RetryTicks = 600;

    // Each group works on its own, but only as a whole
    private static readonly Type[][] Patches =
    [
        [typeof(StockpilePatch)],
        [typeof(ProjectionPatch)],
        [typeof(PlacingStartPatch), typeof(PlacingEndPatch), typeof(NewGridPatch), typeof(BlockPlacedPatch)],
    ];

    private static readonly Logger Log = Logger.Create(Name);

    private readonly List<PatchClassProcessor> patches = [];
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
    private int readDelay;
    private int tableDelay;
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
            Log.Error($"Could not read {configPath}. {Name} is off until it can, trying again every ten seconds. Repair the file, delete it and restart the server, or turn {Name} on in the settings. Any change there replaces the file", e);
            config = new EasyWeldConfig { Enabled = false };
            configUnreadable = true;
            readDelay = RetryTicks;
        }
        config.PropertyChanged += OnConfigChanged;
#if PLUGIN_SDK_1_3
        ConfigLookups.Register<EasyWeldConfig>(EasyWeldConfig.ComponentLookup, FindComponents);
#endif

        var harmony = new Harmony(HarmonyId);
        foreach (Type[] group in Patches)
        {
            int working = patches.Count;
            try
            {
                foreach (Type patch in group)
                {
                    PatchClassProcessor processor = harmony.CreateClassProcessor(patch);
                    processor.Patch();
                    patches.Add(processor);
                }
            }
            catch (Exception e)
            {
                foreach (PatchClassProcessor processor in patches.Skip(working))
                    processor.Unpatch();
                patches.RemoveRange(working, patches.Count - working);
                Log.Critical($"Could not change the game for {group[0].Name}, probably after a game update. The rest of {Name} works on", e);
            }
        }
        Log.Info("Loaded");
    }

    public void Update()
    {
        try
        {
            if (saveDelay > 0)
                saveDelay--;
            else
                SaveChangedConfig();
            if (configUnreadable && !configUnsaved && readDelay-- <= 0)
                ReadConfigAgain();
            RefreshTable();
        }
        catch (Exception e)
        {
            Errors.Report("Update failed", e);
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
        SuitCrafter.ForgetWorld();
        foreach (PatchClassProcessor patch in patches)
            patch.Unpatch();
        patches.Clear();
        Errors.Clear();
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
            return;
        }
        if (tableDelay > 0 && config.Enabled && ReferenceEquals(current, session))
        {
            tableDelay--;
            return;
        }
        if (ReferenceEquals(current, session) && !configChanged && current.AssemblerEfficiencyMultiplier.CompareTo(assemblerEfficiency) == 0)
            return;

        // Cleared first, so a change made during the rebuild causes another one
        configChanged = false;
        tableDelay = 0;
        if (!ReferenceEquals(current, session) || !config.Enabled)
            SuitCrafter.Table = null;
        session = current;
        assemblerEfficiency = current.AssemblerEfficiencyMultiplier;
#if PLUGIN_SDK_1_3
        BuildCatalog();
#endif
        if (!config.Enabled)
            return;
        try
        {
            SuitCrafter.Table = ConversionTable.Create(config, assemblerEfficiency, message => Log.Warning(message));
        }
        catch (Exception e)
        {
            // The old table stays in use meanwhile
            configChanged = true;
            tableDelay = RetryTicks;
            Errors.Report("Could not work out what the welders can make, trying again every ten seconds", e);
        }
    }

    private void ForgetWorld()
    {
        SuitCrafter.ForgetWorld();
        session = null;
        tableDelay = 0;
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
            Errors.Report("Could not list the components for the settings", e);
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

    // Into the same object, as Quasar may hold on to it
    private void ReadConfigAgain()
    {
        readDelay = RetryTicks;
        if (!File.Exists(configPath))
            return;
        EasyWeldConfig read;
        try
        {
            read = ConfigStorage.LoadXml<EasyWeldConfig>(configPath);
            if (!File.Exists(configPath))
                return; // removed just now, and then these are the defaults
        }
        catch (Exception)
        {
            return; // logged at the start, and it can go on for days
        }
        config.PropertyChanged -= OnConfigChanged; // these values come from the file, so they aren't saved to it
        config.Enabled = read.Enabled;
        config.OreCost = read.OreCost;
        config.Welder = read.Welder;
        config.EnhancedWelder = read.EnhancedWelder;
        config.ProficientWelder = read.ProficientWelder;
        config.EliteWelder = read.EliteWelder;
        CheckOreCost();
        config.PropertyChanged += OnConfigChanged;
        configUnreadable = false;
        configChanged = true;
        Log.Info("The settings are read now");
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
            saveDelay = RetryTicks;
        }
    }
}
