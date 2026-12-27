// SPDX-License-Identifier: Apache-2.0
namespace VTool;

public sealed class Args
{
    static readonly HashSet<string> Flags = ["-y", "--select", "--active"];
    readonly Dictionary<string, string> _options = [];
    public List<string> Files { get; } = [];

    /// <summary>argv[0]はコマンド名</summary>
    public Args(string[] argv)
    {
        for (int i = 1; i < argv.Length; i++)
        {
            var s = argv[i];
            if (!s.StartsWith('-')) Files.Add(s);
            else if (Flags.Contains(s)) _options[s] = "";
            else if (i + 1 < argv.Length) _options[s] = argv[++i];
            else throw new ToolException($"{s} の値がありません。");
        }
    }

    public bool Has(string name) => _options.ContainsKey(name);
    public string? Get(string name) => _options.GetValueOrDefault(name);

    public int Int(string name, int fallback, int min, int max)
    {
        if (Get(name) is not { } s) return fallback;
        return int.TryParse(s, out int n) && n >= min && n <= max
            ? n : throw new ToolException($"{name} は {min}〜{max} の整数で指定してください。");
    }

    public void Allow(int minFiles, int maxFiles, params string[] options)
    {
        if (_options.Keys.FirstOrDefault(k => k != "-y" && !options.Contains(k)) is { } bad)
            throw new ToolException($"このコマンドでは使えないオプションです: {bad}");
        if (Files.Count < minFiles || Files.Count > maxFiles)
            throw new ToolException("ファイルの数が合いません。使い方: vtool --help");
    }
}
