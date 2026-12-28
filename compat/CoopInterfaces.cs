// Game interfaces (IGetHit, IPointerClickHandler ...) that RETUBED-Coop's MonoBehaviours implement. In the IL2CPP
// wrappers they're classes, so the converter takes them off the C# base list and records them here; IL2CPP gets them
// at registration (RegisterTypeOptions.Interfaces). The converter writes CoopInterfaces.Generated.cs.
using System;
using System.Collections.Generic;
using Il2CppInterop.Runtime.Injection;

public static partial class CoopInterfaces
{
    static readonly Dictionary<Type, Type[]> map = new();
    static partial void Fill(Dictionary<Type, Type[]> map);
    static bool filled;
    // On the Quest, IL2CPP's event system fails (NullReferenceException, before any of our code runs) when it calls
    // these pointer interfaces on an injected class; the PC copy doesn't. ScreenPointer's buttons get their events from
    // the game's own EventTrigger instead (edits/080), so they register without them.
    static readonly HashSet<string> viaEventTrigger = new() { "RetubedCoop.ScreenPointer+Key" };

    public static Il2CppInterfaceCollection For(Type t)
    {
        if (!filled) { Fill(map); filled = true; }
        if (viaEventTrigger.Contains(t.FullName)) return null;
        return map.TryGetValue(t, out var i) ? new Il2CppInterfaceCollection(i) : null;
    }
}
