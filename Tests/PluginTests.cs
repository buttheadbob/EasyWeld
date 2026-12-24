using System;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using EasyWeld.Patches;
using HarmonyLib;
using PluginSdk.Commands;
using PluginSdk.Config;
using PluginSdk.Logging;
using Sandbox.Game.Entities.Cube;
using Sandbox.Game.Weapons;
using VRage.FileSystem;
using VRage.Game.ModAPI;
using Xunit;

namespace EasyWeld.Tests;

[Collection("Game")] // the log and the game's own state are shared
public sealed class PluginTests : IDisposable
{
    private readonly string folder = Directory.CreateDirectory(Path.Combine(Path.GetTempPath(), "EasyWeldTests" + Path.GetRandomFileName())).FullName;
    private readonly string path;
    private readonly Plugin plugin = new();

    public PluginTests()
    {
        path = Path.Combine(folder, "EasyWeld.cfg");
        MyFileSystem.Reset();
        MyFileSystem.Init(folder, folder);
    }

    public void Dispose()
    {
        plugin.Dispose();
        MyFileSystem.Reset();
        Directory.Delete(folder, true);
    }

    [Fact]
    public void ChangedSettingsAreSavedTogetherOnTheNextUpdate()
    {
        plugin.Init(null);
        Assert.True(File.Exists(path));

        File.Delete(path);
        plugin.PluginConfig.OreCost = 2;
        plugin.PluginConfig.EliteWelder = ["Detector"];
        Assert.False(File.Exists(path));
        plugin.Update();
        EasyWeldConfig saved = ConfigStorage.LoadXml<EasyWeldConfig>(path);
        Assert.Equal(2, saved.OreCost);
        Assert.Equal(["Detector"], saved.EliteWelder);

        File.Delete(path);
        plugin.Update();
        Assert.False(File.Exists(path)); // nothing changed since

        plugin.PluginConfig.OreCost = 3;
        plugin.Dispose();
        Assert.Equal(3, ConfigStorage.LoadXml<EasyWeldConfig>(path).OreCost);
    }

    [Theory]
    [InlineData("NaN", EasyWeldConfig.DefaultOreCost)]
    [InlineData("INF", EasyWeldConfig.DefaultOreCost)]
    [InlineData("-INF", EasyWeldConfig.DefaultOreCost)]
    [InlineData("0", 0)] // the table uses 1.5 and 100 for these two
    [InlineData("1000", 1000)]
    public void AnOreCostThatIsNoNumberIsReplaced(string value, float expected)
    {
        string text = $"<EasyWeldConfig><OreCost>{value}</OreCost></EasyWeldConfig>";
        File.AppendAllText(path, text);
        var messages = new List<string>();
        void Listen(LogEntry entry) => messages.Add(entry.Message);
        Logger.EntryEmitted += Listen;
        try
        {
            plugin.Init(null);
        }
        finally
        {
            Logger.EntryEmitted -= Listen;
        }
        Assert.Single(messages, m => m.StartsWith("OreCost ", StringComparison.Ordinal) && m.Contains(" is not between 1.5 and 100, using ", StringComparison.Ordinal));
        Assert.Equal(expected, plugin.PluginConfig.OreCost);
        Assert.Contains("\"values\"", ConfigStorage.SaveJson(plugin.PluginConfig), StringComparison.Ordinal); // what Quasar reads
        plugin.Update();
        Assert.Equal(text, File.ReadAllText(path));
    }

    [Fact]
    public void AnUnreadableFileTurnsThePluginOffAndIsLeftAsItIs()
    {
        const string text = "<EasyWeldConfig><Enabled>true</Enabled><OreCost>2</EasyWeldConfig>";
        File.AppendAllText(path, text);
        plugin.Init(null);
        plugin.Update();
        Assert.False(plugin.PluginConfig.Enabled);
        Assert.Equal(text, File.ReadAllText(path));

        plugin.PluginConfig.Enabled = true; // an admin turns it on in Quasar
        plugin.Update();
        Assert.True(ConfigStorage.LoadXml<EasyWeldConfig>(path).Enabled);
        Assert.Equal(text, File.ReadAllText(path + ".bak"));
    }

    [Theory]
    [InlineData(1000, 1000)]
    [InlineData(float.PositiveInfinity, EasyWeldConfig.DefaultOreCost)]
    public void AnOreCostThatIsNoNumberIsReplacedWhenItIsSetToo(float value, float expected)
    {
        plugin.Init(null);
        plugin.PluginConfig.OreCost = value;
        plugin.Update();
        Assert.Equal(expected, plugin.PluginConfig.OreCost);
        Assert.Equal(expected, ConfigStorage.LoadXml<EasyWeldConfig>(path).OreCost);
    }

