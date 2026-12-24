using VRage.Game.ModAPI;
using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Reflection;
using HarmonyLib;
using Sandbox.Common.ObjectBuilders;
using Sandbox.Definitions;
using Sandbox.Engine.Multiplayer;
using Sandbox.Game;
using Sandbox.Game.Entities;
using Sandbox.Game.Entities.Character;
using Sandbox.Game.Entities.Cube;
using Sandbox.Game.Multiplayer;
using Sandbox.Game.World;
using VRage;
using VRage.Game;
using VRage.Game.Entity;
using VRage.ObjectBuilders;
using VRage.ObjectBuilders.Private;
using VRage.Plugins;
using VRage.Utils;
using VRageMath;

namespace EasyWeldLiveTest;

public sealed class LiveTest : IPlugin
{
    private static readonly string[] ListOptions = ["Welder", "EnhancedWelder", "ProficientWelder", "EliteWelder"];

    private IEnumerator script;
    private int tick, fails, passes;
    private MyPlayer player;
    private MyCharacter man;
    private MyInventory suit;
    private object config;
    private int gridIndex;
    private bool done;

    public void Init(object gameInstance)
    {
        // Set by run.sh. The test changes the world and the settings, so it does nothing on any other server
        if (Environment.GetEnvironmentVariable("EASYWELD_LIVETEST") != "1")
        {
            done = true;
            Say("only runs from run.sh");
            return;
        }
        new Harmony("EasyWeld.LiveTest").Patch(AccessTools.Method(typeof(MyDefinitionManager), "LoadData"), new HarmonyMethod(typeof(LiveTest), nameof(AddTestMod)));
        Say("loaded");
    }

    // A dedicated server only takes mods from the workshop, so the test mod is handed to the game's mod loader here
    private static void AddTestMod(ref List<MyObjectBuilder_Checkpoint.ModItem> mods) =>
        mods = [.. mods, new MyObjectBuilder_Checkpoint.ModItem("EasyWeldTestMod", 0, "", "EasyWeld Test Mod")];
    public void Dispose() { }

    public void Update()
    {
        if (done || MySession.Static is not { Ready: true } || ++tick < 300) return;
        try
        {
            script ??= Run();
            if (!script.MoveNext()) Finish();
        }
        catch (Exception e) { fails++; SayError(e); Finish(); }
    }

    private void Finish() { done = true; Say(Inv($"DONE passed {passes} failed {fails}")); }
    private static void Say(string s) { MyLog.Default.WriteLineAndConsole("LIVETEST " + s); MyLog.Default.Flush(); }
    private static void SayError(Exception e) => Say("EXCEPTION " + e);
    private static string Inv(FormattableString s) => s.ToString(CultureInfo.InvariantCulture);
    private void Check(string name, bool ok, string detail)
    {
        if (ok) passes++;
        else fails++;
        Say($"{(ok ? "PASS" : "FAIL")} {name}: {detail}");
    }
    private void Near(string name, double expected, double actual) => Check(name, Math.Abs(expected - actual) < 0.01, Inv($"expected {expected:0.###}, got {actual:0.###}"));

    private static MyDefinitionId Id<T>(string s) => new(typeof(T), s);
    private static MyDefinitionId Ore(string s) => Id<MyObjectBuilder_Ore>(s);
    private static MyDefinitionId Comp(string s) => Id<MyObjectBuilder_Component>(s);
    private static MyDefinitionId Gun(string s) => Id<MyObjectBuilder_PhysicalGunObject>(s);
    private double Has(MyDefinitionId id) => (double)suit.GetItemAmount(id);
    private bool Has(MyDefinitionId id, double n) => Math.Abs(Has(id) - n) < 0.01;
    private int notAdded;
    private void Give(MyDefinitionId id, double n)
    {
        if (!suit.AddItems((MyFixedPoint)n, MyObjectBuilderSerializerKeen.CreateNewObject(id)) && ++notAdded <= 10) Say(Inv($"could not add {n} {id}"));
    }
    private void Set(string name, object value) => config.GetType().GetProperty(name).SetValue(config, value);
    private string Contents() => string.Join(", ", suit.GetItems().Select(i => $"{i.Amount} {i.Content.SubtypeName}"));

    private void Hold(MyDefinitionId? tool)
    {
        man.SwitchToWeapon(null, false);
        suit.Clear();
        if (tool == null) return;
        if (tool.Value.TypeId != typeof(MyObjectBuilder_CubePlacer)) Give(tool.Value, 1);
        man.SwitchToWeapon(tool, false);
    }

    private MySlimBlock Block<T>(string subtype, Vector3D? at = null) where T : MyObjectBuilder_CubeBlock, new()
    {
        Vector3D pos = at ?? man.PositionComp.GetPosition() + new Vector3D(200 + 100 * gridIndex++, 0, 0);
        var block = new T { SubtypeName = subtype, BuildPercent = 0.00002f, IntegrityPercent = 0.00002f, Min = Vector3I.Zero, BlockOrientation = new SerializableBlockOrientation(Base6Directions.Direction.Forward, Base6Directions.Direction.Up) };
        var ob = new MyObjectBuilder_CubeGrid { GridSizeEnum = MyCubeSize.Large, IsStatic = true, PersistentFlags = MyPersistentEntityFlags2.InScene | MyPersistentEntityFlags2.Enabled,
            PositionAndOrientation = new MyPositionAndOrientation(MatrixD.CreateWorld(pos)), CubeBlocks = { block } };
        var grid = (MyCubeGrid)MyEntities.CreateFromObjectBuilderAndAdd(ob, false);
        return grid.GetBlocks().First();
    }

