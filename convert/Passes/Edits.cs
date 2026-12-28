// Pass 5: hand edits, for what no pass can do. coop_port/edits/*.txt holds blocks of
//   FILE <path under src>
//   OLD
//   <exact text, once in the converted file>
//   NEW
//   <replacement>
//   END
// An edit whose OLD text is not found exactly once stops the conversion (upstream changed: redo the edit).
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;

static class Edits {
    public static List<SyntaxTree> Apply(List<SyntaxTree> trees, string dir, string src, CSharpParseOptions opts) {
        if (!Directory.Exists(dir)) return trees;
        var text = trees.ToDictionary(t => Path.GetRelativePath(src, t.FilePath).Replace('\\', '/'), t => t.GetRoot().ToFullString());
        int n = 0;
        foreach (var f in Directory.GetFiles(dir, "*.txt").OrderBy(x => x, StringComparer.Ordinal)) {
            var lines = File.ReadAllLines(f); int i = 0;
            while (i < lines.Length) {
                if (!lines[i].StartsWith("FILE ")) { i++; continue; }
                var file = lines[i++][5..].Trim();
                string Block(string end) { var b = new List<string>(); i++; while (lines[i] != end) b.Add(lines[i++]); return string.Join("\n", b); }
                if (lines[i] != "OLD") throw new Exception($"{f}: OLD expected after FILE {file}");
                var old = Block("NEW"); var neu = Block("END"); i++;
                if (!text.TryGetValue(file, out var s)) throw new Exception($"{Path.GetFileName(f)}: no file {file}");
                s = s.Replace("\r\n", "\n");
                int at = s.IndexOf(old, StringComparison.Ordinal), count = 0;
                for (int k = at; k >= 0; k = s.IndexOf(old, k + 1, StringComparison.Ordinal)) count++;
                if (count != 1) throw new Exception($"{Path.GetFileName(f)}: {file}: OLD found {count} times (expected 1):\n{old}");
                text[file] = s.Replace(old, neu); n++;
            }
        }
        Console.WriteLine($"{n} hand edits");
        return trees.Select(t => CSharpSyntaxTree.ParseText(text[Path.GetRelativePath(src, t.FilePath).Replace('\\', '/')], opts, t.FilePath)).ToList();
    }
}
