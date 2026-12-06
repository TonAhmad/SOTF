using System.Reflection;
using RedLoader;
using RedLoader.Utils;
using SonsSdk;
using UnityEngine;

namespace LiveBridge;

public class LiveBridge : SonsMod
{
    static readonly string Dll = Path.Combine(LoaderEnvironment.GameRootDirectory, "Scripts", "Live.dll");
    static DateTime _seen;

    protected override void OnSdkInitialized()
    {
        _seen = Stamp();
        GlobalEvents.OnUpdate.Subscribe(Tick);
    }

    static DateTime Stamp() => File.Exists(Dll) ? File.GetLastWriteTimeUtc(Dll) : default;

    static void Tick()
    {
        if (Time.frameCount % 30 != 0 || Stamp() == _seen) return;
        _seen = Stamp();
        try
        {
            var pdb = Path.ChangeExtension(Dll, ".pdb");
            var asm = Assembly.Load(File.ReadAllBytes(Dll), File.Exists(pdb) ? File.ReadAllBytes(pdb) : null);
            asm.GetType("Live")!.GetMethod("Start")!.Invoke(null, null);
        }
        catch (Exception e) { RLog.Error("[live] " + e); }
    }
}
