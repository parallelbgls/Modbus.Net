namespace System
{
    internal readonly struct Index : IEquatable<Index>
    {
        private readonly int _value;

        public Index(int value, bool fromEnd = false)
        {
            if (value < 0)
                throw new ArgumentOutOfRangeException(nameof(value));
            _value = fromEnd ? ~value : value;
        }

        public int Value => _value < 0 ? ~_value : _value;
        public bool IsFromEnd => _value < 0;

        public int GetOffset(int length)
        {
            int offset = _value;
            if (IsFromEnd)
                offset += length + 1;
            return offset;
        }

        public static implicit operator Index(int value) => new Index(value);

        public override bool Equals(object obj) => obj is Index index && Equals(index);
        public bool Equals(Index other) => _value == other._value;
        public override int GetHashCode() => _value;
        public override string ToString() => IsFromEnd ? "^" + Value : Value.ToString();
    }

    internal readonly struct Range : IEquatable<Range>
    {
        public Index Start { get; }
        public Index End { get; }

        public Range(Index start, Index end)
        {
            Start = start;
            End = end;
        }

        public static Range StartAt(Index start) => new Range(start, new Index(0, true));
        public static Range EndAt(Index end) => new Range(new Index(0), new Index(0, true));
        public static Range All => new Range(new Index(0), new Index(0, true));

        public override bool Equals(object obj) => obj is Range range && Equals(range);
        public bool Equals(Range other) => Start.Equals(other.Start) && End.Equals(other.End);
        public override int GetHashCode() => Start.GetHashCode() ^ End.GetHashCode();
        public override string ToString() => Start + ".." + End;
    }
}

namespace System.Runtime.CompilerServices
{
    internal static class RuntimeHelpers
    {
        public static T[] GetSubArray<T>(T[] array, Range range)
        {
            if (array is null)
                throw new ArgumentNullException(nameof(array));

            int start = range.Start.GetOffset(array.Length);
            int end = range.End.GetOffset(array.Length);
            int length = end - start;

            if (length < 0)
                throw new ArgumentOutOfRangeException(nameof(range));

            T[] result = new T[length];
            Array.Copy(array, start, result, 0, length);
            return result;
        }
    }
}
