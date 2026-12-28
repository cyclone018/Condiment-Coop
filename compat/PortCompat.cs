// RETUBED adds these to its PC build of the game (port/patches 401 and 550). The Quest game has neither, so the
// compat layer supplies them, under the name the converter gives them (Footlong.PortCompat -> Il2CppFootlong.PortCompat).
using System;
using HarmonyLib;
using UnityEngine;

namespace Il2CppFootlong.PortCompat
{
    /// RETUBED #550: where the game keeps what it writes. There is no RecompLauncher on the Quest: never redirected.
    public static class RecompPaths
    {
        public static string PersistentDataPath => Application.persistentDataPath;
        public static bool Redirected => false;
    }

    /// RETUBED #401: gunshot and explosion notifications. RETUBED raises them inside the game's methods; here Harmony
    /// patches raise them at the same places (CoopCompat.Install patches them in). Each subscriber runs in its own try.
    public static class PortGameEvents
    {
        public static event Action<Vector3, UnityEngine.Object> Shot;
        public static event Action<Vector3, UnityEngine.Object> Explosion;

        public static void RaiseShot(Vector3 position, UnityEngine.Object source) => Raise(Shot, position, source);
        public static void RaiseExplosion(Vector3 position, UnityEngine.Object source) => Raise(Explosion, position, source);

        static void Raise(Action<Vector3, UnityEngine.Object> handlers, Vector3 position, UnityEngine.Object source)
        {
            if (handlers == null) return;
            foreach (Delegate d in handlers.GetInvocationList())
            {
                try { ((Action<Vector3, UnityEngine.Object>)d)(position, source); }
                catch (Exception ex) { CoopCompat.Log?.LogError(ex); }
            }
        }

        static readonly string[] Explosions =
            { "ChaffExplosion", "CleanseExplosion", "CryoExplosion", "ForceExplosion", "FragExplosion", "GravSinkExplosion",
              "StunExplosion", "VoltExplosion" };

        internal static void Install(Harmony h)
        {
            // RETUBED raises Shot right after FirearmBase.Fire plays its gunshot sound: every shot of a held gun.
            h.Patch(AccessTools.Method(typeof(FirearmBase), nameof(FirearmBase.Fire)),
                postfix: new HarmonyMethod(typeof(PortGameEvents), nameof(AfterGunFire)));
            // and after SosigGun.TryToFire's gunshot sound. TryToFire doesn't always fire, so compare the gun's
            // rounds before and after (RETUBED's raise sits inside the branch that fires).
            h.Patch(AccessTools.Method(typeof(SosigGun), nameof(SosigGun.TryToFire)),
                prefix: new HarmonyMethod(typeof(PortGameEvents), nameof(BeforeSosigFire)),
                postfix: new HarmonyMethod(typeof(PortGameEvents), nameof(AfterSosigFire)));
            foreach (var name in Explosions)
            {
                var t = AccessTools.TypeByName("Il2CppFootlong." + name) ?? AccessTools.TypeByName("Il2Cpp." + name);
                var m = t == null ? null : AccessTools.Method(t, "Explode", Type.EmptyTypes);
                if (m == null) { CoopCompat.Log?.LogWarning($"PortGameEvents: {name}.Explode not found (game changed?)"); continue; }
                h.Patch(m, prefix: new HarmonyMethod(typeof(PortGameEvents), nameof(BeforeExplode)));
            }
        }

        static void AfterGunFire(FirearmBase __instance) => RaiseShot(__instance.transform.position, __instance);
        // a shot takes a round: RoundsLeft drops only when TryToFire fired
        static void BeforeSosigFire(SosigGun __instance, out int __state) => __state = __instance.RoundsLeft;
        static void AfterSosigFire(SosigGun __instance, int __state)
        {
            if (__instance.RoundsLeft >= __state) return;
            var muzzle = __instance.Muzzle;
            RaiseShot(muzzle != null ? muzzle.position : __instance.transform.position, __instance);
        }
        static void BeforeExplode(Component __instance) => RaiseExplosion(__instance.transform.position, __instance);
    }
}
