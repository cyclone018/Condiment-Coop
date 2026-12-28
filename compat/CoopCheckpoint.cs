// RETUBED-Coop's work-order checkpoint (CampaignOrders.Checkpoint) is the game's WorkOrderSaveData plus three
// properties of the mod's (CoopReceipts, CoopFlags, CoopRolls), written by the game's own SaveToFile into one
// (gzip) JSON file. On the Quest the game's serializer only sees the game's part, so after SaveToFile, Attach adds
// the mod's properties to that same JSON, where the PC version has them too; after LoadFromFile, Detach reads them
// back. The mod's properties are the [JsonProperty] members its class declares itself.
using System;
using System.Collections;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Reflection;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;

public static class CoopCheckpoint
{
    static PropertyInfo[] Extras(Type t) => t.GetProperties(BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.DeclaredOnly)
        .Where(p => p.GetCustomAttribute<JsonPropertyAttribute>() != null).ToArray();

    static JsonSerializer Serializer() => JsonSerializer.Create(CoopJson.Bridge(Il2CppFootlong.SaveManager.GetJsonSettings()));

    public static void Attach(string file, object checkpoint)
    {
        var (root, data, gz) = Load(file);
        var s = Serializer();
        foreach (var p in Extras(checkpoint.GetType()))
        {
            var v = p.GetValue(checkpoint);
            data[p.Name] = v == null ? JValue.CreateNull() : Value(v, s);
        }
        Store(file, root, gz);
    }

    public static void Detach(string file, object checkpoint)
    {
        var (_, data, _) = Load(file);
        var s = Serializer();
        foreach (var p in Extras(checkpoint.GetType()))
        {
            var tok = data[p.Name];
            if (tok == null || tok.Type == JTokenType.Null) { p.SetValue(checkpoint, null); continue; }
            p.SetValue(checkpoint, Read(tok, p.PropertyType, s));
        }
    }

    // dictionaries keyed by game value types (ExternalReference): Newtonsoft writes keys as text, so these go as
    // [{"Key":..,"Value":..}] pairs, each key through the game's serializer
    static bool GameKeyed(Type t, out Type k, out Type v)
    {
        k = v = null;
        if (!t.IsGenericType || t.GetGenericTypeDefinition() != typeof(System.Collections.Generic.Dictionary<,>)) return false;
        k = t.GetGenericArguments()[0]; v = t.GetGenericArguments()[1];
        return typeof(Il2CppInterop.Runtime.InteropTypes.Il2CppObjectBase).IsAssignableFrom(k);
    }
    static JToken Value(object v, JsonSerializer s)
    {
        if (GameKeyed(v.GetType(), out _, out _))
        {
            var a = new JArray();
            foreach (DictionaryEntry e in (IDictionary)v) a.Add(new JObject { ["Key"] = JToken.FromObject(e.Key, s), ["Value"] = e.Value == null ? JValue.CreateNull() : JToken.FromObject(e.Value, s) });
            return a;
        }
        return JToken.FromObject(v, s);
    }
    static object Read(JToken tok, Type t, JsonSerializer s)
    {
        if (GameKeyed(t, out var k, out var v))
        {
            var cmp = Activator.CreateInstance(typeof(CoopIl2Cpp.ValueEquality<>).MakeGenericType(k));
            var d = (IDictionary)Activator.CreateInstance(t, cmp);
            foreach (var pair in tok.Children<JObject>()) d[pair["Key"].ToObject(k, s)] = pair["Value"]?.ToObject(v, s);
            return d;
        }
        return tok.ToObject(t, s);
    }

    static (JObject root, JObject data, bool gz) Load(string file)
    {
        byte[] bytes = File.ReadAllBytes(file);
        bool gz = bytes.Length > 2 && bytes[0] == 0x1f && bytes[1] == 0x8b;
        string json;
        if (gz) { using var z = new GZipStream(new MemoryStream(bytes), CompressionMode.Decompress); using var r = new StreamReader(z); json = r.ReadToEnd(); }
        else json = System.Text.Encoding.UTF8.GetString(bytes);
        var root = JObject.Parse(json);
        // the game's versioned layout keeps the object under "Data"
        var data = root["Data"] as JObject ?? root;
        return (root, data, gz);
    }
    static void Store(string file, JObject root, bool gz)
    {
        var text = System.Text.Encoding.UTF8.GetBytes(root.ToString(Formatting.None));
        string tmp = file + ".coop";
        if (gz) { using (var f = File.Create(tmp)) using (var z = new GZipStream(f, CompressionLevel.Optimal)) z.Write(text, 0, text.Length); }
        else File.WriteAllBytes(tmp, text);
        File.Move(tmp, file, true);
    }
}
