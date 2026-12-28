// Il2CppInterop's class injector (1.6.0) against this game's classes:
//  - it takes any struct parameter as supported, then crashes on our own .NET structs (no IL2CPP class);
//    compiler-generated lambdas carry many of those. Neither is anything IL2CPP calls: they stay managed.
//  - a game base class can have empty vtable slots (virtual methods IL2CPP stripped). The injector pairs every empty
//    slot with the base's abstract methods in order, so it throws ("VTable method was null even though base type isn't
//    abstract", or an index out of range). Before a type is registered, each empty base slot gets the abstract method
//    of that slot (so the override is found by name) or a stand-in named Finalize (the injector gives that slot the
//    finalizer); the base's own vtable is put back afterwards.
//  - a base method's parameter type is looked up under the game's name (Footlong.X), not the wrapper's (Il2CppFootlong.X).
//  - it leaves an injected class's has_references false, so IL2CPP allocates its objects as pointer-free memory and the
//    collector never looks inside them: whatever only such an object refers to (a string in an inherited field, say) is
//    freed and reused. That crashed the Quest with the wrist menu's work-order names. ScanLikeBase sets it from the base.
using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Runtime.InteropServices;
using HarmonyLib;
using Il2CppInterop.Runtime;
using Il2CppInterop.Runtime.Injection;
using Il2CppInterop.Runtime.Runtime;

public static unsafe class InjectorFixes
{
    public static void Install(Harmony h)
    {
        var inj = typeof(ClassInjector);
        var eligible = AccessTools.Method(inj, "IsMethodEligible");
        if (eligible != null) h.Patch(eligible, prefix: new HarmonyMethod(typeof(InjectorFixes), nameof(Eligible)));
        else CoopCompat.Log.LogWarning("injector: IsMethodEligible not found");
        var lookup = AccessTools.Method(inj, "SystemTypeFromIl2CppType");
        if (lookup != null) h.Patch(lookup, prefix: new HarmonyMethod(typeof(InjectorFixes), nameof(Lookup)));
        else CoopCompat.Log.LogWarning("injector: SystemTypeFromIl2CppType not found");
    }

    static readonly Assembly own = typeof(InjectorFixes).Assembly;

    static bool Native(Type t)
    {
        if (t.IsByRef || t.IsPointer) t = t.GetElementType()!;
        if (t.IsGenericParameter || t == typeof(void) || t == typeof(string)) return true;
        if (!t.IsValueType) return true; // the injector's own check covers classes
        try { return Il2CppClassPointerStore.GetNativeClassPointer(t) != IntPtr.Zero; } catch { return false; }
    }

    static bool Eligible(MethodInfo method, ref bool __result)
    {
        if (method.DeclaringType?.Assembly != own) return true;
        if (method.Name.StartsWith("<") || !Native(method.ReturnType) || method.GetParameters().Any(p => !Native(p.ParameterType)))
        {
            __result = false;
            return false;
        }
        return true;
    }

    // the wrapper by its class pointer; generic instances go to the injector's own lookup
    static bool Lookup(Il2CppTypeStruct* typePointer, ref Type __result)
    {
        try
        {
            var wrapped = UnityVersionHandler.Wrap(typePointer);
            if (wrapped.Type == Il2CppTypeEnum.IL2CPP_TYPE_GENERICINST || wrapped.Type == Il2CppTypeEnum.IL2CPP_TYPE_SZARRAY ||
                wrapped.Type == Il2CppTypeEnum.IL2CPP_TYPE_ARRAY || wrapped.Type == Il2CppTypeEnum.IL2CPP_TYPE_VAR ||
                wrapped.Type == Il2CppTypeEnum.IL2CPP_TYPE_MVAR || wrapped.Type == Il2CppTypeEnum.IL2CPP_TYPE_STRING ||
                wrapped.Type == Il2CppTypeEnum.IL2CPP_TYPE_OBJECT || (int)wrapped.Type < (int)Il2CppTypeEnum.IL2CPP_TYPE_PTR) return true;
            var klass = IL2CPP.il2cpp_class_from_type((IntPtr)typePointer);
            if (klass == IntPtr.Zero || !(Find(klass) is { } found)) return true;
            // the injector maps System classes itself (but resolves System structs to .NET's own)
            if (found.Namespace?.StartsWith("Il2CppSystem") == true && !found.IsValueType) return true;
            __result = wrapped.ByRef ? found.MakeByRefType() : found;
            return false;
        }
        catch (Exception e) { Once("lookup: " + e.Message); return true; }
    }

