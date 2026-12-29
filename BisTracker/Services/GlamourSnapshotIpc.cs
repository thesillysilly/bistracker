using System;
using System.Linq;
using Dalamud.Plugin.Ipc;

namespace BisTracker.Services;

/// <summary>
/// Talks to the Glamour Snapshot plugin through its flag API, so BiS items get the same red dot
/// as its wish list in the loot window, Market board and vendors. Local IPC only, nothing goes online.
/// </summary>
public sealed class GlamourSnapshotIpc
{
    private const string InternalName = "GlamourSnapshot";
    private const int MinApiVersion = 1;

    private readonly ICallGateSubscriber<int> apiVersion;
    private readonly ICallGateSubscriber<string, uint[], int> setFlags;
    private readonly ICallGateSubscriber<string, object> clearFlags;

    private DateTime lastCheck = DateTime.MinValue;
    private bool available;

    public GlamourSnapshotIpc()
    {
        apiVersion = Plugin.PluginInterface.GetIpcSubscriber<int>("GlamourSnapshot.ApiVersion");
        setFlags = Plugin.PluginInterface.GetIpcSubscriber<string, uint[], int>("GlamourSnapshot.SetFlags.V1");
        clearFlags = Plugin.PluginInterface.GetIpcSubscriber<string, object>("GlamourSnapshot.ClearFlags.V1");
    }

    /// <summary>True when Glamour Snapshot 1.8.0 or later is loaded (re-checked at most every 2 s).</summary>
    public bool Available
    {
        get
        {
            if ((DateTime.Now - lastCheck).TotalSeconds < 2)
                return available;
            lastCheck = DateTime.Now;

            available = false;
            try
            {
                bool loaded = Plugin.PluginInterface.InstalledPlugins.Any(p => p.InternalName == InternalName && p.IsLoaded);
                available = loaded && apiVersion.InvokeFunc() >= MinApiVersion;
            }
            catch (Exception)
            {
                // Not installed, too old (no flag API), or still loading.
            }
            return available;
        }
    }

    /// <summary>Flags items under a source name, replacing that source's earlier flags. Returns the count, or -1 on failure.</summary>
    public int SetFlags(string source, uint[] items)
    {
        try
        {
            return setFlags.InvokeFunc(source, items);
        }
        catch (Exception ex)
        {
            Plugin.Log.Warning(ex, "Glamour Snapshot SetFlags failed");
            lastCheck = DateTime.MinValue; // re-check availability next time
            return -1;
        }
    }

    public bool ClearFlags(string source)
    {
        try
        {
            clearFlags.InvokeAction(source);
            return true;
        }
        catch (Exception ex)
        {
            Plugin.Log.Warning(ex, "Glamour Snapshot ClearFlags failed");
            return false;
        }
    }
}
