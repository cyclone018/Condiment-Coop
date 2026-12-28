// JSON for RETUBED-Coop on the Quest. On the PC, the game's objects are .NET objects and the mod serializes them
// with Newtonsoft and the game's settings (SaveManager.GetJsonSettings()). On the Quest they are IL2CPP objects,
// which only the game's own (IL2CPP) Newtonsoft can see, so:
//   - a game object                -> the game's serializer with the game's settings: the same JSON the PC writes
//                                     (the type names are the game's own: Footlong.X, Footlong)
//   - the mod's own types          -> the mod's Newtonsoft, with the game's settings copied over, and
//   - game objects inside them     -> Il2CppConverter, which hands each one to the game's serializer
// The converter's Saves pass sends every JsonConvert.SerializeObject / DeserializeObject call here; for the mod's
// plain types (no game objects anywhere in them) the result is what JsonConvert gives.
using System;
using System.Collections.Concurrent;
using System.Reflection;
using Il2CppInterop.Runtime;
using Il2CppInterop.Runtime.InteropTypes;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using IlJson = Il2CppNewtonsoft.Json;

public static class CoopJson
{
    // --- the JsonConvert API the mod uses ---
    public static string SerializeObject(object value) => Serialize(value, null, null);
    public static string SerializeObject(object value, IlJson.JsonSerializerSettings game) => Serialize(value, game, null);
    public static string SerializeObject(object value, Formatting formatting) => Serialize(value, null, new JsonSerializerSettings { Formatting = formatting });
    public static string SerializeObject(object value, JsonSerializerSettings settings) => Serialize(value, null, settings);
    public static string SerializeObject(object value, Formatting formatting, IlJson.JsonSerializerSettings game) =>
        Serialize(value, game, new JsonSerializerSettings { Formatting = formatting });
    public static string SerializeObject(object value, params JsonConverter[] converters) =>
        Serialize(value, null, new JsonSerializerSettings { Converters = converters });

    public static T DeserializeObject<T>(string json) => (T)Deserialize(json, typeof(T), null, null);
    public static T DeserializeObject<T>(string json, IlJson.JsonSerializerSettings game) => (T)Deserialize(json, typeof(T), game, null);
    public static T DeserializeObject<T>(string json, JsonSerializerSettings settings) => (T)Deserialize(json, typeof(T), null, settings);
    public static T DeserializeObject<T>(string json, params JsonConverter[] converters) =>
        (T)Deserialize(json, typeof(T), null, new JsonSerializerSettings { Converters = converters });
    public static object DeserializeObject(string json, Type type) => Deserialize(json, type, null, null);
    public static object DeserializeObject(string json, Type type, IlJson.JsonSerializerSettings game) => Deserialize(json, type, game, null);
    public static object DeserializeObject(string json) => JsonConvert.DeserializeObject(json);

    /// The mod's Newtonsoft settings that mirror the game's, with the bridge for game objects.
    public static JsonSerializerSettings Bridge(IlJson.JsonSerializerSettings game) => Mirror(game, null);

    // --- the work ---
    static bool IsGame(Type t) => typeof(Il2CppObjectBase).IsAssignableFrom(t);

    static string Serialize(object value, IlJson.JsonSerializerSettings game, JsonSerializerSettings managed)
    {
        if (value is Il2CppObjectBase o)
            return IlJson.JsonConvert.SerializeObject(o.Cast<Il2CppSystem.Object>(), game ?? new IlJson.JsonSerializerSettings());
        return JsonConvert.SerializeObject(value, Mirror(game, managed));
    }

    static object Deserialize(string json, Type type, IlJson.JsonSerializerSettings game, JsonSerializerSettings managed)
    {
        if (json == null) return null;
        if (IsGame(type))
        {
            var r = IlJson.JsonConvert.DeserializeObject(json, Il2CppType.From(type), game ?? new IlJson.JsonSerializerSettings());
            return As(r, type);
        }
        return JsonConvert.DeserializeObject(json, type, Mirror(game, managed));
    }

    /// An IL2CPP object as the wrapper type the mod expects.
    internal static object As(Il2CppSystem.Object o, Type type)
    {
        if (o == null) return null;
        if (type.IsInstanceOfType(o)) return o;
        return casts.GetOrAdd(type, t => typeof(Il2CppObjectBase).GetMethod(nameof(Il2CppObjectBase.Cast))!.MakeGenericMethod(t)).Invoke(o, null);
    }
    static readonly ConcurrentDictionary<Type, MethodInfo> casts = new();