    static readonly Dictionary<string, Type> byName = new();
    static Type Find(IntPtr klass)
    {
        string Name(IntPtr k)
        {
            var outer = IL2CPP.il2cpp_class_get_declaring_type(k);
            var name = Marshal.PtrToStringUTF8(IL2CPP.il2cpp_class_get_name(k));
            if (outer != IntPtr.Zero) return Name(outer) + "+" + name;
            var ns = Marshal.PtrToStringUTF8(IL2CPP.il2cpp_class_get_namespace(k));
            return string.IsNullOrEmpty(ns) ? name : ns + "." + name;
        }
        var full = Name(klass);
        lock (byName)
        {
            if (byName.TryGetValue(full, out var t)) return t;
            foreach (var a in AppDomain.CurrentDomain.GetAssemblies())
            {
                if (a.IsDynamic) continue;
                t = a.GetType("Il2Cpp" + full, false) ?? a.GetType(full, false);
                if (t != null && Il2CppClassPointerStore.GetNativeClassPointer(t) == klass) break;
                t = null;
            }
            return byName[full] = t;
        }
    }

    /// After registration: objects of t are scanned for references when its base's are (see the note at the top).
    public static void ScanLikeBase(Type t)
    {
        var own = Il2CppClassPointerStore.GetNativeClassPointer(t);
        var parent = Il2CppClassPointerStore.GetNativeClassPointer(t.BaseType!);
        if (own == IntPtr.Zero || parent == IntPtr.Zero) return;
        var klass = UnityVersionHandler.Wrap((Il2CppClass*)own);
        if (!klass.HasReferences && UnityVersionHandler.Wrap((Il2CppClass*)parent).HasReferences) klass.HasReferences = true;
    }

    static readonly HashSet<string> said = new();
    static void Once(string what) { if (said.Add(what)) CoopCompat.Log.LogWarning("injector: " + what); }

    static IntPtr standIn;

    /// After a failed registration: walks the base vtable as the injector does and says which step fails.
    public static void Diagnose(Type t)
    {
        var lookup = AccessTools.Method(typeof(ClassInjector), "SystemTypeFromIl2CppType");
        var basePtr = Il2CppClassPointerStore.GetNativeClassPointer(t.BaseType!);
        var klass = UnityVersionHandler.Wrap((Il2CppClass*)basePtr);
        var vt = (VirtualInvokeData*)klass.VTable;
        for (int i = 0; i < klass.VTableCount; i++)
        {
            string name = "?";
            try
            {
                if (vt[i].method == null) { Once($"diag {t.Name}: slot {i} still empty"); continue; }
                var m = UnityVersionHandler.Wrap(vt[i].method);
                name = Marshal.PtrToStringUTF8(m.Name) ?? "(no name)";
                if (name == "Finalize") continue;
                var ps = new Type[m.ParametersCount];
                for (int j = 0; j < m.ParametersCount; j++)
                    try { ps[j] = (Type)lookup.Invoke(null, new object[] { Pointer.Box(UnityVersionHandler.Wrap(m.Parameters, j).ParameterType, typeof(Il2CppTypeStruct*)) }); } catch { }
                if (ps.All(x => x != null) && t.GetMethods(BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.DeclaredOnly).Any(x => x.Name == name) &&
                    t.GetMethod(name, BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.DeclaredOnly, ps) == null)
                    Once($"diag {t.Name}: slot {i} {name}({string.Join(", ", ps.Select(x => x.FullName))}) matches none of ours");
                for (int j = 0; j < m.ParametersCount; j++)
                {
                    var pi = UnityVersionHandler.Wrap(m.Parameters, j);
                    try { var pt = lookup.Invoke(null, new object[] { Pointer.Box(pi.ParameterType, typeof(Il2CppTypeStruct*)) }); if (pt == null) Once($"diag {t.Name}: slot {i} {name} param {j}: null type"); }
                    catch (TargetInvocationException e) { Once($"diag {t.Name}: slot {i} {name} param {j}: {e.InnerException?.GetType().Name} {e.InnerException?.Message}"); }
                }
            }
            catch (Exception e) { Once($"diag {t.Name}: slot {i} {name}: {e.GetType().Name} {e.Message}"); }
        }
        for (var k = klass; k != null; k = k.Parent == null ? null : UnityVersionHandler.Wrap(k.Parent))
        {
            var kn = Marshal.PtrToStringUTF8(k.Name);
            if (k.MethodCount > 0 && k.Methods == null) Once($"diag {t.Name}: {kn} has no method table");
            else for (int i = 0; i < k.MethodCount; i++)
                {
                    var m = UnityVersionHandler.Wrap(k.Methods[i]);
                    if (m == null || m.Name == IntPtr.Zero) Once($"diag {t.Name}: {kn} method {i} empty");
                    else if (m.ParametersCount > 0 && m.Parameters == null) Once($"diag {t.Name}: {kn}.{Marshal.PtrToStringUTF8(m.Name)} has no parameter table");
                    else if (m.ReturnType == null) Once($"diag {t.Name}: {kn}.{Marshal.PtrToStringUTF8(m.Name)} has no return type");
                }
            if (k.TypeHierarchy == null) Once($"diag {t.Name}: {kn} has no type hierarchy (initialized={k.Initialized}, vtable={k.IsVtableInitialized})");
            if (k.InterfaceCount > 0 && k.ImplementedInterfaces == null) Once($"diag {t.Name}: {kn} has no interface table");
            if (k.InterfaceOffsetsCount > 0 && k.InterfaceOffsets == null) Once($"diag {t.Name}: {kn} has no interface offsets ({k.InterfaceOffsetsCount}; initialized={k.Initialized}, vtable={k.IsVtableInitialized}, combined={k.HasCombinedInterfaceData})");
        }
        Once($"diag {t.Name}: {klass.VTableCount} slots walked, base abstract={(klass.Flags & Il2CppClassAttributes.TYPE_ATTRIBUTE_ABSTRACT) != 0}");
    }