    [Fact]
    public void SettingsAreSavedTenSecondsLaterWhenThatFails()
    {
        plugin.Init(null);
        plugin.PluginConfig.OreCost = 5;
        File.Delete(path);
        Directory.CreateDirectory(path); // nothing can be saved over a folder
        plugin.Update();
        Directory.Delete(path);

        for (int i = 0; i < 600; i++)
            plugin.Update();
        Assert.False(File.Exists(path));
        plugin.Update();
        Assert.Equal(5, ConfigStorage.LoadXml<EasyWeldConfig>(path).OreCost);
    }

    [Fact]
    public void AFileThatIsRepairedBetweenTwoTriesIsKeptToo()
    {
        File.AppendAllText(path, "<EasyWeldConfig>");
        plugin.Init(null);
        plugin.PluginConfig.OreCost = 5;
        Directory.CreateDirectory(path + ".tmp"); // the settings are written there first
        plugin.Update();
        Directory.Delete(path + ".tmp");

        const string repaired = "<EasyWeldConfig><OreCost>7</OreCost></EasyWeldConfig>";
        File.Delete(path);
        File.AppendAllText(path, repaired);
        for (int i = 0; i <= 600; i++)
            plugin.Update();
        Assert.Equal(5, ConfigStorage.LoadXml<EasyWeldConfig>(path).OreCost);
        Assert.Equal(repaired, File.ReadAllText(path + ".bak"));
    }

    [Fact]
    public void AFailedSaveIsLoggedOnceUntilOneWorks()
    {
        var messages = new List<string>();
        void Listen(LogEntry entry) => messages.Add(entry.Message);
        Logger.EntryEmitted += Listen;
        try
        {
            plugin.Init(null);
            plugin.PluginConfig.OreCost = 1000;
            File.Delete(path);
            Directory.CreateDirectory(path);
            for (int i = 0; i < 2000; i++)
                plugin.Update();
            Directory.Delete(path);
            for (int i = 0; i <= 600; i++)
                plugin.Update();
        }
        finally
        {
            Logger.EntryEmitted -= Listen;
        }
        Assert.Single(messages, m => m.StartsWith("Could not save", StringComparison.Ordinal));
        Assert.Single(messages, m => m == "The settings are saved now");
        Assert.Single(messages, m => m.StartsWith("OreCost 1000 is not between 1.5 and 100, using 100", StringComparison.Ordinal));
    }

    [Fact]
    public void ARepairedFileIsReadWithoutARestart()
    {
        File.AppendAllText(path, "<EasyWeldConfig>");
        plugin.Init(null);
        for (int i = 0; i <= 600; i++)
            plugin.Update();
        Assert.False(plugin.PluginConfig.Enabled);

        var repaired = new EasyWeldConfig
        {
            OreCost = 7, Welder = ["Girder"], EnhancedWelder = ["Motor"], ProficientWelder = ["SolarCell"], EliteWelder = ["Detector"],
        };
        File.Delete(path);
        ConfigStorage.SaveXml(repaired, path);
        File.AppendAllText(path, "<!-- by hand -->");
        string text = File.ReadAllText(path);
        EasyWeldConfig config = plugin.PluginConfig;
        for (int i = 0; i < 590; i++)
            plugin.Update();
        Assert.False(config.Enabled); // the last try is less than ten seconds ago
        PrivateField("configChanged").SetValue(plugin, false);
        for (int i = 0; i <= 10; i++)
            plugin.Update();
        Assert.True((bool)PrivateField("configChanged").GetValue(plugin)); // so the recipes follow
        Assert.Same(config, plugin.PluginConfig); // Quasar may hold on to it
        Assert.Equal(ConfigStorage.SaveJson(repaired), ConfigStorage.SaveJson(config)); // every setting
        plugin.Update();
        Assert.Equal(text, File.ReadAllText(path));
        Assert.False(File.Exists(path + ".bak"));

        config.OreCost = 8; // Quasar can change the settings again
        plugin.Update();
        Assert.Equal(8, ConfigStorage.LoadXml<EasyWeldConfig>(path).OreCost);
    }

    [Fact]
    public void SettingsAreSavedAfterAnUnreadableFileIsDeleted()
    {
        File.AppendAllText(path, "<EasyWeldConfig>");
        plugin.Init(null);
        File.Delete(path);
        plugin.PluginConfig.OreCost = 5;
        plugin.Update();
        Assert.Equal(5, ConfigStorage.LoadXml<EasyWeldConfig>(path).OreCost);
    }

    [Fact]
    public void TheGameIsPatchedUntilThePluginIsUnloaded()
    {
        MethodBase[] changed =
        [
            AccessTools.Method(typeof(MySlimBlock), nameof(MySlimBlock.MoveItemsToConstructionStockpile)),
            AccessTools.Method(typeof(MyWelder), nameof(MyWelder.Shoot)),
            BlockPlacedPatch.TargetMethod(),
        ];
        plugin.Init(null);
        Assert.All(changed, method => Assert.Equal(Plugin.HarmonyId, Assert.Single(Harmony.GetPatchInfo(method).Postfixes).owner));
        Assert.Single(Harmony.GetPatchInfo(BlockPlacedPatch.TargetMethod()).Prefixes);
        plugin.Dispose();
        Assert.All(changed, method => Assert.Empty(Harmony.GetPatchInfo(method).Postfixes));
        Assert.Empty(Harmony.GetPatchInfo(BlockPlacedPatch.TargetMethod()).Prefixes);
    }