    // The mod's Newtonsoft settings for one call: the game's (when given), then the call's own, plus the bridge.
    static readonly ConcurrentDictionary<IntPtr, JsonSerializerSettings> mirrors = new();
    static JsonSerializerSettings Mirror(IlJson.JsonSerializerSettings game, JsonSerializerSettings managed)
    {
        JsonSerializerSettings s;
        if (game == null) s = managed ?? new JsonSerializerSettings();
        else
        {
            var basis = mirrors.GetOrAdd(game.Pointer, _ => new JsonSerializerSettings
            {
                TypeNameHandling = (TypeNameHandling)(int)game.TypeNameHandling,
                NullValueHandling = (NullValueHandling)(int)game.NullValueHandling,
                DefaultValueHandling = (DefaultValueHandling)(int)game.DefaultValueHandling,
                ReferenceLoopHandling = (ReferenceLoopHandling)(int)game.ReferenceLoopHandling,
                MissingMemberHandling = (MissingMemberHandling)(int)game.MissingMemberHandling,
                ObjectCreationHandling = (ObjectCreationHandling)(int)game.ObjectCreationHandling,
                PreserveReferencesHandling = (PreserveReferencesHandling)(int)game.PreserveReferencesHandling,
                Formatting = (Formatting)(int)game.Formatting,
            });
            s = new JsonSerializerSettings
            {
                TypeNameHandling = basis.TypeNameHandling, NullValueHandling = basis.NullValueHandling,
                DefaultValueHandling = basis.DefaultValueHandling, ReferenceLoopHandling = basis.ReferenceLoopHandling,
                MissingMemberHandling = basis.MissingMemberHandling, ObjectCreationHandling = basis.ObjectCreationHandling,
                PreserveReferencesHandling = basis.PreserveReferencesHandling,
                Formatting = managed?.Formatting ?? basis.Formatting,
            };
            if (managed != null) foreach (var c in managed.Converters) s.Converters.Add(c);
        }
        s.Converters.Add(new Il2CppConverter(game));
        return s;
    }

    /// Game objects (and the game's structs: Vector3 ...) inside the mod's types: written and read by the game's
    /// serializer, so they look as they do on the PC.
    sealed class Il2CppConverter(IlJson.JsonSerializerSettings game) : JsonConverter
    {
        readonly IlJson.JsonSerializerSettings settings = game ?? new IlJson.JsonSerializerSettings();

        public override bool CanConvert(Type t) => IsGame(t) || Boxable(t) != null;

        // blittable game / Unity structs carry BoxIl2CppObject in the wrappers
        static readonly ConcurrentDictionary<Type, MethodInfo> boxes = new();
        static MethodInfo Boxable(Type t) => !t.IsValueType || t.IsPrimitive || t.IsEnum ? null :
            boxes.GetOrAdd(t, x => x.GetMethod("BoxIl2CppObject", Type.EmptyTypes));

        public override void WriteJson(JsonWriter writer, object value, JsonSerializer serializer)
        {
            if (value == null) { writer.WriteNull(); return; }
            Il2CppSystem.Object o = value is Il2CppObjectBase b ? b.Cast<Il2CppSystem.Object>() : (Il2CppSystem.Object)Boxable(value.GetType())!.Invoke(value, null);
            // declared as object: the game writes $type whenever its settings ask for type names at all
            writer.WriteRawValue(IlJson.JsonConvert.SerializeObject(o, Il2CppType.Of<Il2CppSystem.Object>(), settings));
        }

        public override object ReadJson(JsonReader reader, Type objectType, object existingValue, JsonSerializer serializer)
        {
            if (reader.TokenType == JsonToken.Null) return objectType.IsValueType ? Activator.CreateInstance(objectType) : null;
            var json = JToken.Load(reader).ToString(Formatting.None);
            var o = IlJson.JsonConvert.DeserializeObject(json, Il2CppType.From(objectType), settings);
            if (IsGame(objectType)) return As(o, objectType);
            return unboxes.GetOrAdd(objectType, t => typeof(Il2CppObjectBase).GetMethod(nameof(Il2CppObjectBase.Unbox))!.MakeGenericMethod(t)).Invoke(o, null);
        }
        static readonly ConcurrentDictionary<Type, MethodInfo> unboxes = new();
    }
}
