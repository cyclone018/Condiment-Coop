// RETUBED-Coop's own save components (SaveLedger, TakenItems) on the Quest. On the PC they derive from the game's
// VersionedJsonSaveComponent and live in the game's save profile, which serializes them with Newtonsoft. On the
// Quest the game's IL2CPP serializer can't see a mod class's fields, so the converter's Saves pass derives them
// from CoopSaveComponent instead and sends
//     scope.GetOrCreateComponent<TakenItems>(ns, name)   ->   CoopSaves.GetOrCreate<TakenItems>(scope, ns, name)
// They are kept in the file the game itself would use for them (scope.GetFilePath(ns, name)), in the game's
// {"Version": n, "Data": {...}} layout, so they go with the save slot (and away with it when it is deleted).
using System;
using System.Collections.Generic;
using System.IO;
using Il2CppFootlong.Save;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;

[JsonObject(MemberSerialization.OptIn)]
public abstract class CoopSaveComponent
{
    internal string FilePath;
    public bool IsDirty { get; private set; }
    protected abstract int Version { get; }
    internal int SavedVersion => Version;

    public void SetDirty()
    {
        if (IsDirty) return;
        IsDirty = true;
        // the game writes dirty components when it saves; here, on the next frame
        MainThread.Context.Post(_ => { if (IsDirty) SaveImmediate(); }, null);
    }
    public void SetDirtyAndSave() { IsDirty = true; SaveImmediate(); }
    public void SaveImmediate()
    {
        IsDirty = false;
        if (FilePath == null) return;
        try { CoopSaves.Write(this); }
        catch (Exception e) { CoopCompat.Log?.LogError($"saving {Path.GetFileName(FilePath)}: {e.Message}"); }
    }
    protected static void RenameProperties(JObject data, string oldName, string newName)
    {
        if (data[oldName] is { } v && data[newName] == null) { data.Remove(oldName); data[newName] = v; }
    }
}

public static class CoopSaves
{
    static readonly Dictionary<string, CoopSaveComponent> open = new();

    public static T GetOrCreate<T>(ISaveDataScope scope, string ns, string name) where T : CoopSaveComponent, new()
    {
        if (scope == null) throw new InvalidOperationException("no save profile");
        string path = scope.GetFilePath(ns, name);
        lock (open)
        {
            if (open.TryGetValue(path, out var have) && have is T t) return t;
            var made = new T { FilePath = path };
            Read(made);
            open[path] = made;
            return made;
        }
    }
    public static T Get<T>(ISaveDataScope scope, string ns, string name) where T : CoopSaveComponent, new()
    {
        string path = scope?.GetFilePath(ns, name);
        if (path == null) return null;
        lock (open) if (open.TryGetValue(path, out var have) && have is T t) return t;
        return File.Exists(path) ? GetOrCreate<T>(scope, ns, name) : null;
    }
    public static bool TryGet<T>(ISaveDataScope scope, string ns, string name, out T component) where T : CoopSaveComponent, new()
        => (component = Get<T>(scope, ns, name)) != null;

    static void Read(CoopSaveComponent c)
    {
        if (!File.Exists(c.FilePath)) return;
        try
        {
            var root = JObject.Parse(File.ReadAllText(c.FilePath));
            var data = root["Data"] as JObject ?? root;
            using var reader = data.CreateReader();
            JsonSerializer.Create(CoopJsonSettings()).Populate(reader, c);
        }
        catch (Exception e)
        {
            CoopCompat.Log?.LogError($"{Path.GetFileName(c.FilePath)} unreadable ({e.Message}); keeping it as .bad and starting empty");
            try { File.Copy(c.FilePath, c.FilePath + ".bad", true); } catch { }
        }
    }

    internal static void Write(CoopSaveComponent c)
    {
        var root = new JObject
        {
            ["Version"] = c.SavedVersion,
            ["Data"] = JObject.FromObject(c, JsonSerializer.Create(CoopJsonSettings())),
        };
        Directory.CreateDirectory(Path.GetDirectoryName(c.FilePath)!);
        string tmp = c.FilePath + ".tmp";
        File.WriteAllText(tmp, root.ToString(Formatting.None));
        File.Move(tmp, c.FilePath, true);
    }

    // the game's settings, with game objects inside a component going through the game's serializer
    static JsonSerializerSettings CoopJsonSettings() => CoopJson.Bridge(Il2CppFootlong.SaveManager.GetJsonSettings());
}
