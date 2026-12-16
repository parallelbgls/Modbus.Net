namespace Transport.MSpec.TestHelpers.TestGeneration
{

    public static class ValueGenerator
    {
        private static readonly Random _random = new(42);

        public static List<object> GenerateValues(string baseType, int? size)
        {
            return baseType switch
            {
                "bit" => [false, true],
                "byte" => [(byte)0, (byte)1, (byte)127, (byte)255],
                "uint" => GenerateUintValues(size ?? 8),
                "int" => GenerateIntValues(size ?? 16),
                "float" => GenerateFloatValues(size ?? 32),
                "string" => GenerateStringValues((size ?? 8) / 8),
                _ => [0L]
            };
        }

        public static byte[] GenerateByteArray(int count)
        {
            return Enumerable.Range(0, count).Select(i => (byte)(i % 256)).ToArray();
        }

        public static long GenerateTypicalUint(int size)
        {
            return size switch
            {
                8 => 42L,
                16 => 1000L,
                32 => 100000L,
                64 => 1000000L,
                _ => 0L
            };
        }

        public static object GenerateTypicalValue(string baseType, int? size)
        {
            return baseType switch
            {
                "bit" => false,
                "byte" => (object)(byte)42,
                "uint" => GenerateTypicalUint(size ?? 8),
                "int" => size switch
                {
                    8 => (object)(sbyte)-10,
                    16 => (short)-100,
                    32 => -10000,
                    64 => -100000L,
                    _ => 0L
                },
                "float" => size == 32 ? (object)3.14f : 3.14,
                "string" => "Hi",
                _ => 0L
            };
        }

        private static List<object> GenerateUintValues(int size)
        {
            return size switch
            {
                <= 7 => Enumerable.Range(0, 1 << size).Select(i => (object)(long)i).ToList(),
                8 => [(byte)0, (byte)1, (byte)127, (byte)255],
                16 => [(ushort)0, (ushort)1, (ushort)256, (ushort)65535],
                32 => [0u, 1u, 65536u, uint.MaxValue],
                64 => [0UL, 1UL, ulong.MaxValue],
                _ => [0L]
            };
        }

        private static List<object> GenerateIntValues(int size)
        {
            return size switch
            {
                8 => [(sbyte)-128, (sbyte)-1, (sbyte)0, (sbyte)127],
                16 => [short.MinValue, (short)-1, (short)0, short.MaxValue],
                32 => [int.MinValue, -1, 0, int.MaxValue],
                64 => [long.MinValue, -1L, 0L, long.MaxValue],
                _ => [0L]
            };
        }

        private static List<object> GenerateFloatValues(int size)
        {
            if (size == 32)
            {
                return [0f, 1f, -1f, 3.14f, float.MaxValue];
            }

            return [0.0, 1.0, -1.0, 3.14, double.MaxValue];
        }

        private static List<object> GenerateStringValues(int byteLength)
        {
            string s = new string('A', Math.Min(byteLength, 4));
            return [s, "Hi"];
        }
    }
}