    /// Fills the empty vtable slots of t's base class for its registration; disposing puts them back.
    public static IDisposable Prepare(Type t)
    {
        var restore = new List<(IntPtr Slot, VirtualInvokeData Was)>();
        try
        {
            var basePtr = Il2CppClassPointerStore.GetNativeClassPointer(t.BaseType!);
            if (basePtr == IntPtr.Zero) return Undo(restore);
            Init(basePtr);
            var klass = UnityVersionHandler.Wrap((Il2CppClass*)basePtr);
            var vt = (VirtualInvokeData*)klass.VTable;
            int empty = 0;
            for (int i = 0; i < klass.VTableCount; i++)
            {
                bool hollow = vt[i].method == null || UnityVersionHandler.Wrap(vt[i].method).Name == IntPtr.Zero;
                if (!hollow) continue;
                empty++;
                restore.Add(((IntPtr)(&vt[i]), vt[i]));
                var m = BySlot(klass, i);
                if (m != null && t.GetMethods(BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.DeclaredOnly)
                        .Any(x => x.Name == Marshal.PtrToStringUTF8(m.Name)))
                    vt[i].method = m.MethodInfoPointer;
                else
                {
                    if (standIn == IntPtr.Zero)
                    {
                        var s = UnityVersionHandler.NewMethod();
                        s.Name = Marshal.StringToCoTaskMemUTF8("Finalize");
                        standIn = (IntPtr)s.MethodInfoPointer;
                    }
                    vt[i].method = (Il2CppMethodInfo*)standIn;
                }
            }
            if (empty > 0) CoopCompat.Log.LogInfo($"injector: {t.Name}: {empty} empty base vtable slot(s) filled");
        }
        catch (Exception e) { CoopCompat.Log.LogWarning($"injector: {t.Name}: {e.Message}"); }
        return Undo(restore);
    }

