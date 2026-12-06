using CombatSquad.Data;
using Sons.Ai.Vail;
using Sons.Gameplay;
using Sons.Weapon;
using SonsSdk;
using TheForest.Utils;
using UnityEngine;

namespace CombatSquad.Core;

public static class ProjectileFx
{
    private struct ActiveTracer
    {
        public GameObject Root;
        public LineRenderer Line;
        public Vector3 Start;
        public Vector3 End;
        public Vector3 Dir;
        public float TotalDist;
        public float Speed;
        public float StreakLen;
        public float Elapsed;
        public float TravelDuration;
    }

    private struct PendingImpact
    {
        public VailActor Target;
        public float Damage;
        public Vector3 HitDir;
        public float TriggerAt;
    }

    private struct CachedWeaponFx
    {
        public Material TracerMaterial;
        public string AudioEvent;
        public MuzzleFlash MuzzleFlashPrefab;
        public bool Initialized;
    }

    private static readonly List<ActiveTracer> ActiveTracers = new();
    private static readonly List<PendingImpact> PendingImpacts = new();
    private static readonly Dictionary<WeaponStyle, CachedWeaponFx> FxCache = new();
    private static Material _fallbackMaterial;

    public static void Reset()
    {
        for (int i = 0; i < ActiveTracers.Count; i++)
        {
            if (ActiveTracers[i].Root != null)
            {
                UnityEngine.Object.Destroy(ActiveTracers[i].Root);
            }
        }
        ActiveTracers.Clear();
        PendingImpacts.Clear();
    }

    public static void FireVisualShot(Vector3 muzzlePos, Vector3 targetPos, WeaponStyle style, bool playAudio = true)
    {
        var spec = SquadRoleInfo.GetWeaponSpec(style, SquadRole.Soldier);
        var fx = GetOrCacheWeaponFx(spec);

        Vector3 toTarget = targetPos - muzzlePos;
        float dist = toTarget.magnitude;
        if (dist < 0.1f) return;

        Vector3 baseDir = toTarget / dist;
        int pellets = System.Math.Max(1, spec.PelletCount);

        for (int i = 0; i < pellets; i++)
        {
            Vector3 shotDir = baseDir;
            if (spec.SpreadDegrees > 0.05f && (pellets > 1 || i == 0))
            {
                float yaw = UnityEngine.Random.Range(-spec.SpreadDegrees, spec.SpreadDegrees);
                float pitch = UnityEngine.Random.Range(-spec.SpreadDegrees * 0.5f, spec.SpreadDegrees * 0.5f);
                shotDir = (Quaternion.Euler(pitch, yaw, 0f) * baseDir).normalized;
            }

            Vector3 shotEnd = muzzlePos + shotDir * dist;
            SpawnSingleTracer(muzzlePos, shotEnd, shotDir, dist, spec, fx.TracerMaterial);
        }

        if (spec.IsFirearm && fx.MuzzleFlashPrefab != null)
        {
            SpawnMuzzleFlash(fx.MuzzleFlashPrefab, muzzlePos, Quaternion.LookRotation(baseDir));
        }

        if (playAudio && !string.IsNullOrEmpty(fx.AudioEvent))
        {
            PlaySoundAt(fx.AudioEvent, muzzlePos);
        }
    }

    public static void ScheduleHitImpact(VailActor target, float damage, Vector3 hitDir, float delaySeconds)
    {
        if (target == null || target.IsDead()) return;

        PendingImpacts.Add(new PendingImpact
        {
            Target = target,
            Damage = damage,
            HitDir = hitDir.sqrMagnitude > 0.01f ? hitDir.normalized : Vector3.forward,
            TriggerAt = Time.time + System.Math.Clamp(delaySeconds, 0.02f, 0.35f)
        });
    }

    public static void Tick(float dt)
    {
        TickTracers(dt);
        TickImpacts();
    }

    private static void TickTracers(float dt)
    {
        for (int i = ActiveTracers.Count - 1; i >= 0; i--)
        {
            var t = ActiveTracers[i];
            if (t.Root == null || t.Line == null)
            {
                ActiveTracers.RemoveAt(i);
                continue;
            }

            t.Elapsed += dt;
            float headDist = System.Math.Min(t.TotalDist, t.Elapsed * t.Speed);
            float tailDist = System.Math.Max(0f, headDist - t.StreakLen);

            if (t.Elapsed >= t.TravelDuration)
            {
                tailDist = System.Math.Min(t.TotalDist, tailDist + (t.Elapsed - t.TravelDuration) * t.Speed * 1.4f);
            }

            t.Line.SetPosition(0, t.Start + t.Dir * tailDist);
            t.Line.SetPosition(1, t.Start + t.Dir * headDist);
            ActiveTracers[i] = t;

            if (t.Elapsed >= t.TravelDuration + 0.06f)
            {
                UnityEngine.Object.Destroy(t.Root);
                ActiveTracers.RemoveAt(i);
            }
        }
    }

