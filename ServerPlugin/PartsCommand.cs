using PluginSdk.Commands;
using VRage.Game.ModAPI;

namespace EasyWeld;

/// <summary>The chat command !easyweld. Every player can use it, for their own suit only.</summary>
[CommandRoot("easyweld", Plugin.Name, "Keeps the components that blocks start with in your suit, made from your ore")]
public sealed class PartsCommand : CommandModule
{
    [Command("", "Switches it on or off for you, until the server restarts")]
    [Permission(MyPromoteLevel.None)]
    public string Toggle()
    {
        if (SuitCrafter.Table == null)
            return "EasyWeld is switched off on this server.";
        return SuitCrafter.ToggleParts(Context.Caller.SteamId)
            ? "On. One of each component that blocks start with stays in your suit, made from your ore. It needs a welder in the suit."
            : "Off. No components are made ahead for you any more.";
    }
}