    // what the injector does first (Class::Init, vtables of all bases), plus each base's method table, which IL2CPP
    // builds lazily and the injector reads raw
    static void Init(IntPtr klass)
    {
        var helpers = typeof(ClassInjector).Assembly.GetType("Il2CppInterop.Runtime.Injection.InjectorHelpers");
        AccessTools.Method(helpers, "Setup")?.Invoke(null, null);
        var init = AccessTools.Method(helpers, "ClassInit");
        if (init != null) init.Invoke(null, new object[] { Pointer.Box((void*)klass, init.GetParameters()[0].ParameterType) });
        else
        {
            var f = AccessTools.Field(helpers, "ClassInit");
            if (f?.GetValue(null) is Delegate d) d.DynamicInvoke(Pointer.Box((void*)klass, d.Method.GetParameters()[0].ParameterType));
            else IL2CPP.il2cpp_runtime_class_init(klass);
        }
        var chain = new List<IntPtr>();
        for (var k = klass; k != IntPtr.Zero; k = IL2CPP.il2cpp_class_get_parent(k)) chain.Add(k);
        chain.Reverse();
        foreach (var k in chain)
        {
            var w = UnityVersionHandler.Wrap((Il2CppClass*)k);
            if (!w.IsVtableInitialized || w.InterfaceOffsetsCount > 0 && w.InterfaceOffsets == null && !w.HasCombinedInterfaceData)
                try { IL2CPP.il2cpp_object_new(k); } catch { } // Object::New runs Class::Init
            try { IL2CPP.il2cpp_runtime_class_init(k); } catch { }
            IL2CPP.il2cpp_class_is_subclass_of(k, k, false); // builds the type hierarchy
            IntPtr iter = IntPtr.Zero;
            while (IL2CPP.il2cpp_class_get_interfaces(k, ref iter) != IntPtr.Zero) { }
            iter = IntPtr.Zero;
            while (IL2CPP.il2cpp_class_get_methods(k, ref iter) != IntPtr.Zero) { }
        }
    }

    static Il2CppInterop.Runtime.Runtime.VersionSpecific.MethodInfo.INativeMethodInfoStruct BySlot(
        Il2CppInterop.Runtime.Runtime.VersionSpecific.Class.INativeClassStruct klass, int slot)
    {
        for (var k = klass; k != null; k = k.Parent == null ? null : UnityVersionHandler.Wrap(k.Parent))
            for (int i = 0; i < k.MethodCount; i++)
            {
                var m = UnityVersionHandler.Wrap(k.Methods[i]);
                if (m.Slot == slot && m.Name != IntPtr.Zero) return m;
            }
        return null;
    }

    sealed class Restore(List<(IntPtr Slot, VirtualInvokeData Was)> slots) : IDisposable
    {
        public void Dispose() { foreach (var (slot, was) in slots) *(VirtualInvokeData*)slot = was; }
    }
    static IDisposable Undo(List<(IntPtr, VirtualInvokeData)> slots) => new Restore(slots);
}

public static unsafe partial class InjectorDump
{
    // after registration: the class's interface offsets and the vtable entries they point at
    public static void Dump(Type t)
    {
        try
        {
            var ptr = (IntPtr)typeof(Il2CppInterop.Runtime.Il2CppClassPointerStore<>).MakeGenericType(t).GetField("NativeClassPtr").GetValue(null);
            if (ptr == IntPtr.Zero) { CoopCompat.Log.LogInfo($"dump {t.Name}: no class"); return; }
            var k = Il2CppInterop.Runtime.Runtime.UnityVersionHandler.Wrap((Il2CppInterop.Runtime.Runtime.Il2CppClass*)ptr);
            var vt = (Il2CppInterop.Runtime.Runtime.VirtualInvokeData*)k.VTable;
            var sb = new System.Text.StringBuilder($"dump {t.Name}: vtable {k.VTableCount}, interfaces {k.InterfaceOffsetsCount}");
            for (int i = 0; i < k.InterfaceOffsetsCount; i++)
            {
                var pair = k.InterfaceOffsets[i];
                var iname = Marshal.PtrToStringAnsi(Il2CppInterop.Runtime.Runtime.UnityVersionHandler.Wrap(pair.interfaceType).Name);
                sb.Append($"\n  {iname} @ {pair.offset}");
            }
            for (int i = 0; i < k.VTableCount; i++)
            {
                var name = vt[i].method == null ? "(none)" : Marshal.PtrToStringAnsi(Il2CppInterop.Runtime.Runtime.UnityVersionHandler.Wrap(vt[i].method).Name);
                sb.Append($"\n  [{i}] {name} ptr={(vt[i].methodPtr == IntPtr.Zero ? "NULL" : "ok")}");
            }
            CoopCompat.Log.LogInfo(sb.ToString());
        }
        catch (Exception e) { CoopCompat.Log.LogWarning($"dump {t.Name}: {e.Message}"); }
    }
}
