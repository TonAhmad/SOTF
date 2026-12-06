using System.Collections;
using System.Reflection;
using HarmonyLib;
using RedLoader;
using SonsSdk;
using TheForest.Utils;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.InputSystem.LowLevel;
using Object = UnityEngine.Object;

public static class Live
{
    public static void Log(object o) => RLog.Msg("[live] " + o);
    static readonly string Out = Path.Combine(Path.GetTempPath(), "sotf-live");

    public static void Start()
    {
        Log("start");
        Run().RunCoro();
    }

    static IEnumerator Run()
    {
        var e = Body();
        while (true)
        {
            try { if (!e.MoveNext()) break; }
            catch (Exception x) { Log("EXC " + x); break; }
            yield return e.Current;
        }
        Log("done");
    }

    static IEnumerator Body()
    {
        Log($"inWorld={LocalPlayer.IsInWorld} pos={(LocalPlayer.Transform ? LocalPlayer.Transform.position : Vector3.zero)}");
        yield return null;
    }

    static void Look(Vector3 target)
    {
        var d = (target - LocalPlayer.MainCamTr.position).normalized;
        foreach (var r in LocalPlayer.Transform.GetComponentsInChildren<SimpleMouseRotator>(true))
        {
            if (r.transform == LocalPlayer.Transform) r.transform.rotation = Quaternion.Euler(0, Mathf.Atan2(d.x, d.z) * Mathf.Rad2Deg, 0);
            else r.transform.localRotation = Quaternion.Euler(-Mathf.Asin(d.y) * Mathf.Rad2Deg, 0, 0);
            r._originalRotation = Quaternion.identity;
            r.GrabCurrentRotation();
        }
    }

    static IEnumerator Aim(Vector3 target, float tol = 1f)
    {
        var m = Mouse.current;
        for (var k = 0; k < 120; k++)
        {
            var cam = LocalPlayer.MainCamTr;
            var d = (target - cam.position).normalized;
            var yaw = Mathf.DeltaAngle(Mathf.Atan2(cam.forward.x, cam.forward.z) * Mathf.Rad2Deg, Mathf.Atan2(d.x, d.z) * Mathf.Rad2Deg);
            var pitch = Mathf.Asin(d.y) * Mathf.Rad2Deg - Mathf.Asin(cam.forward.y) * Mathf.Rad2Deg;
            if (Mathf.Abs(yaw) < tol && Mathf.Abs(pitch) < tol) break;
            var ms = new MouseState { delta = new Vector2(Mathf.Clamp(yaw * 3, -40, 40), Mathf.Clamp(pitch * 3, -40, 40)) };
            InputSystem.QueueStateEvent(m, ms);
            yield return null;
        }
        InputSystem.QueueStateEvent(m, new MouseState());
        yield return null;
    }

    static IEnumerator Shot(string name)
    {
        Directory.CreateDirectory(Out);
        ScreenCapture.CaptureScreenshot(Path.Combine(Out, name + ".png"));
        yield return new WaitForSeconds(0.5f);
        Log("shot " + Path.Combine(Out, name + ".png"));
    }

    static void KeySet(Key k, bool down)
    {
        var kb = Keyboard.current;
        var buf = StateEvent.From(kb, out var ptr, Unity.Collections.Allocator.Temp);
        var c = kb[k];
        var at = 24 + (int)c.stateOffsetRelativeToDeviceRoot + (int)c.stateBlock.bitOffset / 8;
        var bit = 1 << (int)c.stateBlock.bitOffset % 8;
        var raw = ptr.m_EventPtr;
        var b = System.Runtime.InteropServices.Marshal.ReadByte(raw, at);
        System.Runtime.InteropServices.Marshal.WriteByte(raw, at, (byte)(down ? b | bit : b & ~bit));
        ptr.time = InputRuntime.s_Instance.currentTime;
        InputSystem.QueueEvent(ptr);
        buf.Dispose();
    }

    static IEnumerator Press(Key k)
    {
        KeySet(k, true);
        yield return new WaitForSeconds(0.15f);
        KeySet(k, false);
        yield return new WaitForSeconds(0.3f);
    }

    static IEnumerator LeftClick()
    {
        InputSystem.QueueStateEvent(Mouse.current, new MouseState { buttons = 1 });
        yield return new WaitForSeconds(0.1f);
        InputSystem.QueueStateEvent(Mouse.current, new MouseState());
    }

    static IEnumerator Click(string label)
    {
        for (var k = 0; k < 30; k++)
        {
            var t = Object.FindObjectsOfType<TMPro.TextMeshProUGUI>().FirstOrDefault(x => x.isActiveAndEnabled && x.text.Trim() == label);
            var b = t ? t.GetComponentInParent<UnityEngine.UI.Button>() : null;
            if (b) { b.onClick.Invoke(); Log("clicked " + label); yield break; }
            yield return new WaitForSeconds(0.5f);
        }
        Log("no button " + label);
    }

    static Vector3 Ground(Vector3 p)
    {
        var t = Terrain.activeTerrain;
        p.y = t.SampleHeight(p) + t.transform.position.y;
        return p;
    }

    static Type Find(string assembly, string type) =>
        AppDomain.CurrentDomain.GetAssemblies().First(a => a.GetName().Name == assembly).GetType(type);

    static void Dump(Type t)
    {
        Log("T " + t.FullName + " : " + t.BaseType?.Name);
        foreach (var m in t.GetMethods(BindingFlags.Public | BindingFlags.Instance | BindingFlags.Static | BindingFlags.DeclaredOnly).Where(m => !m.Name.StartsWith("get_") && !m.Name.StartsWith("set_") && !m.Name.Contains("NativeMethod")))
            Log("   " + m.Name + "(" + string.Join(",", m.GetParameters().Select(p => p.ParameterType.Name + " " + p.Name)) + ")");
        foreach (var p in t.GetProperties(BindingFlags.Public | BindingFlags.Instance | BindingFlags.DeclaredOnly))
            Log("   p " + p.PropertyType.Name + " " + p.Name);
    }

    static object Field(object target, string name) => AccessTools.Field(target.GetType(), name).GetValue(target);
}
