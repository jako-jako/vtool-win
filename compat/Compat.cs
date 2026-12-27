// SPDX-License-Identifier: Apache-2.0
// .NET Framework 4.8 にない機能を補う
global using System;
global using System.Collections.Generic;
global using System.IO;
global using System.Linq;
global using System.Threading;
global using System.Threading.Tasks;
using System.ComponentModel;
using System.Runtime.InteropServices;
using System.Text;

[assembly: System.Runtime.Versioning.TargetFramework(".NETFramework,Version=v4.8")]

namespace System.Runtime.CompilerServices
{
    internal static class IsExternalInit { }
}

namespace System.Text
{
    // .NET FrameworkはShift_JISを標準で扱えるので、中身は空でよい
    internal sealed class CodePagesEncodingProvider : EncodingProvider
    {
        public static readonly EncodingProvider Instance = new CodePagesEncodingProvider();
        public override Encoding? GetEncoding(int codepage) => null;
        public override Encoding? GetEncoding(string name) => null;
    }
}

namespace VTool
{
    internal static class Compat
    {
        extension(Math)
        {
            public static double Clamp(double v, double min, double max) => Math.Min(Math.Max(v, min), max);
        }
        extension(GC)
        {
            public static T[] AllocateUninitializedArray<T>(int length) => new T[length];
        }
        extension(string)
        {
            public static string Join<T>(char separator, IEnumerable<T> values) => string.Join(separator.ToString(), values);
        }
        extension(File)
        {
            public static void Move(string from, string to, bool overwrite)
            {
                // 2 = 別ドライブへのコピーを許す、1 = 上書きする
                if (!MoveFileEx(from, to, overwrite ? 3 : 2)) throw new IOException(new Win32Exception().Message);
            }
        }
        extension(Directory)
        {
            public static DirectoryInfo CreateTempSubdirectory(string prefix) =>
                Directory.CreateDirectory(Path.Combine(Path.GetTempPath(), prefix + Guid.NewGuid().ToString("N")));
        }

        public static IEnumerable<T> Prepend<T>(this IEnumerable<T> source, T first) => new[] { first }.Concat(source);
        public static bool StartsWith(this string s, char c) => s.Length > 0 && s[0] == c;
        public static V? GetValueOrDefault<K, V>(this Dictionary<K, V> d, K key) => d.TryGetValue(key, out var v) ? v : default;
        public static IEnumerable<T> Order<T>(this IEnumerable<T> source) => source.OrderBy(x => x);
        public static IEnumerable<(A First, B Second)> Zip<A, B>(this IEnumerable<A> a, IEnumerable<B> b) => a.Zip(b, (x, y) => (x, y));

        [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        static extern bool MoveFileEx(string from, string to, int flags);
    }
}
