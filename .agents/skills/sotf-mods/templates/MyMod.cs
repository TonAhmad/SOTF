using RedLoader;
using SonsSdk;
using SonsSdk.Attributes;
using SonsSdk.Networking;
using TheForest.Utils;
using UnityEngine;

namespace MyMod;

public class MyMod : SonsMod, ICustomSaveable<MyMod.Data>, IOnBeforeLoadSaveReceiver
{
    public class Data
    {
        public int Version = 1;
        public List<float> Values = new();
    }

    static readonly HashSet<string> Errors = new();
    static Data _state = new();
    bool _setup;

    public MyMod() => HarmonyPatchAll = true;

    public string Name => "MyMod";
    public bool IncludeInPlayerSave => false;
    public Data Save() => _state;

    public void Load(Data data)
    {
        if (BoltNetwork.isClient) return;
        _state = data ?? new Data();
    }

    protected override void OnSdkInitialized() => Setup();

    public void OnBeforeLoadSave() => Setup();

    protected override void OnGameStart()
    {
        Setup();
        if (BoltNetwork.isClient) Net.Event.AskState();
    }

    void Setup()
    {
        if (_setup) return;
        _setup = true;
        SonsSaveTools.Register(this);
        Packets.Register(Net.Event);
        GlobalEvents.OnUpdate.Subscribe(Tick);
        SdkEvents.OnSonsSceneInitialized.Subscribe(scene =>
        {
            if (scene == ESonsScene.Title) _state = new Data();
        });
    }

    static float _next;

    static void Tick()
    {
        if (Time.time < _next || !LocalPlayer.IsInWorld) return;
        _next = Time.time + 0.25f;
        try
        {
        }
        catch (Exception e)
        {
            if (Errors.Add(e.Message)) RLog.Error("[MyMod] " + e);
        }
    }

    public static Data State => _state;

    public static void Apply(Data data) => _state = data;

    [DebugCommand("mymod")]
    static void Command(string args) => RLog.Msg($"[MyMod] values={_state.Values.Count}");
}
