// BepInEx 5 mods hand C# iterators to StartCoroutine; IL2CPP's takes an Il2CppSystem IEnumerator. The extension is
// picked only where the game's overloads don't fit, i.e. exactly for those calls.
using System.Collections;
using BepInEx.Unity.IL2CPP.Utils.Collections;
using UnityEngine;

public static class CoroutineCompat
{
    public static Coroutine StartCoroutine(this MonoBehaviour mb, IEnumerator routine) => mb.StartCoroutine(routine.WrapToIl2Cpp());
}