    [Fact]
    public void NothingIsLeftAfterThePluginIsUnloaded()
    {
        plugin.Init(null);
        SuitCrafter.Table = ConversionTable.Create(new EasyWeldConfig(), Recipes.Refinery, Recipes.Find, _ => 3, [], _ => { });
        SuitCrafter.ToggleParts(1);
        plugin.Dispose();
        Assert.Null(SuitCrafter.Table);
        Assert.Empty(SuitCrafter.KeepingParts);

        File.Delete(path);
        plugin.PluginConfig.OreCost = 5;
        plugin.Dispose(); // saves what changed
        Assert.False(File.Exists(path));
    }

    [Fact]
    public void EveryPlayerCanSwitchTheirPartsOnAndOffInChat()
    {
        var host = new Host();
        ICommandRegistrar before = ServerCommands.Registrar;
        ServerCommands.Registrar = host;
        try
        {
            plugin.Init(null);
        }
        finally
        {
            ServerCommands.Registrar = before;
        }
        var chat = new CommandDispatcher(host.Commands);
        var replies = new Replies();
        chat.Handle("!easyweld", new CommandCaller(1, 0, "Player", MyPromoteLevel.None), replies);
        Assert.Contains("switched off", Assert.Single(replies.Texts), StringComparison.Ordinal); // no world yet
        Assert.Empty(SuitCrafter.KeepingParts);

        replies.Texts.Clear();
        SuitCrafter.Table = ConversionTable.Create(new EasyWeldConfig(), Recipes.Refinery, Recipes.Find, _ => 3, [], _ => { });
        Assert.True(chat.Handle("!easyweld", new CommandCaller(1, 0, "Player", MyPromoteLevel.None), replies));
        Assert.Equal(1ul, Assert.Single(SuitCrafter.KeepingParts));
        chat.Handle("!easyweld", new CommandCaller(2, 0, "Other", MyPromoteLevel.None), replies);
        chat.Handle("!easyweld", new CommandCaller(1, 0, "Player", MyPromoteLevel.None), replies);
        Assert.Equal(2ul, Assert.Single(SuitCrafter.KeepingParts));
        Assert.Equal(["On", "On", "Off"], replies.Texts.ConvertAll(text => text.Split('.')[0]));
        SuitCrafter.ForgetWorld();
        Assert.Empty(SuitCrafter.KeepingParts);
    }

    private sealed class Host : ICommandRegistrar
    {
        public CommandRegistry Commands { get; } = new();
        public void Register(Assembly assembly) => Commands.RegisterAssembly(assembly);
        public void Register(Assembly assembly, params Type[] moduleTypes)
        {
            foreach (Type module in moduleTypes)
                Commands.RegisterModule(module, assembly.GetName().Name);
        }
    }

    private sealed class Replies : ICommandResponder
    {
        public List<string> Texts { get; } = [];
        public void Send(in CommandReply reply, in CommandCaller caller) => Texts.Add(reply.Text);
    }

    private static FieldInfo PrivateField(string name) =>
        typeof(Plugin).GetField(name, BindingFlags.Instance | BindingFlags.Static | BindingFlags.NonPublic);

#if PLUGIN_SDK_1_3
    private static readonly string[] LookupInJson = ["\"lookup\""];

    [Fact]
    public void TheComponentListsHaveASearchBox()
    {
        string schema = ConfigStorage.SaveJson(new EasyWeldConfig());
        Assert.Equal(4, schema.Split(LookupInJson, StringSplitOptions.None).Length - 1);

        Assert.False(ConfigLookups.IsRegistered(typeof(EasyWeldConfig), EasyWeldConfig.ComponentLookup));
        plugin.Init(null);
        Assert.Empty(ConfigLookups.Query(typeof(EasyWeldConfig), EasyWeldConfig.ComponentLookup, "steel", 10)); // no world yet
        PrivateField("catalog").SetValue(plugin, new ComponentCatalog([("SteelPlate", "Steel Plate", null), ("Girder", "Beam", "Some Mod")], Recipes.Price));
        LookupItem found = Assert.Single(ConfigLookups.Query(typeof(EasyWeldConfig), EasyWeldConfig.ComponentLookup, "beam", 10));
        Assert.Equal(("Girder", "Beam"), (found.Value, found.Caption));
        Assert.Equal("Some Mod", found.Detail); // Quasar shows the subtype itself
        plugin.Dispose();
        Assert.False(ConfigLookups.IsRegistered(typeof(EasyWeldConfig), EasyWeldConfig.ComponentLookup));
    }
#else
    [Fact(Skip = "This Magnetar has no search box for settings, it needs 2.4.3.14 or newer")]
    public void TheComponentListsHaveASearchBox()
    {
        // The other one above runs where the search box exists
    }
#endif
}
