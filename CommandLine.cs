// SPDX-License-Identifier: Apache-2.0
// 引数の一覧を、ターミナルに貼り付けられるコマンドにする
using System.Text.RegularExpressions;

namespace VTool;

public static class CommandLine
{
    public static string ForPowerShell(string exe, IEnumerable<string> args)
    {
        // 引用符で囲んだ実行ファイルには & が必要
        var head = Plain(exe) ? exe : "& " + Single(exe);
        return string.Join(" ", args.Select(a => Plain(a) ? a : Single(a)).Prepend(head));
    }

    /// <summary>PowerShell ISE用。ISEの中では表示が乱れ、キー操作も届かないので、別のウィンドウで起動する</summary>
    public static string ForIse(string exe, IEnumerable<string> args, bool hidden = false) =>
        $"Start-Process {Single(exe)} -ArgumentList {Single(string.Join(" ", args.Select(Double)))}{(hidden ? " -WindowStyle Hidden" : "")}";

    /// <summary>コマンドプロンプト用。プロセスの起動にもこの形を使う</summary>
    public static string ForCmd(string exe, IEnumerable<string> args) => string.Join(" ", args.Prepend(exe).Select(Double));

    public static string Double(string s) => Plain(s) ? s : "\"" + s + "\"";
    static string Single(string s) => "'" + s.Replace("'", "''") + "'";
    static bool Plain(string s) => Regex.IsMatch(s, @"^[\w.:\\/-]+$");
}