    private static Dictionary<string, int> Missing(MySlimBlock b) { var d = new Dictionary<string, int>(StringComparer.Ordinal); b.GetMissingComponents(d); return d; }
    private static string Text(Dictionary<string, int> d) => string.Join(", ", d.Select(p => Inv($"{p.Value} {p.Key}")));
    private static int Stock(MySlimBlock b, string c) => b.GetConstructionStockpileItemAmount(Comp(c));

    private IEnumerator Run()
    {
        object plugin = MyPlugins.Plugins.FirstOrDefault(p => p.GetType().FullName == "EasyWeld.Plugin");
        // Magnetar may wrap plugins, so fall back on the loaded assembly
        plugin ??= FindPlugin();
        Check("EasyWeld is loaded", plugin != null, string.Join(", ", AppDomain.CurrentDomain.GetAssemblies().Where(a => a.GetName().Name.StartsWith("EasyWeld", StringComparison.Ordinal)).Select(a => a.FullName)));
        config = plugin?.GetType().GetProperty("PluginConfig")?.GetValue(plugin);
        Say(Inv($"efficiency {MySession.Static.AssemblerEfficiencyMultiplier}, inventory {MySession.Static.CharactersInventoryMultiplier}, creative {MySession.Static.CreativeMode}, config {config != null}"));
        Check("nobody can join the test server", MyMultiplayer.Static is MyMultiplayerServerBase { IsPasswordProtected: true }, "needs a password");
        double cost = 1.5 * 30 / MySession.Static.AssemblerEfficiencyMultiplier;

        MyIdentity identity = Sync.Players.CreateNewIdentity("Tester");
        player = Sync.Players.CreateNewPlayer(identity, new MyPlayer.PlayerId(Sync.MyId, 7), "Tester", true, false, true);
        man = MyCharacter.CreateCharacter(MatrixD.CreateWorld(new Vector3D(500000, 500000, 500000)), Vector3.Zero, "Tester", null, null, null, false, identityId: identity.IdentityId, addDefaultItems: false);
        player.SpawnIntoCharacter(man);
        player.Controller.TakeControl(man);
        suit = man.GetInventory();
        for (int i = 0; i < 60; i++) yield return null;
        Check("player is online with a character", Sync.Players.GetOnlinePlayers().Any(p => p.Character == man), $"dead {man.IsDead}, steam id {man.ControlSteamId == Sync.MyId}");

        // The mod has cheap recipes for steel plates. All checks below expect the price of the vanilla one
        string picked = MyDefinitionManager.Static.TryGetBlueprintDefinitionByResultId(Comp("SteelPlate"))?.Id.SubtypeName;
        Check("the game itself picks a mod's recipe for steel plates", picked != null && picked.StartsWith("EW", StringComparison.Ordinal), picked);

        // 1 ore becomes components in the block
        Hold(Gun("WelderItem"));
        Say("holding " + (man.CurrentWeapon as MyEntity)?.GetType().Name);
        MySlimBlock armor = Block<MyObjectBuilder_CubeBlock>("LargeBlockArmorBlock");
        Say("armor is missing " + Text(Missing(armor)));
        Give(Ore("Iron"), 6.5 * cost);
        armor.MoveItemsToConstructionStockpile(suit);
        Near("ore for 6.5 plates makes 6 plates in the block", 6, Stock(armor, "SteelPlate"));
        Near("half a plate's ore is left", 0.5 * cost, Has(Ore("Iron")));
        Near("no plate ends up in the suit", 0, Has(Comp("SteelPlate")));

        // 2 components in the suit go first
        Hold(Gun("WelderItem"));
        armor = Block<MyObjectBuilder_CubeBlock>("LargeBlockArmorBlock");
        Give(Comp("SteelPlate"), 3); Give(Ore("Iron"), 2 * cost);
        armor.MoveItemsToConstructionStockpile(suit);
        Near("3 plates and ore for 2 fill 5", 5, Stock(armor, "SteelPlate"));
        Near("plates used", 0, Has(Comp("SteelPlate")));
        Near("ore used", 0, Has(Ore("Iron")));

        // 3 enough ore: only what is missing
        Hold(Gun("WelderItem"));
        armor = Block<MyObjectBuilder_CubeBlock>("LargeBlockArmorBlock");
        int need = Missing(armor)["SteelPlate"];
        Give(Ore("Iron"), 1000);
        armor.MoveItemsToConstructionStockpile(suit);
        Near("only the missing plates are made", need, Stock(armor, "SteelPlate"));
        Near("and only their ore is taken", 1000 - need * cost, Has(Ore("Iron")));
        armor.MoveItemsToConstructionStockpile(suit);
        Near("a second call takes nothing more", 1000 - need * cost, Has(Ore("Iron")));

        // 3b too little ore: the step that is built next comes first
        Hold(Gun("WelderItem"));
        MySlimBlock assembler = Block<MyObjectBuilder_Assembler>("BasicAssembler");
        int firstPlates = Missing(assembler)["SteelPlate"] - 20;
        Give(Ore("Iron"), firstPlates * cost + 10 * cost * 8 / 21 + 0.01);
        assembler.MoveItemsToConstructionStockpile(suit);
        Near("short ore makes only the first step's plates", firstPlates, Stock(assembler, "SteelPlate"));
        Near("and the rest goes into the second step", 10, Stock(assembler, "Construction"));

        // 3b2 no nickel for the motors: the iron stays for them. A step that this welder can't make at all doesn't hold up the later ones
        int allPlates = firstPlates + 20;
        foreach ((string welder, int plates) in new[] { ("Welder2Item", firstPlates), ("WelderItem", allPlates) })
        {
            Hold(Gun(welder)); Give(Ore("Iron"), 1700);
            assembler = Block<MyObjectBuilder_Assembler>("BasicAssembler");
            assembler.MoveItemsToConstructionStockpile(suit);
            Near($"without nickel the {welder} makes the plates it can use", plates, Stock(assembler, "SteelPlate"));
        }

        // 3c the server keeps a welder in hand that left the suit, but it makes nothing
        Hold(Gun("Welder4Item"));
        suit.RemoveItemsOfType(1, Gun("Welder4Item"));
        Give(Ore("Iron"), 500);
        armor = Block<MyObjectBuilder_CubeBlock>("LargeBlockArmorBlock");
        armor.MoveItemsToConstructionStockpile(suit);
        for (int i = 0; i < 60; i++) yield return null;
        Check("a welder that left the suit makes nothing", man.CurrentWeapon != null && Stock(armor, "SteelPlate") == 0 && Has(Ore("Iron"), 500), $"holding {(man.CurrentWeapon as MyEntity)?.GetType().Name ?? "nothing"}, suit: {Contents()}");

        // 4 tiers
        foreach ((string welder, int motors, int computers, int radio) in new[] { ("WelderItem", 0, 0, 0), ("Welder2Item", 1, 1, 0), ("Welder3Item", 1, 1, 0), ("Welder4Item", 1, 1, 1) })
        {
            Hold(Gun(welder));
            MySlimBlock gyro = Block<MyObjectBuilder_Gyro>("LargeBlockGyro");
            var missing = Missing(gyro);
            Give(Ore("Nickel"), 100); Give(Ore("Silicon"), 100); Give(Ore("Cobalt"), 100);
            for (int n = 0; n < 15; n++) { Give(Ore("Iron"), 1000); gyro.MoveItemsToConstructionStockpile(suit); suit.RemoveItemsOfType(suit.GetItemAmount(Ore("Iron")) > 100 ? suit.GetItemAmount(Ore("Iron")) - 100 : 0, Ore("Iron")); }
            Near(welder + " gyro steel plates", missing["SteelPlate"], Stock(gyro, "SteelPlate"));
            Near(welder + " gyro large tubes", missing["LargeTube"], Stock(gyro, "LargeTube"));
            Near(welder + " gyro motors", motors * missing["Motor"], Stock(gyro, "Motor"));
            Near(welder + " gyro computers", computers * missing["Computer"], Stock(gyro, "Computer"));
            Near(welder + " gyro metal grids are never made", 0, Stock(gyro, "MetalGrid"));
            Near(welder + " cobalt untouched", 100, Has(Ore("Cobalt")));
            MySlimBlock antenna = Block<MyObjectBuilder_RadioAntenna>("LargeBlockRadioAntenna");
            missing = Missing(antenna);
            for (int n = 0; n < 8; n++) { Give(Ore("Iron"), 600); antenna.MoveItemsToConstructionStockpile(suit); }
            Near(welder + " antenna radio parts", radio * missing["RadioCommunication"], Stock(antenna, "RadioCommunication"));
        }

        // 5 other tools and other inventories
        foreach (MyDefinitionId? tool in new MyDefinitionId?[] { Gun("AngleGrinderItem"), Gun("HandDrillItem"), null })
        {
            Hold(tool);
            Check($"{tool?.SubtypeName ?? "nothing"} is in hand", InHand(tool), Holding());
            if (tool == null) Give(Gun("Welder4Item"), 1);
            armor = Block<MyObjectBuilder_CubeBlock>("LargeBlockArmorBlock");
            Give(Ore("Iron"), 500);
            armor.MoveItemsToConstructionStockpile(suit);
            Near($"holding {tool?.SubtypeName ?? "nothing"} makes nothing", 0, Stock(armor, "SteelPlate"));
            Near("ore untouched", 500, Has(Ore("Iron")));
        }
        Hold(Gun("Welder4Item"));
        MySlimBlock cargo = Block<MyObjectBuilder_CargoContainer>("LargeBlockSmallContainer");
        armor = Block<MyObjectBuilder_CubeBlock>("LargeBlockArmorBlock");
        MyInventory box = ((MyEntity)cargo.FatBlock).GetInventory();
        box.AddItems(500, MyObjectBuilderSerializerKeen.CreateNewObject(Ore("Iron")));
        armor.MoveItemsToConstructionStockpile(box);
        Near("a block's inventory makes nothing", 0, Stock(armor, "SteelPlate"));
        Near("box ore untouched", 500, (double)box.GetItemAmount(Ore("Iron")));

        // 6 settings apply while running
        Set("Enabled", false);
        for (int i = 0; i < 30; i++) yield return null;
        Hold(Gun("WelderItem")); Give(Ore("Iron"), 500);
        for (int i = 0; i < 60; i++) yield return null;
        armor = Block<MyObjectBuilder_CubeBlock>("LargeBlockArmorBlock");
        armor.MoveItemsToConstructionStockpile(suit);
        Near("switched off makes nothing", 0, Stock(armor, "SteelPlate"));
        Near("switched off takes no ore", 500, Has(Ore("Iron")));
        Hold(null);
        Set("OreCost", 1f); Set("Enabled", true);
        for (int i = 0; i < 30; i++) yield return null;
        Hold(Gun("WelderItem")); Give(Ore("Iron"), 2 * cost / 1.5);
        armor.MoveItemsToConstructionStockpile(suit);
        Near("ore cost 1 makes 2 plates from the plain recipe cost", 2, Stock(armor, "SteelPlate"));
        Hold(null);
        Set("OreCost", 1.5f);
        for (int i = 0; i < 30; i++) yield return null;

        // 6b an admin with creative tools builds for free, so no ore is used
        MySession.Static.SetUserPromoteLevel(Sync.MyId, MyPromoteLevel.Admin);
        MySession.Static.EnableCreativeTools(Sync.MyId, true);
        Check("creative tools are on", MySession.Static.CreativeToolsEnabled(Sync.MyId), "");
        Hold(Gun("Welder4Item")); Give(Ore("Iron"), 500);
        armor = Block<MyObjectBuilder_CubeBlock>("LargeBlockArmorBlock");
        armor.MoveItemsToConstructionStockpile(suit);
        for (int i = 0; i < 60; i++) yield return null;
        Near("creative tools use no ore", 500, Has(Ore("Iron")));
        MySession.Static.EnableCreativeTools(Sync.MyId, false);
        Hold(null);

        // 7 starter parts
        string[] starters = ["SteelPlate", "InteriorPlate", "Construction", "Girder", "SmallTube"];
        double starterOre = 1.5 * (21 + 3 + 8 + 6 + 5) / 0.7 / MySession.Static.AssemblerEfficiencyMultiplier;
        MyDefinitionId placer = new(typeof(MyObjectBuilder_CubePlacer));
        Hold(Gun("WelderItem")); Give(Ore("Iron"), 500);
        for (int i = 0; i < 120; i++) yield return null;
        Check("welder in hand gives one of each starter part", starters.All(s => Has(Comp(s), 1)), Contents());
        Near("for their ore", 500 - starterOre, Has(Ore("Iron")));
        suit.RemoveItemsOfType(1, Comp("SteelPlate"));
        for (int i = 0; i < 30; i++) yield return null;
        Near("a used plate is replaced", 1, Has(Comp("SteelPlate")));

        Hold(placer); Give(Ore("Iron"), 500);
        Say("holding " + (man.CurrentWeapon as MyEntity)?.GetType().Name);
        for (int i = 0; i < 60; i++) yield return null;
        Check("block in hand without a welder makes nothing", starters.All(s => Has(Comp(s)) == 0), Contents());
        Near("ore untouched", 500, Has(Ore("Iron")));
        Give(Gun("WelderItem"), 1);
        for (int i = 0; i < 60; i++) yield return null;
        Check("block in hand with a welder in the suit makes them", starters.All(s => Has(Comp(s), 1)), Contents());
        Hold(Gun("AngleGrinderItem")); Give(Gun("Welder4Item"), 1); Give(Ore("Iron"), 500);
        for (int i = 0; i < 60; i++) yield return null;
        Check("grinder in hand makes nothing", InHand(Gun("AngleGrinderItem")) && starters.All(s => Has(Comp(s)) == 0), $"holding {Holding()}, suit: {Contents()}");

        // 7b with a block in hand the best welder in the suit counts, also when it isn't the first
        Hold(placer); Give(Gun("WelderItem"), 1); Give(Gun("Welder4Item"), 1); Give(Gun("Welder2Item"), 1); Give(Ore("Iron"), 100); Give(Ore("Silicon"), 100);
        for (int i = 0; i < 60; i++) yield return null;
        Near("the best welder in the suit decides", 1, Has(Comp("BulletproofGlass")));

        // 7c the ore cost follows the server's assembler efficiency
        float efficiency = MySession.Static.Settings.AssemblerEfficiencyMultiplier;
        MySession.Static.Settings.AssemblerEfficiencyMultiplier = 1;
        for (int i = 0; i < 30; i++) yield return null;
        Hold(Gun("WelderItem")); Give(Ore("Iron"), 100);
        armor = Block<MyObjectBuilder_CubeBlock>("LargeBlockArmorBlock");
        armor.MoveItemsToConstructionStockpile(suit);
        Near("at 1x efficiency a plate costs 45 ore", 2, Stock(armor, "SteelPlate"));
        MySession.Static.Settings.AssemblerEfficiencyMultiplier = efficiency;
        for (int i = 0; i < 30; i++) yield return null;

        // 7c2 the Prototech Assembler ignores that efficiency, also when it takes a panel apart, so a panel costs its full recipe
        object[] lists = ListOptions.Select(l => config.GetType().GetProperty(l).GetValue(config)).ToArray();
        foreach (string list in ListOptions) Set(list, new List<string>());
        Set("EliteWelder", new List<string> { "PrototechPanel" });
        for (int i = 0; i < 30; i++) yield return null;
        Hold(Gun("Welder4Item"));
        foreach ((string ore, int amount) in new[] { ("Iron", 100), ("Nickel", 50), ("Cobalt", 50), ("Magnesium", 1000) }) Give(Ore(ore), amount);
        for (int i = 0; i < 60; i++) yield return null;
        Near("the welder makes a Prototech Panel", 1, Has(Comp("PrototechPanel")));
        Near("for the ore of its full recipe", 100 - 1.5 * 35 / 0.7, Has(Ore("Iron")));
        for (int i = 0; i < lists.Length; i++) Set(ListOptions[i], lists[i]);
        for (int i = 0; i < 30; i++) yield return null;

        // 7d another plugin refuses to fill the block
        var harmony = new Harmony("EasyWeld.LiveTest.Refuse");
        MethodInfo fill1 = AccessTools.Method(typeof(MySlimBlock), nameof(MySlimBlock.MoveItemsToConstructionStockpile));
        harmony.Patch(fill1, new HarmonyMethod(typeof(LiveTest), nameof(Refuse)));
        Hold(Gun("WelderItem")); Give(Ore("Iron"), 500);
        armor = Block<MyObjectBuilder_CubeBlock>("LargeBlockArmorBlock");
        armor.MoveItemsToConstructionStockpile(suit);
        Check("nothing is made when another plugin refuses", Stock(armor, "SteelPlate") == 0 && Has(Ore("Iron"), 500), Contents());
        harmony.Unpatch(fill1, HarmonyPatchType.All, harmony.Id);
        armor.MoveItemsToConstructionStockpile(suit);
        Check("and it is without that plugin", Stock(armor, "SteelPlate") > 0, Contents());

        // 8 full suit: nothing is lost and nothing churns
        Hold(Gun("WelderItem"));
        double fill = Math.Floor((double)suit.ComputeAmountThatFits(Ore("Iron")));
        Give(Ore("Iron"), fill);
        int floating = MyEntities.GetEntities().OfType<MyFloatingObject>().Count();
        for (int i = 0; i < 200; i++) yield return null;
        double after = Has(Ore("Iron"));
        double paid = new[] { ("SteelPlate", 21), ("InteriorPlate", 3), ("Construction", 8), ("Girder", 6), ("SmallTube", 5) }.Sum(p => Has(Comp(p.Item1)) * p.Item2 * 1.5 / 0.7 / MySession.Static.AssemblerEfficiencyMultiplier);
        Say(Inv($"full suit with {fill} ore: {Contents()}, volume {suit.CurrentVolume}/{suit.MaxVolume}"));
        Near("full suit: ore taken matches the parts made", fill - paid, after);
        for (int i = 0; i < 200; i++) yield return null;
        Near("full suit: ore stays put afterwards", after, Has(Ore("Iron")));
        Near("nothing dropped on the ground", floating, MyEntities.GetEntities().OfType<MyFloatingObject>().Count());

        // 8b room for almost exactly one part: ore is only taken when the part is made
        MethodInfo makeParts = plugin.GetType().Assembly.GetType("EasyWeld.SuitCrafter").GetMethod("MakeStarterParts");
        foreach ((string part, int ingots) in new[] { ("InteriorPlate", 3), ("Girder", 6) })
            FillToTheLimit(makeParts, part, "Iron", 1.5 * ingots / 0.7 / MySession.Static.AssemblerEfficiencyMultiplier, "WelderItem", starters);

        // 8c the search box of the component lists, asked the way Quasar does
        MethodInfo query = AppDomain.CurrentDomain.GetAssemblies().Where(a => a.GetName().Name == "PluginSdk").Select(a => a.GetType("PluginSdk.Config.ConfigLookups")).FirstOrDefault(t => t != null)?.GetMethod("QueryJson");
        string Find(string text) => (string)query?.Invoke(null, [config.GetType(), "components", text, 200]) ?? "";
        Check("the search finds a component by its name in the game", Find("radio-comm").Contains("\"value\":\"RadioCommunication\",\"caption\":\"Radio-comm Comp.\"", StringComparison.Ordinal), Find("radio-comm"));
        string[] canBeMade = ["SteelPlate", "InteriorPlate", "Construction", "Girder", "SmallTube", "LargeTube", "Motor", "Computer", "Display", "BulletproofGlass", "SolarCell", "PowerCell",
            "RadioCommunication", "Detector", "MetalGrid", "Thrust", "Reactor", "GravityGenerator", "Medical", "Explosives", "Superconductor", "Canvas", "PrototechPanel", "EWTestPlate", "EWWeightless", "EWCrate"];
        string[] offers = Find("").Split("\"value\":\"").Skip(1).Select(s => s[..s.IndexOf('"', StringComparison.Ordinal)]).ToArray();
        Check("the search offers what ore can make and nothing else", offers.Order(StringComparer.Ordinal).SequenceEqual(canBeMade.Order(StringComparer.Ordinal), StringComparer.Ordinal), $"extra: {string.Join(", ", offers.Except(canBeMade, StringComparer.Ordinal))}, missing: {string.Join(", ", canBeMade.Except(offers, StringComparer.Ordinal))}");

        // 9 real welding with the trigger held
        Hold(Gun("WelderItem"));
        Give(Ore("Iron"), 1000);
        MatrixD head = man.GetHeadMatrix(true);
        armor = Block<MyObjectBuilder_CubeBlock>("LargeBlockArmorBlock", head.Translation + head.Forward * 2.4);
        for (int i = 0; i < 60; i++) yield return null;
        Check("the welder is still in hand", man.CurrentWeapon != null, $"holding {(man.CurrentWeapon as MyEntity)?.GetType().Name ?? "nothing"}, dead {man.IsDead}, suit: {Contents()}");
        float before = armor.Integrity;
        man.BeginShoot(MyShootActionEnum.PrimaryAction);
        for (int i = 0; i < 900 && !armor.IsFullIntegrity; i++) yield return null;
        man.EndShootSync(MyShootActionEnum.PrimaryAction);
        Check("holding the trigger welds an armor block from ore", armor.IsFullIntegrity, Inv($"integrity {before} to {armor.Integrity} of {armor.MaxIntegrity}, suit: {Contents()}"));

        // 9b the trigger held at a step that lacks nickel. The game moves the parts kept in the suit into the block's last step, and if
        // they were made again at once, they would use up the iron the motors need
        armor.CubeGrid.Close();
        for (int i = 0; i < 30; i++) yield return null;
        Hold(Gun("Welder2Item")); Give(Ore("Iron"), 1700);
        for (int i = 0; i < 60; i++) yield return null;
        head = man.GetHeadMatrix(true);
        assembler = Block<MyObjectBuilder_Assembler>("BasicAssembler", head.Translation + head.Forward * 2.4);
        for (int i = 0; i < 60; i++) yield return null;
        before = assembler.Integrity;
        man.BeginShoot(MyShootActionEnum.PrimaryAction);
        for (int i = 0; i < 900; i++) yield return null;
        man.EndShootSync(MyShootActionEnum.PrimaryAction);
        double latePlates = 20 - (Missing(assembler).TryGetValue("SteelPlate", out int gone) ? gone : 0);
        Check("the trigger is held on a block that lacks nickel", assembler.Integrity > before && !assembler.IsFullIntegrity, Inv($"integrity {before} to {assembler.Integrity} of {assembler.MaxIntegrity}"));
        Check("and the iron isn't used up by the parts kept in the suit", latePlates is >= 0 and <= 1, Inv($"{latePlates} plates in the last step, suit: {Contents()}"));
        for (int i = 0; i < 60; i++) yield return null;
        Check("they are made again after that", starters.All(s => Has(Comp(s), 1)), Contents());
        assembler.CubeGrid.Close();
        for (int i = 0; i < 30; i++) yield return null;

        // 10 a mod with its own ore, component and block
        MyComponentDefinition modPlate = MyDefinitionManager.Static.GetPhysicalItemDefinitions().OfType<MyComponentDefinition>().FirstOrDefault(c => c.Id == Comp("EWTestPlate"));
        Check("the test mod is loaded", modPlate != null && !modPlate.Context.IsBaseGame && MyDefinitionManager.Static.TryGetCubeBlockDefinition(Id<MyObjectBuilder_CubeBlock>("EWTestBlock"), out _), $"mod {modPlate?.Context.ModName}");
        string found = Find("testium");
        Check("the search finds a mod's component by its name", found.Contains("\"value\":\"EWTestPlate\"", StringComparison.Ordinal) && found.Contains("Testium Plate", StringComparison.Ordinal) && found.Contains("EasyWeld Test Mod", StringComparison.Ordinal), found);
        Check("and by its subtype", Find("ewtestp").Contains("\"EWTestPlate\"", StringComparison.Ordinal), Find("ewtestp"));
        Check("it leaves out a mod's ore, ingots and parts made from other parts", !found.Contains("EWNested", StringComparison.Ordinal) && !found.Contains("\"value\":\"EWTestium\"", StringComparison.Ordinal), found);
        Check("it leaves out a part whose ingot has no recipe in the game's ingot class", !Find("").Contains("EWPrivatePlate", StringComparison.Ordinal), Find("priv"));

        double testOre = 1.5 * 10 / 0.5 / MySession.Static.AssemblerEfficiencyMultiplier, ironOre = 1.5 * 7 / 0.7 / MySession.Static.AssemblerEfficiencyMultiplier;
        Hold(Gun("Welder4Item")); Give(Ore("EWTestium"), 200); Give(Ore("Iron"), 200);
        MySlimBlock modBlock = Block<MyObjectBuilder_CubeBlock>("EWTestBlock");
        int modPlates = Missing(modBlock)["EWTestPlate"];
        modBlock.MoveItemsToConstructionStockpile(suit);
        Near("a mod's part that is on no list is not made", 0, Stock(modBlock, "EWTestPlate"));
        Near("the block's vanilla plates are", 3, Stock(modBlock, "SteelPlate"));
        for (int i = 0; i < 60; i++) yield return null;
        Near("nor kept in the suit", 0, Has(Comp("EWTestPlate")));
        Check("so the mod's block can't be placed", !CanPlace("EWTestBlock"), Contents());

        Set("ProficientWelder", new List<string> { "BulletproofGlass", "SolarCell", "PowerCell", "EWTestPlate", "EWPrivatePlate" });
        foreach (object _ in Enumerable.Range(0, 30)) yield return null;
        Hold(Gun("Welder2Item")); Give(Ore("EWTestium"), 200); Give(Ore("Iron"), 200);
        modBlock = Block<MyObjectBuilder_CubeBlock>("EWTestBlock");
        modBlock.MoveItemsToConstructionStockpile(suit);
        Near("a welder below the one with the list can't make it", 0, Stock(modBlock, "EWTestPlate"));
        for (int i = 0; i < 60; i++) yield return null;
        Near("nor keep it in the suit", 0, Has(Comp("EWTestPlate")));
        Hold(Gun("Welder3Item")); Give(Ore("EWTestium"), 200); Give(Ore("Iron"), 200);
        modBlock = Block<MyObjectBuilder_CubeBlock>("EWTestBlock");
        modBlock.MoveItemsToConstructionStockpile(suit);
        Near("the welder with the list makes the mod's part", modPlates, Stock(modBlock, "EWTestPlate"));
        Near("for the mod's ore", 200 - modPlates * testOre, Has(Ore("EWTestium")));
        Near("and iron", 200 - modPlates * ironOre - 3 * cost, Has(Ore("Iron")));

        Hold(Gun("Welder4Item")); Give(Ore("EWTestium"), 200); Give(Ore("Iron"), 200);
        for (int i = 0; i < 60; i++) yield return null;
        Check("the suit keeps one of the mod's part too", starters.All(s => Has(Comp(s), 1)) && Has(Comp("EWTestPlate"), 1), Contents());
        Near("for the mod's ore", 200 - testOre, Has(Ore("EWTestium")));
        head = man.GetHeadMatrix(true);
        modBlock = Block<MyObjectBuilder_CubeBlock>("EWTestBlock", head.Translation + head.Forward * 2.4);
        for (int i = 0; i < 60; i++) yield return null;
        before = modBlock.Integrity;
        man.BeginShoot(MyShootActionEnum.PrimaryAction);
        for (int i = 0; i < 900 && !modBlock.IsFullIntegrity; i++) yield return null;
        man.EndShootSync(MyShootActionEnum.PrimaryAction);
        Check("holding the trigger welds the mod's block from ore", modBlock.IsFullIntegrity, Inv($"integrity {before} to {modBlock.Integrity} of {modBlock.MaxIntegrity}, suit: {Contents()}"));

        // 11 with a block in hand, every block whose first component ore can make can be placed
        Hold(placer); Give(Gun("Welder4Item"), 1);
        foreach (string ore in new[] { "Iron", "Nickel", "Silicon", "Cobalt", "EWTestium" }) Give(Ore(ore), 100);
        Check("the mod's block can't be placed before the part is made", !CanPlace("EWTestBlock"), Contents());
        for (int i = 0; i < 60; i++) yield return null;
        Check("a block in hand is enough to place the mod's block", CanPlace("EWTestBlock"), Contents());
        List<MyCubeBlockDefinition> blocks = MyDefinitionManager.Static.GetAllDefinitions().OfType<MyCubeBlockDefinition>().Where(b => b.Public && b.AvailableInSurvival && b.Components?.Length > 0).ToList();
        var refused = blocks.Where(b => !CanPlace(b)).GroupBy(b => b.Components[0].Definition.Id.SubtypeName, StringComparer.Ordinal).ToDictionary(g => g.Key, g => g.Count(), StringComparer.Ordinal);
        string[] offered = ["EWTestPlate", .. ListOptions.SelectMany(l => (List<string>)config.GetType().GetProperty(l).GetValue(config))];
        Check("every block that starts with a listed component can be placed", blocks.Count > 1000 && !refused.Keys.Any(k => offered.Contains(k, StringComparer.Ordinal)), Inv($"{blocks.Count - refused.Values.Sum()} of {blocks.Count} blocks, the others start with {Text(refused)}"));

        // 12 odd parts from mods: one without mass, and one that the game turns into a block item
        Set("ProficientWelder", new List<string> { "EWWeightless", "EWCrate" });
        for (int i = 0; i < 30; i++) yield return null;
        Hold(Gun("Welder3Item")); Give(Ore("EWTestium"), 1000);
        for (int i = 0; i < 60; i++) yield return null;
        Check("a part without mass is kept in the suit", Has(Comp("EWWeightless"), 1) && CanPlace("EWWeightlessBlock"), Contents());
        Near("a part that becomes a block item takes no ore", 900, Has(Ore("EWTestium")));
        FillToTheLimit(makeParts, "EWWeightless", "EWTestium", 100, "Welder3Item", starters);

        // 13 a suit with a mass limit, which only characters from mods have, and parts that cost a lot of ore
        Set("OreCost", 100f);
        for (int i = 0; i < 30; i++) yield return null;
        FieldInfo maxMass = typeof(MyInventory).GetField("m_maxMass", BindingFlags.Instance | BindingFlags.NonPublic);
        object limit = maxMass.GetValue(suit);
        maxMass.SetValue(suit, (MyFixedPoint)300);
        MyPhysicalItemDefinition girder = MyDefinitionManager.Static.GetPhysicalItemDefinition(Comp("Girder"));
        float weight = girder.Mass;
        girder.Mass = 300; // more than its ore, or making it always leaves enough room
        FillToTheLimit(makeParts, "Girder", "Iron", 100 * 6 / 0.7 / MySession.Static.AssemblerEfficiencyMultiplier, "WelderItem", starters, mass: true);
        girder.Mass = weight;
        maxMass.SetValue(suit, limit);
        Set("OreCost", 1.5f);
        for (int i = 0; i < 30; i++) yield return null;

        Check("everything the test gave the player fitted", notAdded == 0, Inv($"{notAdded} items did not"));

        // 14 an error turns the plugin off and never reaches the game. Last, as nothing works after it
        Type crafter = makeParts.DeclaringType;
        FieldInfo failed = plugin.GetType().GetField("failed", BindingFlags.Static | BindingFlags.NonPublic);
        Hold(Gun("WelderItem")); Give(Ore("Iron"), 500);
        armor = Block<MyObjectBuilder_CubeBlock>("LargeBlockArmorBlock");
        suit.ContentsChanged += Broken;
        armor.MoveItemsToConstructionStockpile(suit);
        suit.ContentsChanged -= Broken;
        Check("an error in another plugin that watches the suit costs no ore", (bool)failed.GetValue(null) && Stock(armor, "SteelPlate") > 0 && 500 - Has(Ore("Iron")) <= Stock(armor, "SteelPlate") * cost + 0.01, Inv($"{Stock(armor, "SteelPlate")} plates, {Contents()}"));
        failed.SetValue(null, false);
        Set("Enabled", false); Set("Enabled", true);
        for (int i = 0; i < 30; i++) yield return null;
        foreach (string method in new[] { "FillStockpile", "MakeStarterParts" })
        {
            Hold(Gun("WelderItem")); Give(Ore("Iron"), 100);
            armor = Block<MyObjectBuilder_CubeBlock>("LargeBlockArmorBlock");
            armor.MoveItemsToConstructionStockpile(suit);
            Near($"the plugin works before {method} fails", 6, Stock(armor, "SteelPlate"));
            harmony.Patch(AccessTools.Method(crafter, method), new HarmonyMethod(typeof(LiveTest), nameof(Break)));
            Hold(Gun("WelderItem")); Give(Ore("Iron"), 500);
            armor = Block<MyObjectBuilder_CubeBlock>("LargeBlockArmorBlock");
            armor.MoveItemsToConstructionStockpile(suit);
            for (int i = 0; i < 30; i++) yield return null;
            harmony.Unpatch(AccessTools.Method(crafter, method), HarmonyPatchType.All, harmony.Id);
            Hold(Gun("WelderItem")); Give(Ore("Iron"), 500);
            armor = Block<MyObjectBuilder_CubeBlock>("LargeBlockArmorBlock");
            armor.MoveItemsToConstructionStockpile(suit);
            for (int i = 0; i < 30; i++) yield return null;
            Check($"an error in {method} turns it off", (bool)failed.GetValue(null) && Stock(armor, "SteelPlate") == 0 && Has(Ore("Iron"), 500), Contents());
            failed.SetValue(null, false);
            Set("Enabled", false); Set("Enabled", true); // makes the table again
            for (int i = 0; i < 30; i++) yield return null;
        }
    }