    private static void TickImpacts()
    {
        if (PendingImpacts.Count == 0) return;

        float now = Time.time;
        for (int i = PendingImpacts.Count - 1; i >= 0; i--)
        {
            var imp = PendingImpacts[i];
            if (now < imp.TriggerAt) continue;

            PendingImpacts.RemoveAt(i);

            if (imp.Target == null || imp.Target.IsDead()) continue;

            imp.Target.DamageActor(imp.Damage, false);
            Vector3 hitPos = imp.Target.Position() + Vector3.up * 1.15f;
            Vector3 vel = imp.HitDir * 3.0f;
            ImpactEffectManager.SpawnBlood(hitPos, Quaternion.LookRotation(-imp.HitDir), vel, true);
        }
    }

    private static void SpawnSingleTracer(
        Vector3 start,
        Vector3 end,
        Vector3 dir,
        float totalDist,
        RangedWeaponSpec spec,
        Material mat)
    {
        var go = new GameObject("CombatSquad_Tracer");
        var lr = go.AddComponent<LineRenderer>();
        lr.useWorldSpace = true;
        lr.positionCount = 2;
        lr.startWidth = spec.TracerWidth;
        lr.endWidth = spec.TracerWidth * 0.6f;
        lr.startColor = new Color(spec.TracerColor.r, spec.TracerColor.g, spec.TracerColor.b, 0.25f);
        lr.endColor = spec.TracerColor;

        if (mat != null)
        {
            lr.sharedMaterial = mat;
        }

        float streak = System.Math.Min(spec.TracerStreakMeters, totalDist);
        lr.SetPosition(0, start);
        lr.SetPosition(1, start + dir * System.Math.Min(0.4f, totalDist));

        ActiveTracers.Add(new ActiveTracer
        {
            Root = go,
            Line = lr,
            Start = start,
            End = end,
            Dir = dir,
            TotalDist = totalDist,
            Speed = spec.ProjectileSpeed,
            StreakLen = streak,
            Elapsed = 0f,
            TravelDuration = totalDist / System.Math.Max(1f, spec.ProjectileSpeed)
        });
    }

    private static void SpawnMuzzleFlash(MuzzleFlash prefab, Vector3 pos, Quaternion rot)
    {
        try
        {
            var flashObj = UnityEngine.Object.Instantiate(prefab.gameObject, pos, rot);
            if (flashObj != null)
            {
                flashObj.SetActive(true);
                var mf = flashObj.GetComponent<MuzzleFlash>();
                if (mf != null) mf.Fire();
                UnityEngine.Object.Destroy(flashObj, 0.25f);
            }
        }
        catch
        {
        }
    }

    private static CachedWeaponFx GetOrCacheWeaponFx(RangedWeaponSpec spec)
    {
        if (FxCache.TryGetValue(spec.Style, out var cached) && cached.Initialized)
        {
            return cached;
        }

        var fx = new CachedWeaponFx
        {
            AudioEvent = spec.FallbackFmodEvent,
            TracerMaterial = GetOrCreateFallbackMaterial(),
            Initialized = true
        };

        try
        {
            var heldPrefab = ItemTools.GetHeldPrefab(spec.ItemId);
            if (heldPrefab != null)
            {
                var ctrl = heldPrefab.GetComponentInChildren<RangedWeaponController>(true);
                if (ctrl != null)
                {
                    if (!string.IsNullOrEmpty(ctrl._gunShotAudioEvent))
                    {
                        fx.AudioEvent = ctrl._gunShotAudioEvent;
                    }
                    if (ctrl._muzzleFlashPrefab != null)
                    {
                        fx.MuzzleFlashPrefab = ctrl._muzzleFlashPrefab;
                    }
                }

                var rw = heldPrefab.GetComponentInChildren<RangedWeapon>(true);
                if (rw != null && rw._trajectoryPathPrefab != null)
                {
                    var prefabLine = rw._trajectoryPathPrefab.GetComponentInChildren<LineRenderer>(true);
                    if (prefabLine != null && prefabLine.sharedMaterial != null)
                    {
                        fx.TracerMaterial = prefabLine.sharedMaterial;
                    }
                }
            }
        }
        catch
        {
        }

        FxCache[spec.Style] = fx;
        return fx;
    }

    private static Material GetOrCreateFallbackMaterial()
    {
        if (_fallbackMaterial != null) return _fallbackMaterial;

        var shader = Shader.Find("Sprites/Default") ?? Shader.Find("Unlit/Color");
        if (shader != null)
        {
            _fallbackMaterial = new Material(shader);
        }
        return _fallbackMaterial;
    }

    private static void PlaySoundAt(string eventPath, Vector3 pos)
    {
        try
        {
            if (FMOD_StudioSystem.TryGetInstance(out var fmod, false) && fmod != null)
            {
                fmod.PlayOneShot(eventPath, pos, null);
            }
        }
        catch
        {
        }
    }
}
