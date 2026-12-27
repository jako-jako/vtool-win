// SPDX-License-Identifier: Apache-2.0
// 配列の [a..] と ^1 をコンパイルするために必要な型
namespace System
{
    internal readonly struct Index(int value, bool fromEnd = false)
    {
        public static Index Start => new(0);
        public static Index End => new(0, true);
        public int GetOffset(int length) => fromEnd ? length - value : value;
        public static implicit operator Index(int value) => new(value);
    }
    internal readonly struct Range(Index start, Index end)
    {
        public Index Start => start;
        public Index End => end;
        public static Range StartAt(Index start) => new(start, Index.End);
        public static Range EndAt(Index end) => new(Index.Start, end);
        public static Range All => new(Index.Start, Index.End);
    }
}
namespace System.Runtime.CompilerServices
{
    internal static class RuntimeHelpers
    {
        public static T[] GetSubArray<T>(T[] array, Range range)
        {
            int from = range.Start.GetOffset(array.Length), to = range.End.GetOffset(array.Length);
            var result = new T[to - from];
            Array.Copy(array, from, result, 0, result.Length);
            return result;
        }
    }
}