    private static void Broken(MyInventoryBase inventory) => Break();
    private static bool Refuse() => false;
    private static void Break() => throw new InvalidOperationException("Made by the live test");

    private string Holding() => (man.CurrentWeapon as MyEntity)?.GetType().Name ?? "nothing";
    private bool InHand(MyDefinitionId? tool) => tool == null ? man.CurrentWeapon == null : man.CurrentWeapon?.PhysicalItemDefinition?.Id == tool;

    // Fills the suit until about one part fits, many times, and compares the ore taken with the parts made
    private void FillToTheLimit(MethodInfo makeParts, string part, string ore, double cost, string welder, string[] starters, bool mass = false)
    {
        // Rounded as in the game. Size is the volume, or the mass when that is the limit
        double Size(MyDefinitionId id)
        {
            MyPhysicalItemDefinition item = MyDefinitionManager.Static.GetPhysicalItemDefinition(id);
            return (double)(MyFixedPoint)(mass ? item.Mass : item.Volume);
        }
        double Room() => (double)(mass ? suit.MaxMass - suit.CurrentMass : suit.MaxVolume - suit.CurrentVolume);
        var random = new Random(1);
        Hold(Gun(welder));
        foreach (string other in starters.Where(s => s != part)) Give(Comp(other), 1);
        int made = 0, kept = 0, lost = 0;
        for (int i = 0; i < 20000; i++)
        {
            Give(Ore(ore), Math.Round(cost + random.NextDouble() * 50, 6, MidpointRounding.ToEven));
            double room = Room() + cost * Size(Ore(ore)), part1 = Size(Comp(part));
            // Half of the tries very close to the limit, half within 2% of the part
            double veryClose = mass ? 2e-4 : 1e-5;
            double spread = i % 2 == 0 ? veryClose : 0.02 * part1;
            Give(Ore("Stone"), (room - part1 + (random.NextDouble() * 2 - 1) * spread) / Size(Ore("Stone")));
            double had = Has(Ore(ore));
            makeParts.Invoke(null, null);
            bool paidOre = Has(Ore(ore)) < had, got = Has(Comp(part)) > 0;
            if (got) made++; else if (paidOre) lost++; else kept++;
            foreach (MyDefinitionId id in new[] { Ore(ore), Ore("Stone"), Comp(part) }) suit.RemoveItemsOfType(suit.GetItemAmount(id), id);
        }
        Check($"{part} at the {(mass ? "mass" : "volume")} limit of the suit never costs ore for nothing", lost == 0 && made > 0 && kept > 0, Inv($"made {made}, not made {kept}, ore lost {lost}"));
    }

    // The check that the player's own game makes before it places a block
    private bool CanPlace(MyCubeBlockDefinition block)
    {
        MyCubeBuilder.BuildComponent.GetGridSpawnMaterials(block, MatrixD.Identity, false);
        return MyCubeBuilder.BuildComponent.HasBuildingMaterials(man);
    }
    private bool CanPlace(string subtype) => CanPlace(MyDefinitionManager.Static.GetCubeBlockDefinition(Id<MyObjectBuilder_CubeBlock>(subtype)));

    private static object FindPlugin()
    {
        const BindingFlags all = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;
        foreach (IPlugin loader in MyPlugins.Plugins)
            if (loader.GetType().GetProperty("Plugins")?.GetValue(loader) is IEnumerable wrappers)
                foreach (object wrapper in wrappers)
                    foreach (FieldInfo f in wrapper.GetType().GetFields(all))
                        if (f.GetValue(wrapper) is IPlugin p && p.GetType().FullName == "EasyWeld.Plugin") return p;
        return null;
    }
}
