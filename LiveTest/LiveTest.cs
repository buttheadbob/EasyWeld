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
using Sandbox.Game.Entities.Blocks;
using Sandbox.Game.Entities.Character;
using Sandbox.Game.Entities.Cube;
using Sandbox.Game.EntityComponents;
using Sandbox.Game.Multiplayer;
using Sandbox.Game.Weapons;
using Sandbox.Game.World;
using Sandbox.ModAPI;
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
    private Type crafter;
    private int gridIndex;
    private bool done, died;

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
            KeepAlive();
            if (!script.MoveNext()) Finish();
        }
        catch (Exception e) { fails++; SayError(e); Finish(); }
    }

    // The test takes longer than the air and the power of a suit last
    private void KeepAlive()
    {
        if (man == null || tick % 60 != 0) return;
        if (man.IsDead || man.MarkedForClose || suit.Owner != man)
        {
            if (!died) Check("the test's character is alive", false, $"dead {man.IsDead}, closed {man.MarkedForClose}, owns the suit {suit.Owner == man}, so the checks from here on mean nothing");
            died = true;
            return;
        }
        man.OxygenComponent.SuitOxygenLevel = 1;
        man.SuitBattery.ResourceSource.SetRemainingCapacityByType(MyResourceDistributorComponent.ElectricityId, 1E-05f);
        if (man.StatComp?.Health is { } health) health.Value = health.MaxValue;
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

    // A short press of the button. The game ignores a tool's trigger that is pulled again too soon, so it waits after it
    private IEnumerable<object> Click(Action during = null, int ticks = 5)
    {
        man.BeginShoot(MyShootActionEnum.PrimaryAction);
        for (int i = 0; i < ticks; i++) yield return null;
        during?.Invoke();
        man.EndShootSync(MyShootActionEnum.PrimaryAction);
        for (int i = 0; i < 40; i++) yield return null;
    }

    // What the chat command does, on for long enough to refill the suit
    private IEnumerable<object> Refill()
    {
        ToggleParts();
        for (int i = 0; i < 70; i++) yield return null;
        ToggleParts();
    }

    private void ToggleParts() => AccessTools.Method(crafter, "ToggleParts").Invoke(null, [Sync.MyId]);

    private void Place(MyCubeGrid grid, Vector3I at) =>
        grid.BuildBlocks(Vector3.Zero, MyStringHash.NullOrEmpty, [new MyCubeGrid.MyBlockLocation(Id<MyObjectBuilder_CubeBlock>("LargeBlockArmorBlock"), at, at, at, Quaternion.Identity, 0, player.Identity.IdentityId)], man.EntityId, player.Identity.IdentityId);

    private static int Grids() => MyEntities.GetEntities().OfType<MyCubeGrid>().Count();

    private void PlaceNewGrid(double z)
    {
        const BindingFlags all = BindingFlags.Static | BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;
        MethodInfo request = typeof(MyCubeBuilder).GetMethod("RequestGridSpawn", all);
        Type data = request.GetParameters()[0].ParameterType, author = data.GetField("Author", all).FieldType, position = data.GetField("Position", all).FieldType;
        object at = Activator.CreateInstance(position);
        position.GetField("Position", all).SetValue(at, new Vector3D(0, 0, z));
        position.GetField("Forward", all).SetValue(at, Vector3.Forward);
        position.GetField("Up", all).SetValue(at, Vector3.Up);
        request.Invoke(null, [Activator.CreateInstance(data, Activator.CreateInstance(author, man.EntityId, player.Identity.IdentityId), (DefinitionIdBlit)Id<MyObjectBuilder_CubeBlock>("LargeBlockArmorBlock"),
            at, false, true, new MyCubeGrid.MyBlockVisuals(0, MyStringHash.NullOrEmpty))]);
    }

    // A powered projector that shows an armor block next to itself
    private MyProjectorBase Projector(Vector3D at)
    {
        MyObjectBuilder_CubeGrid Grid(params MyObjectBuilder_CubeBlock[] blocks) => new()
        {
            GridSizeEnum = MyCubeSize.Large, IsStatic = true, PersistentFlags = MyPersistentEntityFlags2.InScene | MyPersistentEntityFlags2.Enabled,
            PositionAndOrientation = new MyPositionAndOrientation(MatrixD.CreateWorld(at)), CubeBlocks = [.. blocks],
        };
        var grid = (MyCubeGrid)MyEntities.CreateFromObjectBuilderAndAdd(Grid(
            new MyObjectBuilder_Projector { SubtypeName = "LargeProjector", Min = Vector3I.Zero, Enabled = true, ProjectionOffset = new Vector3I(-1, 0, 0) },
            new MyObjectBuilder_BatteryBlock { SubtypeName = "LargeBlockBatteryBlock", Min = new Vector3I(-1, 0, 0), Enabled = true, CurrentStoredPower = 3 }), false);
        MyProjectorBase projector = grid.GetFatBlocks().OfType<MyProjectorBase>().Single();
        ((IMyProjector)projector).SetProjectedGrid(Grid(new MyObjectBuilder_CubeBlock { SubtypeName = "LargeBlockArmorBlock", Min = Vector3I.Zero }));
        return projector;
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
        crafter = plugin?.GetType().Assembly.GetType("EasyWeld.SuitCrafter");
        Say(Inv($"efficiency {MySession.Static.AssemblerEfficiencyMultiplier}, inventory {MySession.Static.CharactersInventoryMultiplier}, creative {MySession.Static.CreativeMode}, config {config != null}"));
        Check("nobody can join the test server", MyMultiplayer.Static is MyMultiplayerServerBase { IsPasswordProtected: true }, "needs a password");
        double cost = 1.5 * 30 / MySession.Static.AssemblerEfficiencyMultiplier;

        MyIdentity identity = Sync.Players.CreateNewIdentity("Tester");
        // Players who join have serial number 0. The server has no player of its own, so it must not take this one for it
        AccessTools.Field(typeof(MyNetworkClient), "m_controlledPlayerSerialId").SetValue(Sync.Clients.LocalClient, -1);
        player = Sync.Players.CreateNewPlayer(identity, new MyPlayer.PlayerId(Sync.MyId), "Tester", true, false, true);
        man = MyCharacter.CreateCharacter(MatrixD.CreateWorld(new Vector3D(500000, 500000, 500000)), Vector3.Zero, "Tester", null, null, null, false, identityId: identity.IdentityId, addDefaultItems: false);
        player.SpawnIntoCharacter(man);
        player.Controller.TakeControl(man);
        suit = man.GetInventory();
        // The game's own animals use player numbers too, and it removes the player with them
        new Harmony("EasyWeld.LiveTest").Patch(AccessTools.Method(typeof(MyPlayerCollection), nameof(MyPlayerCollection.RemovePlayer)), new HarmonyMethod(typeof(LiveTest), nameof(KeepTester)));
        man.OnMarkForClose += _ => Say("the character is closed by " + Environment.StackTrace);
        for (int i = 0; i < 60; i++) yield return null;
        Check("player is online with a character", Sync.Players.GetOnlinePlayers().Any(p => p.Character == man) && MySession.Static.LocalHumanPlayer == null, $"dead {man.IsDead}, steam id {man.ControlSteamId == Sync.MyId}");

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
        MyDefinitionId placer = new(typeof(MyObjectBuilder_CubePlacer));
        Set("Enabled", false);
        for (int i = 0; i < 30; i++) yield return null;
        Hold(Gun("WelderItem")); Give(Ore("Iron"), 500);
        for (int i = 0; i < 60; i++) yield return null;
        armor = Block<MyObjectBuilder_CubeBlock>("LargeBlockArmorBlock");
        armor.MoveItemsToConstructionStockpile(suit);
        Near("switched off makes nothing", 0, Stock(armor, "SteelPlate"));
        Near("switched off takes no ore", 500, Has(Ore("Iron")));
        Hold(placer); Give(Gun("WelderItem"), 1); Give(Ore("Iron"), 500);
        foreach (object _ in Refill()) yield return null;
        Check("nor for a player who keeps parts", Has(Ore("Iron"), 500), Contents());
        Hold(null);
        Set("OreCost", 3f); Set("Enabled", true);
        for (int i = 0; i < 30; i++) yield return null;
        Hold(Gun("WelderItem")); Give(Ore("Iron"), 4 * cost);
        armor.MoveItemsToConstructionStockpile(suit);
        Near("ore cost 3 makes 2 plates from the ore of 4", 2, Stock(armor, "SteelPlate"));
        Hold(null);
        Set("OreCost", 0.5f);
        for (int i = 0; i < 30; i++) yield return null;
        Hold(Gun("WelderItem")); Give(Ore("Iron"), 2 * cost);
        armor = Block<MyObjectBuilder_CubeBlock>("LargeBlockArmorBlock");
        armor.MoveItemsToConstructionStockpile(suit);
        Near("an ore cost below 1.5 counts as 1.5", 2, Stock(armor, "SteelPlate"));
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
        Near("creative tools use no ore", 500, Has(Ore("Iron")));
        Hold(placer); Give(Gun("Welder4Item"), 1); Give(Ore("Iron"), 500);
        foreach (object _ in Refill()) yield return null;
        Check("nor for a player who keeps parts and has them", Has(Ore("Iron"), 500), Contents());
        MySession.Static.EnableCreativeTools(Sync.MyId, false);
        Hold(null);

        // 7 starter parts
        string[] starters = ["SteelPlate", "InteriorPlate", "Construction", "Girder", "SmallTube"];
        double starterOre = 1.5 * (21 + 3 + 8 + 6 + 5) / 0.7 / MySession.Static.AssemblerEfficiencyMultiplier;
        Hold(Gun("WelderItem")); Give(Ore("Iron"), 500);
        for (int i = 0; i < 60; i++) yield return null;
        Check("a welder in hand makes nothing", starters.All(s => Has(Comp(s)) == 0) && Has(Ore("Iron"), 500), Contents());
        man.BeginShoot(MyShootActionEnum.PrimaryAction);
        for (int i = 0; i < 60; i++) yield return null;
        bool held = man.IsShooting(MyShootActionEnum.PrimaryAction);
        man.EndShootSync(MyShootActionEnum.PrimaryAction);
        Check("nor with the trigger held at nothing", held && starters.All(s => Has(Comp(s)) == 0) && Has(Ore("Iron"), 500), Contents());

        Hold(placer); Give(Ore("Iron"), 500);
        Say("holding " + (man.CurrentWeapon as MyEntity)?.GetType().Name);
        foreach (object _ in Refill()) yield return null;
        Check("keeping parts without a welder makes nothing", starters.All(s => Has(Comp(s)) == 0) && Has(Ore("Iron"), 500), Contents());
        Give(Gun("WelderItem"), 1);
        for (int i = 0; i < 120; i++) yield return null;
        Check("holding a block makes nothing", starters.All(s => Has(Comp(s)) == 0) && Has(Ore("Iron"), 500) && !CanPlace("LargeBlockArmorBlock"), Contents());
        foreach (object _ in Click()) yield return null;
        Check("nor does a click that the player's game refused", man.CurrentWeapon != null && starters.All(s => Has(Comp(s)) == 0) && Has(Ore("Iron"), 500), $"holding {Holding()}, {Contents()}");
        foreach (object _ in Refill()) yield return null;
        Check("keeping parts makes one of each starter part", starters.All(s => Has(Comp(s), 1)) && CanPlace("LargeBlockArmorBlock"), Contents());
        Near("for their ore", 500 - starterOre, Has(Ore("Iron")));
        foreach (object _ in Refill()) yield return null;
        Near("and no more", 500 - starterOre, Has(Ore("Iron")));

        // 7a0 none are made while welding, as the game would move them into the block
        Hold(Gun("WelderItem")); Give(Ore("Iron"), 500);
        for (int i = 0; i < 60; i++) yield return null;
        man.BeginShoot(MyShootActionEnum.PrimaryAction);
        ToggleParts();
        for (int i = 0; i < 70; i++) yield return null;
        held = man.IsShooting(MyShootActionEnum.PrimaryAction);
        Check("no parts are kept while the trigger of a welder is held", held && starters.All(s => Has(Comp(s)) == 0) && Has(Ore("Iron"), 500), Contents());
        man.EndShootSync(MyShootActionEnum.PrimaryAction);
        for (int i = 0; i < 70; i++) yield return null;
        ToggleParts();
        Check("and they are after it", starters.All(s => Has(Comp(s), 1)), Contents());

        // 7a a block is really placed during the click, the way a player's game asks for it
        MyCubeGrid built = Block<MyObjectBuilder_CubeBlock>("LargeBlockArmorBlock").CubeGrid;
        foreach ((bool on, int plates, int left, double price) in new[] { (false, 1, 0, 0d), (true, 1, 1, cost), (true, 5, 4, 0d) })
        {
            Hold(placer); Give(Gun("WelderItem"), 1); Give(Ore("Iron"), 500); Give(Comp("SteelPlate"), plates);
            int size = built.BlocksCount;
            foreach (object _ in Click(() =>
            {
                if (on) ToggleParts();
                Place(built, new Vector3I(size, 0, 0));
                if (on) ToggleParts();
            })) yield return null;
            Near(Inv($"keeping parts {on}, with {plates} plates in the suit the block is placed"), size + 1, built.BlocksCount);
            Near("the suit then has", left, Has(Comp("SteelPlate")));
            Near("the ore left is", 500 - price, Has(Ore("Iron")));
            Check("no other part is made", starters.Skip(1).All(s => Has(Comp(s)) == 0), Contents());
        }
        built.Close();
        for (int i = 0; i < 30; i++) yield return null;

        // 7a2 the first block of a new grid. The button is released before the game has made the grid
        foreach (bool on in new[] { false, true })
        {
            Hold(placer); Give(Gun("WelderItem"), 1); Give(Ore("Iron"), 500); Give(Comp("SteelPlate"), 1);
            int grids = Grids();
            if (on) ToggleParts();
            foreach (object _ in Click(() => PlaceNewGrid(on ? 100 : 50))) yield return null;
            for (int i = 0; i < 60; i++) yield return null;
            if (on) ToggleParts();
            Near("a new grid is placed", grids + 1, Grids());
            Check(on ? "keeping parts makes its plate again" : "and nothing is made without that", starters.All(s => Has(Comp(s), on ? 1 : 0)) && Has(Ore("Iron"), on ? 500 - starterOre : 500), Contents());
        }

        // 7b with a block in hand the best welder in the suit counts, also when it isn't the first
        Hold(placer); Give(Gun("WelderItem"), 1); Give(Gun("Welder4Item"), 1); Give(Gun("Welder2Item"), 1); Give(Ore("Iron"), 100); Give(Ore("Silicon"), 100);
        foreach (object _ in Refill()) yield return null;
        Near("the best welder in the suit decides", 1, Has(Comp("BulletproofGlass")));

        // 7b3 pointing at a block makes nothing. Only welding does
        Hold(Gun("Welder2Item")); Give(Ore("Iron"), 1500);
        MatrixD view = man.GetHeadMatrix(true);
        assembler = Block<MyObjectBuilder_Assembler>("BasicAssembler", view.Translation + view.Forward * 2.4);
        assembler.MoveItemsToConstructionStockpile(suit);
        Check("the block waits for motors", Stock(assembler, "Motor") == 0 && Missing(assembler).ContainsKey("Motor"), Text(Missing(assembler)));
        Give(Ore("Nickel"), 6.5);
        for (int i = 0; i < 60; i++) yield return null;
        Check("pointing at a block makes nothing", Has(Comp("Motor")) == 0 && Has(Ore("Nickel"), 6.5) && Stock(assembler, "Motor") == 0, Contents());
        assembler.MoveItemsToConstructionStockpile(suit);
        Near("welding does", 1, Stock(assembler, "Motor"));
        assembler.CubeGrid.Close();
        for (int i = 0; i < 30; i++) yield return null;

        // 7b4 a suit split into many stacks is left alone until it has fewer
        MyDefinitionId[] others = MyDefinitionManager.Static.GetPhysicalItemDefinitions().Select(d => d.Id)
            .Where(d => (d.TypeId == typeof(MyObjectBuilder_Ore) || d.TypeId == typeof(MyObjectBuilder_Ingot)) && d != Ore("Iron")).ToArray();
        MyDefinitionId[] more = MyDefinitionManager.Static.GetPhysicalItemDefinitions().Where(d => d is MyComponentDefinition && d.Volume < 0.01 && !d.Id.SubtypeName.StartsWith("EW", StringComparison.Ordinal))
            .Select(d => d.Id).Where(d => d != Comp("SteelPlate")).ToArray();
        Hold(Gun("WelderItem")); Give(Ore("Iron"), 300);
        foreach (MyDefinitionId id in others.Concat(more).Take(29)) Give(id, 1);
        Near("31 stacks in the suit", 31, suit.ItemCount);
        armor = Block<MyObjectBuilder_CubeBlock>("LargeBlockArmorBlock");
        armor.MoveItemsToConstructionStockpile(suit);
        for (int i = 0; i < 30; i++) yield return null;
        Check("make nothing", Stock(armor, "SteelPlate") == 0 && Has(Comp("SteelPlate")) == 0 && Has(Ore("Iron"), 300), Contents());
        suit.RemoveItemsOfType(1, others[0]);
        Near("30 stacks in the suit", 30, suit.ItemCount);
        armor.MoveItemsToConstructionStockpile(suit);
        Near("make plates again", 20, Stock(armor, "SteelPlate"));
        foreach ((int stacks, int plates) in new[] { (31, 0), (30, 0), (29, 1) })
        {
            Hold(placer); Give(Gun("WelderItem"), 1); Give(Ore("Iron"), 100);
            foreach (MyDefinitionId id in others.Concat(more).Take(stacks - 2)) Give(id, 1);
            Near("stacks with a block in hand", stacks, suit.ItemCount);
            foreach (object _ in Refill()) yield return null;
            Near("keeping parts then makes", plates, Has(Comp("SteelPlate")));
            Near("which leaves this many stacks", stacks + plates, suit.ItemCount);
        }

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
        Hold(placer); Give(Gun("Welder4Item"), 1);
        foreach ((string ore, int amount) in new[] { ("Iron", 100), ("Nickel", 50), ("Cobalt", 50), ("Magnesium", 1000) }) Give(Ore(ore), amount);
        foreach (object _ in Refill()) yield return null;
        Near("the welder makes a Prototech Panel", 1, Has(Comp("PrototechPanel")));
        Near("for the ore of its full recipe", 100 - 1.5 * 35 / 0.7, Has(Ore("Iron")));
        for (int i = 0; i < lists.Length; i++) Set(ListOptions[i], lists[i]);
        for (int i = 0; i < 30; i++) yield return null;

        // 8 full suit: nothing is lost and nothing churns
        Hold(placer); Give(Gun("WelderItem"), 1);
        double fill = Math.Floor((double)suit.ComputeAmountThatFits(Ore("Iron")));
        Give(Ore("Iron"), fill);
        int floating = MyEntities.GetEntities().OfType<MyFloatingObject>().Count();
        foreach (object _ in Refill()) yield return null;
        double after = Has(Ore("Iron"));
        double paid = new[] { ("SteelPlate", 21), ("InteriorPlate", 3), ("Construction", 8), ("Girder", 6), ("SmallTube", 5) }.Sum(p => Has(Comp(p.Item1)) * p.Item2 * 1.5 / 0.7 / MySession.Static.AssemblerEfficiencyMultiplier);
        Say(Inv($"full suit with {fill} ore: {Contents()}, volume {suit.CurrentVolume}/{suit.MaxVolume}"));
        Near("full suit: ore taken matches the parts made", fill - paid, after);
        Check("full suit: every part is there", starters.All(s => Has(Comp(s), 1)), Contents());
        foreach (object _ in Refill()) yield return null;
        Near("full suit: ore stays put afterwards", after, Has(Ore("Iron")));
        Near("nothing dropped on the ground", floating, MyEntities.GetEntities().OfType<MyFloatingObject>().Count());

        // 8a2 a suit without any room still gets the first of each part, and nothing beyond that
        Hold(placer); Give(Gun("WelderItem"), 1);
        Give(Ore("Iron"), starterOre + 100);
        Give(Ore("Stone"), Math.Floor((double)suit.ComputeAmountThatFits(Ore("Stone"))));
        double most = starters.Sum(s => MyDefinitionManager.Static.GetPhysicalItemDefinition(Comp(s)).Volume);
        foreach (object _ in Refill()) yield return null;
        Check("full of stone: every part is there", starters.All(s => Has(Comp(s), 1)), Contents());
        Near("for their ore", 100, Has(Ore("Iron")));
        Check("and the suit is over its limit by no more than them", (double)(suit.CurrentVolume - suit.MaxVolume) <= most, Inv($"volume {suit.CurrentVolume}/{suit.MaxVolume}"));
        suit.RemoveItemsOfType(1, Comp("InteriorPlate"));
        foreach (object _ in Refill()) yield return null;
        Near("a used one is made again, but no more", 1, Has(Comp("InteriorPlate")));

        // 8c the search box of the component lists, asked the way Quasar does
        MethodInfo query = AppDomain.CurrentDomain.GetAssemblies().Where(a => a.GetName().Name == "PluginSdk").Select(a => a.GetType("PluginSdk.Config.ConfigLookups")).FirstOrDefault(t => t != null)?.GetMethod("QueryJson");
        string Find(string text) => (string)query?.Invoke(null, [config.GetType(), "components", text, 200]) ?? "";
        Check("the search finds a component by its name in the game", Find("radio-comm").Contains("\"value\":\"RadioCommunication\",\"caption\":\"Radio-comm Comp.\"", StringComparison.Ordinal), Find("radio-comm"));
        string[] canBeMade = ["SteelPlate", "InteriorPlate", "Construction", "Girder", "SmallTube", "LargeTube", "Motor", "Computer", "Display", "BulletproofGlass", "SolarCell", "PowerCell",
            "RadioCommunication", "Detector", "MetalGrid", "Thrust", "Reactor", "GravityGenerator", "Medical", "Explosives", "Superconductor", "Canvas", "PrototechPanel", "EWTestPlate", "EWWeightless", "EWCrate"];
        string[] offers = Find("").Split("\"value\":\"").Skip(1).Select(s => s.Split('"')[0]).ToArray();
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

        for (int i = 0; i < 30; i++) yield return null; // the game ignores a trigger that is pulled again too soon
        man.BeginShoot(MyShootActionEnum.PrimaryAction);
        for (int i = 0; i < 60; i++) yield return null;
        Check("the trigger held on a finished block makes nothing", man.IsShooting(MyShootActionEnum.PrimaryAction) && starters.All(s => Has(Comp(s)) == 0), Contents());
        man.EndShootSync(MyShootActionEnum.PrimaryAction);
        armor.CubeGrid.Close();
        for (int i = 0; i < 30; i++) yield return null;

        // 9a a block shown by a real projector. The player's game asks for it once its first component is in the suit
        Hold(Gun("WelderItem")); Give(Ore("Iron"), 1000);
        head = man.GetHeadMatrix(true);
        MyProjectorBase projector = Projector(head.Translation + head.Forward * 2.4 - new Vector3D(2.5, 0, 0));
        for (int i = 0; i < 300 && projector.ProjectedGrid == null; i++) yield return null;
        for (int i = 0; i < 120; i++) yield return null;
        MySlimBlock shown = projector.ProjectedGrid?.GetBlocks().FirstOrDefault();
        Check("the projector shows a block in front of the welder", shown != null && projector.CanBuild(shown, true) == BuildCheckResult.OK, shown == null ? $"works {projector.IsWorking}" : Inv($"{projector.CanBuild(shown, true)}, {Vector3D.Distance(shown.WorldPosition, head.Translation)} m away"));
        Check("pointing at it makes nothing", starters.All(s => Has(Comp(s)) == 0) && Has(Ore("Iron"), 1000), Contents());
        man.BeginShoot(MyShootActionEnum.PrimaryAction);
        for (int i = 0; i < 90; i++) yield return null;
        Check("welding it makes its first part and no other", Has(Comp("SteelPlate"), 1) && starters.Skip(1).All(s => Has(Comp(s)) == 0) && Has(Ore("Iron"), 1000 - cost), Contents());
        if (shown != null) projector.Build(shown, player.Identity.IdentityId, man.EntityId, true, player.Identity.IdentityId);
        for (int i = 0; i < 900 && !(projector.CubeGrid.GetCubeBlock(new Vector3I(1, 0, 0)) is { IsFullIntegrity: true }); i++) yield return null;
        man.EndShootSync(MyShootActionEnum.PrimaryAction);
        MySlimBlock welded = projector.CubeGrid.GetCubeBlock(new Vector3I(1, 0, 0));
        Check("and the held trigger welds it to the end", welded is { IsFullIntegrity: true }, Inv($"integrity {welded?.Integrity} of {welded?.MaxIntegrity}, {Contents()}"));
        Near("for the ore of its plates", 1000 - 25 * cost, Has(Ore("Iron")));
        projector.CubeGrid.Close();
        for (int i = 0; i < 30; i++) yield return null;

        // 9b the trigger held at a step that lacks nickel. Nothing may use up the iron the motors need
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
        Near("and no plate goes into the last step", 0, latePlates);
        // 9c pulling the trigger again and again costs nothing while the nickel is missing
        double iron = Has(Ore("Iron"));
        for (int pull = 0; pull < 6; pull++)
        {
            man.BeginShoot(MyShootActionEnum.PrimaryAction);
            for (int i = 0; i < 40; i++) yield return null;
            man.EndShootSync(MyShootActionEnum.PrimaryAction);
            for (int i = 0; i < 40; i++) yield return null;
        }
        Near("six more pulls cost no iron", iron, Has(Ore("Iron")));
        latePlates = 20 - (Missing(assembler).TryGetValue("SteelPlate", out gone) ? gone : 0);
        Near("so no plate is in the last step", 0, latePlates);
        // With the nickel, everything that is there gets used
        Give(Ore("Nickel"), 70);
        assembler.MoveItemsToConstructionStockpile(suit);
        Near("with nickel the block gets its motors", 0, Missing(assembler).TryGetValue("Motor", out gone) ? gone : 0);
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
        Hold(placer); Give(Gun("Welder4Item"), 1); Give(Ore("EWTestium"), 200); Give(Ore("Iron"), 200);
        foreach (object _ in Refill()) yield return null;
        Check("nor made for the suit", starters.All(s => Has(Comp(s), 1)) && Has(Comp("EWTestPlate")) == 0, Contents());
        Check("so the mod's block can't be placed", !CanPlace("EWTestBlock"), Contents());

        Set("ProficientWelder", new List<string> { "BulletproofGlass", "SolarCell", "PowerCell", "EWTestPlate", "EWPrivatePlate" });
        foreach (object _ in Enumerable.Range(0, 30)) yield return null;
        Hold(Gun("Welder2Item")); Give(Ore("EWTestium"), 200); Give(Ore("Iron"), 200);
        modBlock = Block<MyObjectBuilder_CubeBlock>("EWTestBlock");
        modBlock.MoveItemsToConstructionStockpile(suit);
        Near("a welder below the one with the list can't make it", 0, Stock(modBlock, "EWTestPlate"));
        Hold(placer); Give(Gun("Welder2Item"), 1); Give(Ore("EWTestium"), 200); Give(Ore("Iron"), 200);
        foreach (object _ in Refill()) yield return null;
        Check("nor make it for the suit", starters.All(s => Has(Comp(s), 1)) && Has(Comp("EWTestPlate")) == 0, Contents());
        Hold(Gun("Welder3Item")); Give(Ore("EWTestium"), 200); Give(Ore("Iron"), 200);
        modBlock = Block<MyObjectBuilder_CubeBlock>("EWTestBlock");
        modBlock.MoveItemsToConstructionStockpile(suit);
        Near("the welder with the list makes the mod's part", modPlates, Stock(modBlock, "EWTestPlate"));
        Near("for the mod's ore", 200 - modPlates * testOre, Has(Ore("EWTestium")));
        Near("and iron", 200 - modPlates * ironOre - 3 * cost, Has(Ore("Iron")));

        Hold(placer); Give(Gun("Welder4Item"), 1); Give(Ore("EWTestium"), 200); Give(Ore("Iron"), 200);
        foreach (object _ in Refill()) yield return null;
        Check("keeping parts makes the mod's part too", starters.All(s => Has(Comp(s), 1)) && Has(Comp("EWTestPlate"), 1), Contents());
        Near("for the mod's ore", 200 - testOre, Has(Ore("EWTestium")));
        Hold(Gun("Welder4Item")); Give(Ore("EWTestium"), 200); Give(Ore("Iron"), 200);
        head = man.GetHeadMatrix(true);
        modBlock = Block<MyObjectBuilder_CubeBlock>("EWTestBlock", head.Translation + head.Forward * 2.4);
        for (int i = 0; i < 60; i++) yield return null;
        before = modBlock.Integrity;
        man.BeginShoot(MyShootActionEnum.PrimaryAction);
        for (int i = 0; i < 900 && !modBlock.IsFullIntegrity; i++) yield return null;
        man.EndShootSync(MyShootActionEnum.PrimaryAction);
        Check("holding the trigger welds the mod's block from ore", modBlock.IsFullIntegrity, Inv($"integrity {before} to {modBlock.Integrity} of {modBlock.MaxIntegrity}, suit: {Contents()}"));

        // 11 with the parts kept, every block whose first component ore can make can be placed
        Hold(placer); Give(Gun("Welder4Item"), 1);
        foreach (string ore in new[] { "Iron", "Nickel", "Silicon", "Cobalt", "EWTestium" }) Give(Ore(ore), 100);
        Check("the mod's block can't be placed before the part is made", !CanPlace("EWTestBlock"), Contents());
        foreach (object _ in Refill()) yield return null;
        Check("and can with it", CanPlace("EWTestBlock"), Contents());
        List<MyCubeBlockDefinition> blocks = MyDefinitionManager.Static.GetAllDefinitions().OfType<MyCubeBlockDefinition>().Where(b => b.Public && b.AvailableInSurvival && b.Components?.Length > 0).ToList();
        var refused = blocks.Where(b => !CanPlace(b)).GroupBy(b => b.Components[0].Definition.Id.SubtypeName, StringComparer.Ordinal).ToDictionary(g => g.Key, g => g.Count(), StringComparer.Ordinal);
        string[] offered = ["EWTestPlate", .. ListOptions.SelectMany(l => (List<string>)config.GetType().GetProperty(l).GetValue(config))];
        Check("every block that starts with a listed component can be placed", blocks.Count > 1000 && !refused.Keys.Any(k => offered.Contains(k, StringComparer.Ordinal)), Inv($"{blocks.Count - refused.Values.Sum()} of {blocks.Count} blocks, the others start with {Text(refused)}"));

        // 12 odd parts from mods: one without mass, and one that the game turns into a block item
        Set("ProficientWelder", new List<string> { "EWWeightless", "EWCrate" });
        for (int i = 0; i < 30; i++) yield return null;
        Hold(placer); Give(Gun("Welder3Item"), 1); Give(Ore("EWTestium"), 1000);
        foreach (object _ in Refill()) yield return null;
        Check("a part without mass is made", Has(Comp("EWWeightless"), 1) && CanPlace("EWWeightlessBlock"), Contents());
        Near("a part that becomes a block item takes no ore", 900, Has(Ore("EWTestium")));

        // 13 another plugin refuses to fill the block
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

        // 14 an error stops nothing
        foreach ((string method, Type[] parameters) in new[]
        {
            ("FillStockpile", new[] { typeof(MySlimBlock), typeof(MyConstructionStockpile), typeof(MyInventoryBase) }),
            ("MakeForSuit", [typeof(MyCharacter), typeof(int), typeof(IEnumerable<string>)]),
            ("BlockPlaced", [typeof(MyCharacter), typeof(IEnumerable<string>)]),
            ("FindProjectedBlock", [typeof(MyCasterComponent), typeof(float)]), // of the game. .NET can build the plugin's own method into its caller
        })
        {
            MethodInfo target = AccessTools.Method(method == "FindProjectedBlock" ? typeof(MyWelder) : crafter, method, parameters);
            harmony.Patch(target, new HarmonyMethod(typeof(LiveTest), nameof(Break)));
            armor = Block<MyObjectBuilder_CubeBlock>("LargeBlockArmorBlock");
            bool placing = method is "MakeForSuit" or "BlockPlaced";
            Hold(placing ? placer : Gun("WelderItem"));
            if (placing) Give(Gun("WelderItem"), 1);
            Give(Ore("Iron"), 500);
            if (method == "BlockPlaced") Give(Comp("SteelPlate"), 1);
            if (method == "FindProjectedBlock")
                for (int i = 0; i < 60; i++) yield return null; // the welder has no power right after it is taken in hand
            int brokenBefore = broken;
            if (method == "FillStockpile") armor.MoveItemsToConstructionStockpile(suit);
            else if (method == "MakeForSuit") foreach (object _ in Refill()) yield return null;
            else foreach (object _ in Click(method == "BlockPlaced" ? () => Place(armor.CubeGrid, new Vector3I(1, 0, 0)) : null, 30)) yield return null;
            harmony.Unpatch(target, HarmonyPatchType.All, harmony.Id);
            Check($"an error in {method} makes nothing and costs nothing", broken > brokenBefore && Stock(armor, "SteelPlate") == 0 && starters.All(s => Has(Comp(s)) == 0) && Has(Ore("Iron"), 500), Inv($"{broken - brokenBefore} errors, {Stock(armor, "SteelPlate")} plates, {Contents()}"));
            Hold(Gun("WelderItem")); Give(Ore("Iron"), 500);
            armor = Block<MyObjectBuilder_CubeBlock>("LargeBlockArmorBlock");
            armor.MoveItemsToConstructionStockpile(suit);
            Check($"and the plugin works on its own after {method} failed", Stock(armor, "SteelPlate") > 20, Contents());
            Hold(placer); Give(Gun("WelderItem"), 1); Give(Ore("Iron"), 500);
            foreach (object _ in Refill()) yield return null;
            Check("also for keeping parts", starters.All(s => Has(Comp(s), 1)), Contents());
        }

        // 15 recipes that can't be read leave the old ones in use, and are read again ten seconds later
        MethodInfo create = crafter.Assembly.GetType("EasyWeld.ConversionTable").GetMethods(BindingFlags.Static | BindingFlags.Public).Single(m => m.Name == "Create" && m.GetParameters().Length > 3);
        harmony.Patch(create, new HarmonyMethod(typeof(LiveTest), nameof(Break)));
        Set("OreCost", 3f);
        for (int i = 0; i < 60; i++) yield return null;
        harmony.Unpatch(create, HarmonyPatchType.All, harmony.Id);
        foreach (int plates in new[] { 4, 2 })
        {
            Hold(Gun("WelderItem")); Give(Ore("Iron"), 4 * cost);
            armor = Block<MyObjectBuilder_CubeBlock>("LargeBlockArmorBlock");
            armor.MoveItemsToConstructionStockpile(suit);
            Near(plates == 4 ? "the old recipes stay in use after an error" : "the new ones follow by themselves", plates, Stock(armor, "SteelPlate"));
            Hold(null);
            for (int i = 0; i < 660; i++) yield return null;
        }
        Set("OreCost", 1.5f);
        for (int i = 0; i < 30; i++) yield return null;
        Check("everything the test gave the player fitted", notAdded == 0, Inv($"{notAdded} items did not"));
    }

    private static bool Refuse() => false;
    private static bool KeepTester(MyPlayer player) => player?.DisplayName != "Tester";
    private static int broken;
    private static void Break()
    {
        broken++;
        throw new InvalidOperationException("Made by the live test");
    }

    private string Holding() => (man.CurrentWeapon as MyEntity)?.GetType().Name ?? "nothing";
    private bool InHand(MyDefinitionId? tool) => tool == null ? man.CurrentWeapon == null : man.CurrentWeapon?.PhysicalItemDefinition?.Id == tool;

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
