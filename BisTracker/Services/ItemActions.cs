using System;
using System.Linq;
using Dalamud.Bindings.ImGui;
using Dalamud.Game.Text.SeStringHandling;
using FFXIVClientStructs.FFXIV.Client.UI.Agent;

namespace BisTracker.Services;

/// <summary>Per-item actions: Allagan Tools "More Information", copy name, link in chat.</summary>
public static class ItemActions
{
    private const string AllaganToolsInternalName = "InventoryTools";

    private static DateTime lastLoadedCheck = DateTime.MinValue;
    private static bool allaganLoaded;

    /// <summary>True if Allagan Tools is installed and loaded (re-checked at most every 2 s).</summary>
    public static bool AllaganToolsLoaded
    {
        get
        {
            if ((DateTime.Now - lastLoadedCheck).TotalSeconds > 2)
            {
                lastLoadedCheck = DateTime.Now;
                allaganLoaded = Plugin.PluginInterface.InstalledPlugins
                    .Any(p => p.InternalName == AllaganToolsInternalName && p.IsLoaded);
            }
            return allaganLoaded;
        }
    }

    /// <summary>Opens Allagan Tools' item window via its "/moreinfo &lt;itemId&gt;" command.</summary>
    public static void OpenMoreInfo(uint itemId)
    {
        if (!AllaganToolsLoaded)
            return;
        Plugin.CommandManager.ProcessCommand($"/moreinfo {itemId % 500_000}");
    }

    public static void CopyName(string name)
    {
        ImGui.SetClipboardText(name);
    }

    /// <summary>
    /// Same as the game's "Link" context-menu option: puts the item link into your chat input,
    /// ready to send in whatever channel you're typing in. Falls back to printing a clickable
    /// link in your own chat log if the chat agent isn't available.
    /// </summary>
    public static unsafe void LinkInChat(uint itemId)
    {
        itemId %= 500_000;
        try
        {
            var agent = AgentChatLog.Instance();
            if (agent != null)
            {
                agent->LinkItem(itemId);
                return;
            }
        }
        catch (Exception ex)
        {
            Plugin.Log.Warning(ex, "LinkItem failed, falling back to chat log link");
        }

        Plugin.ChatGui.Print(new SeStringBuilder().AddItemLink(itemId, false).Build());
    }
}
